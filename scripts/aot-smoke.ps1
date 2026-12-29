<#
.SYNOPSIS
Publishes the AotDemo sample as a Native AOT executable and runs its headless self-check.

.DESCRIPTION
The regression gate for the explicit-driver Native AOT path (TSharpVisionRuntime.UseDriver): the publish must succeed
with no IL (trim or AOT) warning, the help and resource files must be beside the executable, and the self-check must
pass when the executable runs from another working directory. Driver discovery must still be refused under Native AOT.

Needs the Native AOT linker of the system: MSVC on Windows, clang and zlib's development files on Linux, the Xcode command
line tools on macOS. CI runs it on Windows x64. <OutputDirectory>.summary.txt says what was executed where.

.PARAMETER OutputDirectory
Publish directory. Defaults to artifacts/aot-smoke/<runtime identifier>.

.PARAMETER RuntimeIdentifier
The runtime identifier to publish for. Only that of this system, the default, is accepted: the programs are run.

.PARAMETER Driver
Runs the self-check on these drivers as well, one after another, without a fallback: terminal (Linux and macOS, on a
pseudo-terminal of script(1)), sdl and sdlgpu (with -Sdl, in a desktop session; the window closes by itself). For sdlgpu
the backend that SDL really chose is read from the driver's report, which must also name the shader pipeline: the driver's
fallback to CPU compositing keeps the backend.

.PARAMETER Backend
The backends that sdlgpu has to use, one after another. Defaults to the first one of this system.

.PARAMETER Sdl
Publishes the SDL tier (-p:AotDemoSdl=true) instead of the text tier. Without -Driver the self-check still uses the null
driver, so no window or GPU is needed.

.PARAMETER Framework
The framework of the application: net10.0 (default) or net11.0. The packages and libraries are net10.0 in both cases.
net11.0 needs the .NET 11 SDK; the .NET 10 runtime must be there as well, for the tools that the build runs.

.EXAMPLE
pwsh ./scripts/aot-smoke.ps1
#>
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [switch] $Sdl,
    [string] $RuntimeIdentifier,
    [ValidateSet('terminal', 'sdl', 'sdlgpu')]
    [string[]] $Driver = @(),
    [ValidateSet('direct3d12', 'vulkan', 'metal')]
    [string[]] $Backend,
    [ValidateSet('net10.0', 'net11.0')]
    [string] $Framework = 'net10.0'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'platform.ps1')
if (-not $RuntimeIdentifier) { $RuntimeIdentifier = Get-LocalRuntimeIdentifier }
Assert-LocalRuntimeIdentifier $RuntimeIdentifier
if (-not $Backend) { $Backend = @(@(Get-LocalGpuBackends)[0]) }
Assert-LocalGpuBackends $Backend
if (-not $Sdl -and @($Driver | Where-Object { $_ -like 'sdl*' }).Count -gt 0) { throw 'The SDL drivers need -Sdl.' }
if ($IsWindows -and 'terminal' -in $Driver) { throw 'The terminal driver has no interactive backend on Windows.' }

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'samples/TSharpVision.Samples.AotDemo/TSharpVision.Samples.AotDemo.csproj'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root "artifacts/aot-smoke/$RuntimeIdentifier" }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$log = "$OutputDirectory.publish.log"
$probeOutput = "$OutputDirectory-semantic-probe"
# Intermediate files of this script alone, always new: a compiler that is skipped as up to date reports no warning.
$work = "$OutputDirectory-build"

