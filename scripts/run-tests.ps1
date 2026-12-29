<#
.SYNOPSIS
Builds TSharpVision.slnx and runs its tests on .NET 10 or .NET 11, and checks what they really ran on.

.DESCRIPTION
The libraries are net10.0 in both cases, as in the packages. -Framework is the framework of the tests and samples, the
applications of this repository. A net10.0 test runs on .NET 10 also when the .NET 11 SDK compiled it, so the result files
are asked: every test project has to report once, with tests, and to name the runtime of -Framework. A failed or missing
test project, a failed test and a wrong runtime end the script with an error. A test that runs longer than 10 minutes is
ended and named.

OutputDirectory gets the logs, one .trx for each test project, summary.json and summary.txt. On GitHub the summary is shown
on the page of the run as well.

.PARAMETER Framework
net10.0 (default) or net11.0. net11.0 needs the .NET 11 SDK and also the .NET 10 runtime, for the tools that the build runs.

.PARAMETER Stage
All (default), Build or Test. Test uses what an earlier Build with the same Framework and BuildDirectory left.

.PARAMETER OutputDirectory
Where results and logs go. Defaults to artifacts/tests/<framework>. Test replaces the results of an earlier run.

.PARAMETER BuildDirectory
The artifacts path of the build. Defaults to the bin and obj folders of the projects; name one to keep the builds for
two frameworks beside each other. Take a folder directly below artifacts: some tests look for the
repository five folders above their assembly.

.EXAMPLE
pwsh ./scripts/run-tests.ps1 -Framework net11.0 -BuildDirectory artifacts/build-net11
#>
[CmdletBinding()]
param(
    [ValidateSet('net10.0', 'net11.0')]
    [string] $Framework = 'net10.0',
    [ValidateSet('All', 'Build', 'Test')]
    [string] $Stage = 'All',
    [string] $OutputDirectory,
    [string] $BuildDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'platform.ps1')

$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root 'TSharpVision.slnx'
$OutputDirectory = [IO.Path]::GetFullPath(($OutputDirectory ? $OutputDirectory : "artifacts/tests/$Framework"), $root)
$common = @((Get-FrameworkArgument $Framework))
if ($BuildDirectory) { $common += @('--artifacts-path', [IO.Path]::GetFullPath($BuildDirectory, $root)) }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null

function Invoke-Dotnet([string] $Name, [string[]] $Arguments) {
    Write-Host "dotnet $($Arguments -join ' ')"
    & dotnet @Arguments 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory "$Name.log") | Out-Host
    return $LASTEXITCODE
}

Push-Location $root     # a global.json there selects the SDK
try {
    $platform = Get-PlatformLine
    Write-Host "$platform, tests for $Framework"
    if ($Stage -ne 'Test') {
        if ((Invoke-Dotnet 'restore' (@('restore', $solution) + $common)) -ne 0) { throw 'The restore failed.' }
        if ((Invoke-Dotnet 'build' (@('build', $solution, '-c', 'Release', '-t:Rebuild', '--no-restore', '-v', 'minimal', '-warnaserror') + $common)) -ne 0) { throw 'The build failed.' }
    }
    if ($Stage -eq 'Build') { $global:LASTEXITCODE = 0; return }

    $results = Join-Path $OutputDirectory 'results'
    if (Test-Path $results) { Remove-Item -Recurse -Force $results }
    $exit = Invoke-Dotnet 'test' (@('test', $solution, '-c', 'Release', '--no-build', '--no-restore', '-v', 'minimal', '--logger', 'trx', '--blame-hang-timeout', '10m', '--blame-hang-dump-type', 'none', '--results-directory', $results) + $common)
}
finally { Pop-Location }

