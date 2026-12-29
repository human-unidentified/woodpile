param(
    [ValidateRange(1, 16)]
    [int]$Shards = 4,
    [string]$Configuration = 'Debug',
    [switch]$NoBuild
)
# Local helper for the window tests: builds them, copies the output to temporary folders with their own portable
# profile, splits the test classes into shards, and runs the shards in parallel with "dotnet vstest".
# It checks that every shard exits cleanly and that the union of the executed test IDs equals the full test list.
# The temporary copies and profiles are removed at the end, including after a failure. It does not change bin/ or
# obj/ and needs no new packages.

$ErrorActionPreference = 'Stop'

function Format-ProcessArgument([string]$value) {
    if ($value -match '[\s"]') {
        return '"' + ($value -replace '"', '\"') + '"'
    }

    return $value
}

function Format-Seconds([double]$seconds) {
    return [System.String]::Format([System.Globalization.CultureInfo]::InvariantCulture, '{0:F1}', $seconds)
}

function Stop-ProcessTree([System.Diagnostics.Process]$Process, [string]$Label) {
    if ($null -eq $Process) {
        return $null
    }

    try {
        if (-not $Process.HasExited) {
            $Process.Kill($true)
            if (-not $Process.WaitForExit(10000)) {
                return "$Label did not exit within 10 s after its process tree was killed."
            }
        }
        else {
            [void]$Process.WaitForExit(1000)
        }

        return $null
    }
    catch {
        if ($Process.HasExited) {
            return $null
        }

        return "Could not stop $Label (process $($Process.Id)): $($_.Exception.Message)"
    }
}

$totalTimer = [System.Diagnostics.Stopwatch]::StartNew()
$buildSeconds = 0.0
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'tests/Woodpile.WindowTests/Woodpile.WindowTests.csproj'
if (-not $NoBuild) {
    $buildTimer = [System.Diagnostics.Stopwatch]::StartNew()
    & dotnet build $project --configuration $Configuration --nologo -v q -clp:ErrorsOnly
    $buildExitCode = $LASTEXITCODE
    $buildTimer.Stop()
    $buildSeconds = $buildTimer.Elapsed.TotalSeconds
    if ($buildExitCode -ne 0) {
        throw "dotnet build failed with exit code $buildExitCode."
    }
}

$outputDir = Join-Path $repoRoot "tests/Woodpile.WindowTests/bin/$Configuration/net10.0"
$sourceDll = Join-Path $outputDir 'Woodpile.WindowTests.dll'
if (-not (Test-Path -LiteralPath $sourceDll -PathType Leaf)) {
    throw "Test assembly not found: $sourceDll"
}

if (-not (Test-Path -LiteralPath (Join-Path $outputDir 'portable.flag') -PathType Leaf)) {
    throw "portable.flag is missing in $outputDir"
}

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("woodpile-window-shards-" + [System.Guid]::NewGuid().ToString('N'))
$runs = [System.Collections.Generic.List[object]]::new()
$listProcess = $null
$failure = $null
$cleanupErrors = [System.Collections.Generic.List[string]]::new()

