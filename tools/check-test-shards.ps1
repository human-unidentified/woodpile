param(
    [Parameter(Mandatory)]
    [string]$Results
)
# Checks the results of tools/test-shard.ps1: the shards of each suite ran every listed test, and no test ran in two
# shards. $Results has one folder for each shard: test-results-windows-<suite>-<shard>-<run attempt>.

$ErrorActionPreference = 'Stop'

$folders = @(
    foreach ($directory in Get-ChildItem -LiteralPath $Results -Directory) {
        if ($directory.Name -notmatch '^test-results-windows-(?<suite>[a-z]+)-(?<shard>\d+)-(?<attempt>\d+)$') {
            throw "Unexpected folder: $($directory.Name)"
        }

        [pscustomobject]@{
            Suite = $Matches.suite
            Shard = [int]$Matches.shard
            Attempt = [int]$Matches.attempt
            Path = $directory.FullName
        }
    }
)
$suites = @($folders | Group-Object Suite)
foreach ($name in 'unit', 'window') {
    if ($suites.Name -notcontains $name) {
        throw "There are no results of the $name tests."
    }
}

$errors = [System.Collections.Generic.List[string]]::new()
foreach ($suite in $suites) {
    $listed = $null
    $owner = [System.Collections.Generic.Dictionary[string, int]]::new([System.StringComparer]::Ordinal)
    # After "Re-run failed jobs", a shard has results of more than one attempt.
    $shards = $suite.Group | Group-Object Shard | ForEach-Object { $_.Group | Sort-Object Attempt | Select-Object -Last 1 }
    foreach ($shard in $shards) {
        $list = @(Get-Content (Join-Path $shard.Path 'all-tests.txt'))
        $listed ??= $list
        if (Compare-Object $listed $list -CaseSensitive) {
            $errors.Add("$($suite.Name) shard $($shard.Shard) found other tests than the first shard.")
        }

        $trx = [xml](Get-Content (Join-Path $shard.Path 'results.trx') -Raw)
        $ran = @($trx.TestRun.Results.UnitTestResult.testName | ForEach-Object { $_.Split('(')[0] } | Sort-Object -Unique -CaseSensitive)
        foreach ($test in $ran) {
            if (-not $owner.TryAdd($test, $shard.Shard)) {
                $errors.Add("$test ran in shard $($owner[$test]) and in shard $($shard.Shard).")
            }
        }

        Write-Host "$($suite.Name) shard $($shard.Shard): $($ran.Count) test methods"
    }

    foreach ($test in $listed) {
        if (-not $owner.ContainsKey($test)) {
            $errors.Add("$test did not run.")
        }
    }

    Write-Host "$($suite.Name): $($owner.Count) of $($listed.Count) test methods ran"
}

if ($errors.Count -gt 0) {
    throw ($errors -join "`n")
}