# Nothing of an earlier run may stay beside this one's results.
foreach ($old in @($OutputDirectory, $probeOutput, $work, $log, "$probeOutput.publish.log", "$OutputDirectory.summary.txt") +
    @('terminal', 'sdl', 'direct3d12', 'vulkan', 'metal' | ForEach-Object { "$OutputDirectory.$_.log", "$OutputDirectory.$_.log.out" })) {
    if (Test-Path $old) { Remove-Item -Recurse -Force $old }
}
Initialize-NativeToolchain
New-Item -ItemType Directory -Force (Split-Path -Parent $OutputDirectory) | Out-Null
$publishArgs = @('publish', $project, '-c', 'Release', '-r', $RuntimeIdentifier, '-o', $OutputDirectory, '-p:TrimmerSingleWarn=false', '--artifacts-path', $work, (Get-FrameworkArgument $Framework))
$restore = New-RestoreArgument $work
$publishArgs += $restore
if ($Sdl) { $publishArgs += '-p:AotDemoSdl=true' }
$summary = [Collections.Generic.List[string]]::new()
function Get-SourceFingerprint {
    return Get-TreeFingerprint $root @('src', 'resources', 'samples/TSharpVision.Samples.AotDemo', 'tools', 'tests/AotProbes/SemanticTrustProbe') `
        @('.', 'samples', 'tests', 'tests/AotProbes') @('scripts/aot-smoke.ps1', 'scripts/platform.ps1')
}

# Stops on a trim or AOT warning. Returns the number of other warnings, which belong into the summary.
function Assert-CleanPublish([string] $Name, [string] $Log) {
    $lines = @(Get-Content $Log)
    if (@($lines | Where-Object { $_ -match 'Generating native code' }).Count -eq 0) { throw "$Name was not compiled to native code (log: $Log)." }
    $ilWarnings = @($lines | Where-Object { $_ -match 'warning IL\d{4}' } | ForEach-Object { $_.Trim() } | Sort-Object -Unique)
    if ($ilWarnings.Count -gt 0) {
        $ilWarnings | ForEach-Object { Write-Host $_ }
        throw "$Name publish reported $($ilWarnings.Count) IL warning(s)."
    }
    return @($lines | Where-Object { $_ -match ': warning ' } | Sort-Object -Unique).Count
}

$source = Get-SourceFingerprint
$savedNoWarn = $env:NoWarn
$passed = $false
try {
# MSBuild would take NoWarn from the environment as well.
$env:NoWarn = $null
$summary.Add((Get-PlatformLine))
$summary.Add("source $source, programs for $RuntimeIdentifier and $Framework, $($Sdl ? 'SDL' : 'text') tier")
$summary.Add((Get-RestoreLine $project $restore))
Write-Host $summary[0]
Write-Host "dotnet $($publishArgs -join ' ')"
& dotnet @publishArgs 2>&1 | Tee-Object -FilePath $log
if ($LASTEXITCODE -ne 0) { throw "Native AOT publish failed with exit code $LASTEXITCODE (log: $log)." }
$otherWarnings = Assert-CleanPublish 'Native AOT' $log

$exe = Join-Path $OutputDirectory (Get-ExecutableName 'TSharpVision.Samples.AotDemo')
foreach ($file in @($exe, (Join-Path $OutputDirectory 'aotdemo.tvr'), (Join-Path $OutputDirectory 'Help/aotdemo.hlp'))) {
    if (-not (Test-Path $file)) { throw "The publish directory has no $file." }
}

# A working directory unrelated to the executable: help and resources must be found beside the executable.
$foreign = Join-Path ([IO.Path]::GetTempPath()) "tsharpvision-aot-smoke-$PID"
New-Item -ItemType Directory -Force $foreign | Out-Null
Push-Location $foreign
try {
    $smokeSaid = @(& $exe --smoke 2>&1)
    $smoke = $LASTEXITCODE
    $smokeSaid | Write-Host
    & $exe --smoke --discover 2>&1 | Write-Host
    $discover = $LASTEXITCODE
}
finally {
    Pop-Location
    Remove-Item -Recurse -Force $foreign -ErrorAction SilentlyContinue
}

if ($smoke -ne 0) { throw "AotDemo --smoke exited with $smoke; expected 0." }
if ($discover -ne 4) { throw "AotDemo --smoke --discover exited with $discover; expected 4 (discovery refused under Native AOT)." }
$summary.Add((Assert-Framework $Framework $smokeSaid 'AotDemo'))

$summary.Add("AotDemo sha256 $((Get-FileHash -Algorithm SHA256 $exe).Hash.ToLowerInvariant()), 0 IL warnings, $otherWarnings other warnings; self-check on the null driver: exit code $smoke; discovery refused: exit code $discover")

$runs = @(foreach ($one in $Driver) { if ($one -eq 'sdlgpu') { $Backend | ForEach-Object { , @('sdlgpu', $_) } } else { , @($one, '') } })
foreach ($run in $runs) {
    $name, $wanted = $run
    $report = "$OutputDirectory.$($wanted ? $wanted : $name).log"
    $arguments = @('--driver', $name, '--script', '--no-fallback', '--log', $report)
    $saved = $env:TSHARPVISION_SDLGPU_BACKEND, $env:TSHARPVISION_SDLGPU_DIAGNOSTICS
    try {
        if ($name -eq 'sdlgpu') { $env:TSHARPVISION_SDLGPU_BACKEND = $wanted; $env:TSHARPVISION_SDLGPU_DIAGNOSTICS = '1' }
        if ($name -ne 'terminal') { & $exe @arguments *> "$report.out" }
        elseif ($IsMacOS) { & script -q "$report.out" /bin/sh -c 'stty rows 30 cols 100; exec "$0" "$@"' $exe @arguments > $null }
        else { & script -q -e -c "stty rows 30 cols 100; '$exe' $(($arguments | ForEach-Object { "'$_'" }) -join ' ')" "$report.out" > $null }
        $exit = $LASTEXITCODE
    }
    finally { $env:TSHARPVISION_SDLGPU_BACKEND, $env:TSHARPVISION_SDLGPU_DIAGNOSTICS = $saved }
    $used = $name
    if ($name -eq 'sdlgpu') {
        $said = Get-Content -Raw "$report.out"
        $shaders = $said -match 'GPU pipeline active' ? 'shaders' : 'NO shader pipeline'
        $used = $said -match '\bbackend=(\S+) videoDriver=(\S+)' ? "sdlgpu, backend $($Matches[1]), video driver $($Matches[2]), $shaders" : 'sdlgpu, backend unknown'
        if ($exit -eq 0 -and $used -notlike "*backend $wanted, *, shaders") { throw "AotDemo was to use the shaders of $wanted but reported: $used (log: $report.out)." }
    }
    $summary.Add("self-check on ${used}: exit code $exit")
    if ($exit -ne 0) {
        Get-Content "$report.out" -Tail 20 | Write-Host
        throw "AotDemo --driver $name --script exited with $exit; expected 0 (log: $report.out)."
    }
    if (-not (Test-Path $report)) { throw "AotDemo --driver $name wrote no report." }
}
$ran = @($runs | ForEach-Object { $_[1] ? "sdlgpu $($_[1])" : $_[0] })
$summary.Add("not executed: $(@('console', 'terminal', 'sdl', 'sdlgpu direct3d12', 'sdlgpu vulkan', 'sdlgpu metal' | Where-Object { $_ -notin $ran }) -join ', ')")

# The semantic adapters decide from virtual dispatch which views they describe; this probe checks that decision as a
# Native AOT executable, where the member metadata of application types is not available to reflection.
$probeProject = Join-Path $root 'tests/AotProbes/SemanticTrustProbe/SemanticTrustProbe.csproj'
$probeLog = "$probeOutput.publish.log"
& dotnet publish $probeProject -c Release -r $RuntimeIdentifier -o $probeOutput -p:TrimmerSingleWarn=false --artifacts-path $work $restore (Get-FrameworkArgument $Framework) 2>&1 | Tee-Object -FilePath $probeLog
if ($LASTEXITCODE -ne 0) { throw "Semantic trust probe publish failed with exit code $LASTEXITCODE (log: $probeLog)." }
$otherWarnings = Assert-CleanPublish 'Semantic trust probe' $probeLog
$said = @(& (Join-Path $probeOutput (Get-ExecutableName 'TSharpVision.SemanticTrustProbe')))
$said | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) { throw "Semantic trust probe exited with $LASTEXITCODE; expected 0." }

$summary.Add((Assert-Framework $Framework $said 'the semantic trust probe'))
$summary.Add("semantic trust probe: exit code 0, 0 IL warnings, $otherWarnings other warnings")
if ((Get-SourceFingerprint) -ne $source) { throw 'The sources changed while the programs were published; start again.' }
$passed = $true
}
catch { $summary.Add("FAILED: $_"); throw }
finally {
    $env:NoWarn = $savedNoWarn
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
    if ($passed) { $summary.Add('passed') }
    $summary | Set-Content "$OutputDirectory.summary.txt"
    $summary | ForEach-Object { Write-Host $_ }
}
Write-Host "Native AOT smoke passed: publish without IL warnings, self-check passed, discovery refused, semantic trust probe passed."
$global:LASTEXITCODE = 0