try {
    New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null

    $discoveryTimer = [System.Diagnostics.Stopwatch]::StartNew()

    # Read the list from a file as UTF-8: the PowerShell pipeline decodes native output with the console code page,
    # which changes non-ASCII argument text in theory display names.
    $listFile = Join-Path $tempRoot 'list-tests.txt'
    $listErrorFile = Join-Path $tempRoot 'list-tests.err'
    $listArguments = @('vstest', (Format-ProcessArgument $sourceDll), '--ListTests') -join ' '
    $listProcess = Start-Process -FilePath 'dotnet' `
        -ArgumentList $listArguments `
        -NoNewWindow `
        -PassThru `
        -RedirectStandardOutput $listFile `
        -RedirectStandardError $listErrorFile
    $listProcess.WaitForExit()
    if ($listProcess.ExitCode -ne 0) {
        $listError = [System.IO.File]::ReadAllText($listErrorFile, [System.Text.Encoding]::UTF8)
        throw "Listing window tests failed with exit code $($listProcess.ExitCode).`n$listError"
    }

    $listOutput = [System.IO.File]::ReadAllLines($listFile, [System.Text.Encoding]::UTF8)
    $tests = @(
        foreach ($line in $listOutput) {
            $text = $line.Trim()
            if ($text.StartsWith('Woodpile.WindowTests.', [System.StringComparison]::Ordinal)) {
                $text
            }
        }
    )
    if ($tests.Count -eq 0) {
        throw 'The test list is empty.'
    }

    $fullSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($test in $tests) {
        if (-not $fullSet.Add($test)) {
            throw "The test list has a duplicate: $test"
        }
    }

    $classes = [System.Collections.Generic.Dictionary[string, System.Collections.Generic.List[string]]]::new([System.StringComparer]::Ordinal)
    foreach ($test in $tests) {
        $withoutArguments = $test.Split('(')[0]
        $lastDot = $withoutArguments.LastIndexOf('.')
        if ($lastDot -lt 1) {
            throw "Cannot find the class of test: $test"
        }

        $className = $withoutArguments.Substring(0, $lastDot)
        if (-not $classes.ContainsKey($className)) {
            $classes[$className] = [System.Collections.Generic.List[string]]::new()
        }

        $classes[$className].Add($test)
    }

    if ($Shards -gt $classes.Count) {
        throw "Cannot make $Shards shards from $($classes.Count) test classes."
    }

    $shardClasses = [System.Collections.Generic.List[System.Collections.Generic.List[string]]]::new()
    $shardCounts = [int[]]::new($Shards)
    for ($i = 0; $i -lt $Shards; $i++) {
        $shardClasses.Add([System.Collections.Generic.List[string]]::new())
    }

    foreach ($entry in ($classes.GetEnumerator() | Sort-Object @{ Expression = { $_.Value.Count }; Descending = $true }, @{ Expression = { $_.Key }; Descending = $false })) {
        $target = 0
        for ($i = 1; $i -lt $Shards; $i++) {
            if ($shardCounts[$i] -lt $shardCounts[$target]) {
                $target = $i
            }
        }

        $shardClasses[$target].Add($entry.Key)
        $shardCounts[$target] += $entry.Value.Count
    }

    $discoveryTimer.Stop()
    $discoverySeconds = $discoveryTimer.Elapsed.TotalSeconds

    $copyTimer = [System.Diagnostics.Stopwatch]::StartNew()
    for ($i = 0; $i -lt $Shards; $i++) {
        $shardDir = Join-Path $tempRoot "shard-$($i + 1)"
        New-Item -ItemType Directory -Path $shardDir -Force | Out-Null
        Get-ChildItem -LiteralPath $outputDir -Force | Copy-Item -Destination $shardDir -Recurse -Force
        foreach ($stale in @('data', 'TestResults')) {
            $stalePath = Join-Path $shardDir $stale
            if (Test-Path -LiteralPath $stalePath) {
                Remove-Item -LiteralPath $stalePath -Recurse -Force
            }
        }

        if (-not (Test-Path -LiteralPath (Join-Path $shardDir 'portable.flag') -PathType Leaf)) {
            throw "portable.flag is missing in the copy $shardDir"
        }

        New-Item -ItemType Directory -Path (Join-Path $shardDir 'data') -Force | Out-Null
    }

    $copyTimer.Stop()
    $copySeconds = $copyTimer.Elapsed.TotalSeconds

    $shardTimer = [System.Diagnostics.Stopwatch]::StartNew()
    for ($i = 0; $i -lt $Shards; $i++) {
        $shardDir = Join-Path $tempRoot "shard-$($i + 1)"
        $filter = ($shardClasses[$i] | ForEach-Object { 'FullyQualifiedName~' + $_ + '.' }) -join '|'
        $arguments = @(
            'vstest',
            (Join-Path $shardDir 'Woodpile.WindowTests.dll'),
            ('--TestCaseFilter:' + $filter),
            '--Logger:trx;LogFileName=results.trx',
            ('--ResultsDirectory:' + $shardDir)
        )
        $run = [pscustomobject]@{
            Index = $i + 1
            Directory = $shardDir
            Process = $null
            Start = $shardTimer.Elapsed.TotalSeconds
            End = 0.0
            ExitCode = -1
            TestCount = 0
            Duration = 0.0
        }
        $run.Process = Start-Process -FilePath 'dotnet' `
            -ArgumentList (($arguments | ForEach-Object { Format-ProcessArgument $_ }) -join ' ') `
            -WorkingDirectory $shardDir `
            -NoNewWindow `
            -PassThru `
            -RedirectStandardOutput (Join-Path $shardDir 'stdout.txt') `
            -RedirectStandardError (Join-Path $shardDir 'stderr.txt')
        $runs.Add($run)
    }

    $pending = [System.Collections.Generic.List[object]]::new()
    foreach ($run in $runs) {
        $pending.Add($run)
    }

    while ($pending.Count -gt 0) {
        foreach ($run in @($pending)) {
            if ($run.Process.HasExited) {
                $run.End = $shardTimer.Elapsed.TotalSeconds
                [void]$run.Process.WaitForExit(1000)
                $run.ExitCode = $run.Process.ExitCode
                [void]$pending.Remove($run)
            }
        }

        if ($pending.Count -gt 0) {
            Start-Sleep -Milliseconds 25
        }
    }

    $shardTimer.Stop()
    $shardsWallSeconds = $shardTimer.Elapsed.TotalSeconds

    $verifyTimer = [System.Diagnostics.Stopwatch]::StartNew()
    $errors = [System.Collections.Generic.List[string]]::new()
    $owner = [System.Collections.Generic.Dictionary[string, int]]::new([System.StringComparer]::Ordinal)
    $executedAll = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)

    foreach ($run in $runs) {
        if ($run.ExitCode -ne 0) {
            $stderr = [System.IO.File]::ReadAllText((Join-Path $run.Directory 'stderr.txt'), [System.Text.Encoding]::UTF8)
            $stdout = [System.IO.File]::ReadAllText((Join-Path $run.Directory 'stdout.txt'), [System.Text.Encoding]::UTF8)
            $errors.Add("Shard $($run.Index) exited with code $($run.ExitCode).`n$stdout`n$stderr")
        }

        $trxPath = Join-Path $run.Directory 'results.trx'
        if (-not (Test-Path -LiteralPath $trxPath -PathType Leaf)) {
            $errors.Add("Shard $($run.Index) wrote no results file: $trxPath")
            continue
        }

        $trx = [xml][System.IO.File]::ReadAllText($trxPath, [System.Text.Encoding]::UTF8)
        $results = @($trx.TestRun.Results.UnitTestResult)
        $run.TestCount = $results.Count
        $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        foreach ($result in $results) {
            $name = [string]$result.testName
            $outcome = [string]$result.outcome
            if ($outcome -ne 'Passed') {
                $errors.Add("Shard $($run.Index): test did not pass ($outcome): $name")
            }

            if (-not $seen.Add($name)) {
                $errors.Add("Shard $($run.Index): duplicate test result: $name")
            }

            if ($owner.ContainsKey($name)) {
                $errors.Add("Test appears in shard $($owner[$name]) and shard $($run.Index): $name")
            }
            else {
                $owner[$name] = $run.Index
            }

            $executedAll.Add($name) | Out-Null
        }
    }

    $missing = @($tests | Where-Object { -not $executedAll.Contains($_) })
    $extra = @($executedAll | Where-Object { -not $fullSet.Contains($_) })
    if ($missing.Count -gt 0) {
        $errors.Add("Missing tests ($($missing.Count)): $($missing -join ', ')")
    }

    if ($extra.Count -gt 0) {
        $errors.Add("Unexpected tests ($($extra.Count)): $($extra -join ', ')")
    }

    if ($executedAll.Count -ne $fullSet.Count) {
        $errors.Add("Executed test count $($executedAll.Count) differs from the full list $($fullSet.Count).")
    }

    $verifyTimer.Stop()
    $verifySeconds = $verifyTimer.Elapsed.TotalSeconds
    $totalTimer.Stop()
    $totalWallSeconds = $totalTimer.Elapsed.TotalSeconds

    $maxShardSeconds = 0.0
    foreach ($run in $runs) {
        $run.Duration = $run.End - $run.Start
        if ($run.Duration -gt $maxShardSeconds) {
            $maxShardSeconds = $run.Duration
        }

        Write-Host ("shard {0}: {1} tests, {2} s, completed at +{3} s, exit {4}" -f $run.Index, $run.TestCount, (Format-Seconds $run.Duration), (Format-Seconds $run.End), $run.ExitCode)
    }

    if ($totalWallSeconds -lt $maxShardSeconds) {
        $errors.Add("Total wall $(Format-Seconds $totalWallSeconds) s is less than the longest shard $(Format-Seconds $maxShardSeconds) s.")
    }

    Write-Host "full list: $($tests.Count) tests in $($classes.Count) classes"
    Write-Host "executed: $($executedAll.Count) unique tests, max shard $(Format-Seconds $maxShardSeconds) s"
    Write-Host ("timing: build {0} s, discovery {1} s, copy {2} s, shards {3} s, verification {4} s, total wall {5} s" -f (Format-Seconds $buildSeconds), (Format-Seconds $discoverySeconds), (Format-Seconds $copySeconds), (Format-Seconds $shardsWallSeconds), (Format-Seconds $verifySeconds), (Format-Seconds $totalWallSeconds))

    if ($errors.Count -gt 0) {
        throw ("Window test shards failed:`n" + ($errors -join "`n"))
    }

    Write-Host 'verified: every shard passed, the union of executed tests equals the full list, no duplicates.'
}
catch {
    $failure = $_
}
finally {
    $processesToStop = [System.Collections.Generic.List[object]]::new()
    if ($null -ne $listProcess) {
        $processesToStop.Add([pscustomobject]@{ Label = 'test discovery'; Process = $listProcess })
    }

    foreach ($run in $runs) {
        if ($null -ne $run.Process) {
            $processesToStop.Add([pscustomobject]@{ Label = "shard $($run.Index)"; Process = $run.Process })
        }
    }

    foreach ($target in $processesToStop) {
        $cleanupError = Stop-ProcessTree -Process $target.Process -Label $target.Label
        if ($null -ne $cleanupError) {
            $cleanupErrors.Add($cleanupError)
        }
    }

    if (Test-Path -LiteralPath $tempRoot) {
        $removed = $false
        $lastRemoveError = ''
        for ($attempt = 1; $attempt -le 5; $attempt++) {
            try {
                Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction Stop
                $removed = -not (Test-Path -LiteralPath $tempRoot)
                if ($removed) {
                    break
                }

                $lastRemoveError = 'the folder is still there after removal'
            }
            catch {
                $lastRemoveError = $_.Exception.Message
            }

            Start-Sleep -Milliseconds 200
        }

        if (-not $removed) {
            $cleanupErrors.Add("Could not remove temporary folder $tempRoot`: $lastRemoveError")
        }
    }
}

if ($null -ne $failure -or $cleanupErrors.Count -gt 0) {
    $messages = [System.Collections.Generic.List[string]]::new()
    if ($null -ne $failure) {
        $messages.Add($failure.Exception.Message)
    }

    foreach ($cleanupError in $cleanupErrors) {
        $messages.Add("Cleanup failed: $cleanupError")
    }

    throw ($messages -join "`n")
}
