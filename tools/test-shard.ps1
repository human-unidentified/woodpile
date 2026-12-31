param(
    [Parameter(Mandatory)]
    [ValidateSet('Woodpile.Tests', 'Woodpile.WindowTests')]
    [string]$Project,
    [Parameter(Mandatory)]
    [ValidateRange(1, 16)]
    [int]$Shard,
    [Parameter(Mandatory)]
    [ValidateRange(1, 16)]
    [int]$Shards,
    [string]$Results = 'TestResults',
    [string]$Configuration = 'Release'
)
# Builds one test project and runs one shard of it. CI runs each shard on its own machine.
# Each shard lists all tests and makes the same split, so a new test class needs no change here.
# tools/check-test-shards.ps1 then checks that the shards together ran every test.

$ErrorActionPreference = 'Stop'

if ($Shard -gt $Shards) {
    throw "Shard $Shard does not exist: there are $Shards shards."
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectFile = Join-Path $repoRoot "tests/$Project/$Project.csproj"

dotnet build $projectFile -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE."
}

$listOutput = dotnet test $projectFile -c $Configuration --no-build --nologo --list-tests
if ($LASTEXITCODE -ne 0) {
    throw "Listing the tests failed with exit code $LASTEXITCODE.`n$($listOutput -join "`n")"
}

# One line for each test case. The name of the method ends at the arguments.
$cases = @($listOutput | Where-Object { $_ -match '^\s+Woodpile\.' } | ForEach-Object { $_.Trim().Split('(')[0] })
if ($cases.Count -eq 0) {
    throw 'The test list is empty.'
}

$classes = @($cases | Group-Object { $_.Substring(0, $_.LastIndexOf('.')) } -CaseSensitive)

# The largest class first, each one to the shard with the fewest tests.
$load = [int[]]::new($Shards)
$mine = [System.Collections.Generic.List[string]]::new()
foreach ($class in $classes | Sort-Object { -$_.Count }, { $_.Name } -Culture '') {
    $target = 0
    for ($i = 1; $i -lt $Shards; $i++) {
        if ($load[$i] -lt $load[$target]) {
            $target = $i
        }
    }

    $load[$target] += $class.Count
    if ($target -eq $Shard - 1) {
        $mine.Add($class.Name)
    }
}

if ($mine.Count -eq 0) {
    throw "Shard $Shard has no test class."
}

New-Item -ItemType Directory -Path $Results -Force | Out-Null
$Results = (Resolve-Path -LiteralPath $Results).Path
$cases | Sort-Object -Unique -CaseSensitive | Set-Content (Join-Path $Results 'all-tests.txt') -Encoding utf8

# A settings file, because the filter can be too long for a command line.
$filter = ($mine | ForEach-Object { "FullyQualifiedName~$_." }) -join '|'
$settings = Join-Path $Results 'shard.runsettings'
Set-Content $settings "<RunSettings><RunConfiguration><TestCaseFilter>$filter</TestCaseFilter></RunConfiguration></RunSettings>" -Encoding utf8

Write-Host "Shard $Shard of ${Shards}: $($load[$Shard - 1]) of $($cases.Count) tests, $($mine.Count) of $($classes.Count) classes"
dotnet test $projectFile -c $Configuration --no-build --nologo --settings $settings --logger 'trx;LogFileName=results.trx' --results-directory $Results
exit $LASTEXITCODE