$wanted = @(([xml](Get-Content -Raw $solution)).SelectNodes('//Project/@Path') | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_.Value) } | Where-Object { $_ -like '*.Tests' } | Sort-Object)
$problems = [Collections.Generic.List[string]]::new()
if ($exit -ne 0) { $problems.Add("dotnet test ended with exit code $exit") }
$rows = @(@(foreach ($file in @(Get-ChildItem $results -Filter '*.trx' -Recurse -File -ErrorAction SilentlyContinue)) {
        try { $run = ([xml](Get-Content -Raw -LiteralPath $file.FullName)).TestRun; $counters = $run.ResultSummary.Counters }
        catch { $problems.Add("$($file.Name) is not readable: $($_.Exception.Message)"); continue }
        $method = $run.SelectSingleNode("//*[local-name()='TestMethod']/@codeBase")
        $output = $run.SelectSingleNode("//*[local-name()='ResultSummary']/*[local-name()='Output']/*[local-name()='StdOut']")
        [pscustomobject]@{
            Project = $method ? [IO.Path]::GetFileNameWithoutExtension(($method.Value -split '[\\/]')[-1]) : "unknown ($($file.Name))"
            Runtime = $output -and $output.InnerText -match 'xUnit\.net VSTest Adapter [^\r\n]*\(\d+-bit \.NET (\S+)\)' ? $Matches[1] : 'unknown'
            Discovered = [int]$counters.total; Executed = [int]$counters.executed; Passed = [int]$counters.passed
            Failed = [int]$counters.failed; Skipped = [int]$counters.total - [int]$counters.executed; Outcome = $run.ResultSummary.outcome
        }
    }) | Sort-Object Project)
foreach ($name in $wanted) {
    $found = @($rows | Where-Object Project -eq $name)
    if ($found.Count -ne 1) { $problems.Add("$name left $($found.Count) result files instead of one") }
}
foreach ($row in $rows) {
    if ($row.Project -notin $wanted) { $problems.Add("$($row.Project) is no test project of the solution") }
    if ($row.Executed -eq 0) { $problems.Add("$($row.Project) executed no test") }
    if ($row.Failed -ne 0 -or $row.Executed -ne $row.Passed) { $problems.Add("$($row.Project): $($row.Passed) of $($row.Executed) executed tests passed") }
    if (-not $row.Runtime.StartsWith("$($Framework.Substring(3)).")) { $problems.Add("$($row.Project) ran on .NET $($row.Runtime), not on $Framework") }
}
$sum = [ordered]@{}
foreach ($name in 'Discovered', 'Executed', 'Passed', 'Failed', 'Skipped') { $sum[$name] = 0; foreach ($row in $rows) { $sum[$name] += $row.$name } }

[ordered]@{ platform = $platform; sdk = "$(& dotnet --version)"; framework = $Framework; total = $sum; projects = $rows; problems = $problems } |
    ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 (Join-Path $OutputDirectory 'summary.json')
$lines = @("### Tests on ${Framework}: $($problems.Count -eq 0 ? 'passed' : 'FAILED')", '', $platform, '', '| Project | Runtime | Discovered | Executed | Passed | Failed | Skipped |', '|---|---|---:|---:|---:|---:|---:|')
$lines += @($rows | ForEach-Object { "| $($_.Project) | $($_.Runtime) | $($_.Discovered) | $($_.Executed) | $($_.Passed) | $($_.Failed) | $($_.Skipped) |" })
$lines += "| **Total** | | $($sum.Discovered) | $($sum.Executed) | $($sum.Passed) | $($sum.Failed) | $($sum.Skipped) |"
if ($problems.Count -gt 0) { $lines += @('') + @($problems | ForEach-Object { "- $_" }) }
$lines | Set-Content -Encoding utf8 (Join-Path $OutputDirectory 'summary.txt')
if ($env:GITHUB_STEP_SUMMARY) { $lines + '' | Add-Content -Encoding utf8 $env:GITHUB_STEP_SUMMARY }
$lines | ForEach-Object { Write-Host $_ }
if ($problems.Count -gt 0) { throw "The tests on $Framework failed with $($problems.Count) problem(s)." }
$global:LASTEXITCODE = 0
