<#
.SYNOPSIS
Checks complete styled GPU frames of a Native AOT executable and compares them with the same program under the JIT.

.DESCRIPTION
Publishes tests/AotProbes/StyledFrameProbe twice from the same source, as Native AOT and as a framework-dependent JIT
program, and runs both on every requested SDL GPU backend, one after another. The probe drives a small application
through the event queue, applies styled themes at run time and checks model state, fonts and pixels itself. This script
then requires every raw frame of the AOT run to be byte-identical to the JIT run on the same backend, and proves with
injected wrong expectations that the probe can fail. Any trim or AOT warning of the publish is a failure.

Publish writes publish.json: a fingerprint of the sources, which is also compiled into both programs, and the SHA-256 of
every published file. Run refuses programs that were published from other sources than those in this working copy, that
were changed or exchanged afterwards, or that say themselves that they were built from something else.

Needs the Native AOT linker of the system (Windows: MSVC, Linux: clang, macOS: Xcode command line tools), a desktop session
and a GPU with the backend's driver. Direct3D 12 and Vulkan on Windows, Vulkan on Linux, Metal on macOS; the probe checks
the backend that SDL really uses and names the device, which may be a software one. The probe's window is shown outside the
desktop, without focus, where the window system allows that (Wayland does not). summary.txt says what was executed where.

.PARAMETER OutputDirectory
Where the programs (aot, jit), logs and frames go. Defaults to artifacts/aot-smoke/styled. It is replaced.

.PARAMETER Backend
The backends to run, one after another. Default: all that this system can have.

.PARAMETER RuntimeIdentifier
The runtime identifier to publish for. Only that of this system, the default, is accepted: the programs are run.

.PARAMETER Framework
The framework of the application; Run takes that of Publish and refuses another: net10.0 (default) or net11.0. The packages and libraries are net10.0 in both cases.
net11.0 needs the .NET 11 SDK; the .NET 10 runtime must be there as well, for the tools that the build runs.

.PARAMETER Stage
All (default), Publish or Run. Run uses what an earlier Publish left in OutputDirectory and needs no compiler. It fails
when that is missing, stale or foreign; publish again then.

.EXAMPLE
pwsh ./scripts/aot-styled-smoke.ps1 -Backend vulkan
#>
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [ValidateSet('direct3d12', 'vulkan', 'metal')]
    [string[]] $Backend,
    [string] $RuntimeIdentifier,
    [ValidateSet('All', 'Publish', 'Run')]
    [string] $Stage = 'All',
    [ValidateSet('net10.0', 'net11.0')]
    [string] $Framework = 'net10.0'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'platform.ps1')
if (-not $RuntimeIdentifier) { $RuntimeIdentifier = Get-LocalRuntimeIdentifier }
Assert-LocalRuntimeIdentifier $RuntimeIdentifier
if (-not $Backend) { $Backend = Get-LocalGpuBackends }
Assert-LocalGpuBackends $Backend
Initialize-DotnetRoot

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'tests/AotProbes/StyledFrameProbe/StyledFrameProbe.csproj'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/aot-smoke/styled' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$frameNames = @('modern-light-modal', 'classic', 'modern-light', 'modern-dark', 'fixture-computer')
$exeName = Get-ExecutableName 'TSharpVision.StyledFrameProbe'

$manifestPath = Join-Path $OutputDirectory 'publish.json'

# Everything of this repository that decides what the programs do: the library sources with their shaders and data, the
# translations that the core library embeds, the probe, its theme, the build files above the probe, and these scripts.
function Get-SourceFingerprint {
    return Get-TreeFingerprint $root @('src', 'resources/localization', 'tests/AotProbes/StyledFrameProbe', 'tests/Fixtures/Themes/fixture-computer') `
        @('.', 'tests', 'tests/AotProbes') @('scripts/aot-styled-smoke.ps1', 'scripts/platform.ps1')
}

# The published files of one kind: relative path -> SHA-256.
function Get-PublishedFiles([string] $Kind) {
    $folder = Join-Path $OutputDirectory $Kind
    $map = [ordered]@{}
    if (Test-Path $folder) {
        foreach ($file in Get-ChildItem -LiteralPath $folder -Recurse -File -Force | Sort-Object FullName) {
            $map[[IO.Path]::GetRelativePath($folder, $file.FullName).Replace('\', '/')] = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()
        }
    }
    return $map
}

# Stops unless the programs in OutputDirectory are the ones that Publish made from the present sources.
function Assert-Published {
    if (-not (Test-Path $manifestPath)) { throw "No $manifestPath; the programs cannot be identified. Run the Publish stage first." }
    $manifest = Get-Content -Raw $manifestPath | ConvertFrom-Json -AsHashtable
    $source = Get-SourceFingerprint
    $found = @()
    if ($manifest['source'] -ne $source) {
        $found += "STALE: published from sources $($manifest['source']) at $($manifest['published']), the sources are now $source"
    }
    if ($manifest['rid'] -ne $RuntimeIdentifier) { $found += "FOREIGN: published for $($manifest['rid']), requested is $RuntimeIdentifier" }
    if ($manifest['framework'] -ne $Framework) { $found += "FOREIGN: published for $($manifest['framework']), requested is $Framework" }
    foreach ($kind in 'aot', 'jit') {
        $wanted = $manifest['files'][$kind]
        $actual = Get-PublishedFiles $kind
        $different = @(@($wanted.Keys) + @($actual.Keys) | Sort-Object -Unique | Where-Object { $wanted[$_] -ne $actual[$_] })
        if ($different.Count -gt 0) { $found += "FOREIGN: $kind has $($different.Count) file(s) that Publish did not write or that are missing: $($different -join ', ')"; continue }
        $exe = Join-Path $OutputDirectory "$kind/$exeName"
        if (-not (Test-Path $exe)) { $found += "FOREIGN: $kind has no $exeName"; continue }
        # The files are those of publish.json (others are never started). The program must say the same of itself.
        $log = Join-Path $OutputDirectory "identify-$kind.log"
        $exit = Invoke-Probe $kind $log @('--identify')
        $answer = @(Get-Content $log)[0]
        if ($exit -ne 0 -or $answer -ne "runtime=$kind source=$($manifest['source'])") {
            $found += "FOREIGN: $kind/$exeName says '$answer' (exit code $exit), expected 'runtime=$kind source=$($manifest['source'])'"
        }
    }
    if ($found.Count -gt 0) {
        $found | ForEach-Object { Write-Host "PROBLEM: $_" }
        throw "The published programs are not those of the present sources; nothing was tested. Run the Publish stage again. $($found -join '; ')"
    }
    Write-Host "Programs identified: source $source, SDK $($manifest['sdk']), published $($manifest['published'])."
}

function Publish-Probe([string] $Kind, [string[]] $Extra) {
    $target = Join-Path $OutputDirectory $Kind
    $log = Join-Path $OutputDirectory "$Kind.publish.log"
    $publishArgs = @('publish', $project, '-c', 'Release', '-r', $RuntimeIdentifier, '-o', $target,
        '--artifacts-path', $script:work, $script:restore, '-p:TrimmerSingleWarn=false', "-p:ProbeSource=$script:source", (Get-FrameworkArgument $Framework)) + $Extra
    Write-Host "dotnet $($publishArgs -join ' ')"
    & dotnet @publishArgs 2>&1 | Tee-Object -FilePath $log | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Kind publish failed with exit code $LASTEXITCODE (log: $log)." }
    $lines = @(Get-Content $log)
    $bad = @($lines | Where-Object { $_ -match 'warning IL\d{4}|(AOT|Trim) analysis warning|warning [^:]*(trim|\bAOT\b)' } | Sort-Object -Unique)
    if ($bad.Count -gt 0) {
        $bad | ForEach-Object { Write-Host $_ }
        throw "$Kind publish reported $($bad.Count) trim or AOT warning(s) (log: $log)."
    }
    Write-Host "$Kind publish: $($lines.Count) log lines, 0 trim or AOT warnings, $(@($lines | Where-Object { $_ -match ': warning ' }).Count) other warnings."
}

# Runs the probe with a time limit; its output goes to the log. Returns the exit code.
function Invoke-Probe([string] $Kind, [string] $Log, [string[]] $Arguments) {
    $exe = Join-Path $OutputDirectory "$Kind/$exeName"
    if (-not (Test-Path $exe)) { throw "No $exe; run the Publish stage first." }
    $process = Start-Process -FilePath $exe -ArgumentList $Arguments -PassThru -NoNewWindow `
        -RedirectStandardOutput $Log -RedirectStandardError "$Log.err"
    $null = $process.Handle # keeps the exit code readable
    if (-not $process.WaitForExit(120000)) {
        $process.Kill()
        throw "The $Kind probe did not end within 120 s (log: $Log)."
    }
    $process.WaitForExit()
    Add-Content $Log (@(Get-Content "$Log.err") + "exit code $($process.ExitCode)")
    Remove-Item "$Log.err"
    return $process.ExitCode
}

if ($Stage -ne 'Run') {
    Initialize-NativeToolchain
    if (Test-Path $OutputDirectory) { Remove-Item -Recurse -Force $OutputDirectory }
    New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
    # Intermediate files of this script alone, always new: a compiler that is skipped as up to date reports no warning.
    $script:work = "$OutputDirectory-build"
    if (Test-Path $script:work) { Remove-Item -Recurse -Force $script:work }
    $script:source = Get-SourceFingerprint
    $script:restore = New-RestoreArgument $script:work
    $restoreLine = Get-RestoreLine $project $script:restore
    try {
        Publish-Probe 'aot' @()
        Publish-Probe 'jit' @('-p:PublishAot=false', '--self-contained', 'false')
    }
    finally { Remove-Item -Recurse -Force $script:work -ErrorAction SilentlyContinue }
    if ((Get-SourceFingerprint) -ne $script:source) { throw 'The sources changed while the programs were published; publish again.' }
    [ordered]@{
        source = $script:source; sdk = "$(& dotnet --version)"; rid = $RuntimeIdentifier; framework = $Framework; published = [DateTime]::UtcNow.ToString('o'); restore = $restoreLine
        files = [ordered]@{ aot = Get-PublishedFiles 'aot'; jit = Get-PublishedFiles 'jit' }
    } | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 $manifestPath
}
if ($Stage -eq 'Publish') { $global:LASTEXITCODE = 0; return }

$summaryPath = Join-Path $OutputDirectory 'summary.txt'
if (Test-Path $summaryPath) { Remove-Item $summaryPath }
Assert-Published

$problems = @()
$summary = [Collections.Generic.List[string]]::new()
$summary.Add((Get-PlatformLine))
$summary.Add("source $((Get-Content -Raw $manifestPath | ConvertFrom-Json).source), programs for $RuntimeIdentifier and $Framework")
$summary.Add((Get-Content -Raw $manifestPath | ConvertFrom-Json).restore)
foreach ($name in $Backend) {
    foreach ($kind in 'aot', 'jit') {
        $frames = Join-Path $OutputDirectory "frames/$name/$kind"
        if (Test-Path $frames) { Remove-Item -Recurse -Force $frames }
        $log = Join-Path $OutputDirectory "$name-$kind.log"
        $exit = Invoke-Probe $kind $log @('--backend', $name, '--expect-runtime', $kind, '--out', "`"$frames`"")
        if ($exit -ne 0) {
            Get-Content $log | Where-Object { $_ -match 'FAIL|exit code' } | ForEach-Object { Write-Host $_ }
            $problems += "$name ${kind}: exit code $exit (log: $log)"
        }
        if ($exit -eq 0) { $summary.Add((Assert-Framework $Framework (Get-Content $log) "$name $kind")) }
        $said = @(Get-Content $log | Where-Object { $_ -match '^(gpu |PASSED|FAILED)' } | ForEach-Object { $_.Trim() })
        $summary.Add("$name ${kind}: exit code $exit; $($said.Count -gt 0 ? ($said -join '; ') : 'no device was reached')")
    }
    foreach ($frame in $frameNames) {
        $files = 'aot', 'jit' | ForEach-Object { Join-Path $OutputDirectory "frames/$name/$_/$frame.rgba" }
        if (@($files | Where-Object { -not (Test-Path $_) }).Count -gt 0) { $problems += "$name ${frame}: a frame is missing"; continue }
        $hashes = @($files | ForEach-Object { (Get-FileHash -Algorithm SHA256 $_).Hash.ToLowerInvariant() })
        $same = $hashes[0] -eq $hashes[1]
        $line = "{0,-10} {1,-19} {2}  aot {3}  jit {4}" -f $name, $frame, ($same ? 'identical' : 'DIFFERENT'), $hashes[0], $hashes[1]
        $summary.Add($line)
        Write-Host $line
        if (-not $same) { $problems += "$name ${frame}: the AOT frame differs from the JIT frame" }
    }
    # A wrong desktop colour in each of three themes, a wrong file for the theme's two fonts, a wrong text: exactly these fail.
    foreach ($fault in 'pixel', 'font', 'model') {
        $expected = @{ pixel = 3; font = 2; model = 1 }[$fault]
        $log = Join-Path $OutputDirectory "$name-inject-$fault.log"
        $exit = Invoke-Probe 'aot' $log @('--backend', $name, '--inject-failure', $fault, '--out', "`"$(Join-Path $OutputDirectory "frames/$name/inject-$fault")`"")
        $failed = @(Get-Content $log | Where-Object { $_ -match '^\s+FAIL' })
        $summary.Add("$name wrong $fault expectation: exit code $exit, $($failed.Count) failed check(s)")
        Write-Host $summary[-1]
        if ($exit -ne 1 -or $failed.Count -ne $expected) { $problems += "$name injected $fault failure: exit code $exit with $($failed.Count) failed check(s); expected 1 and $expected" }
    }
}

$summary.Add("not executed: $(@('direct3d12', 'vulkan', 'metal' | Where-Object { $_ -notin $Backend }) -join ', ')")
$summary.Add($problems.Count -eq 0 ? 'passed' : "FAILED: $($problems -join '; ')")
$summary | Set-Content $summaryPath
$summary | Where-Object { $_ -match '^(platform|source|not executed)|; ' } | ForEach-Object { Write-Host $_ }
if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host "PROBLEM: $_" }
    throw "Styled Native AOT smoke failed with $($problems.Count) problem(s)."
}
Write-Host "Styled Native AOT smoke passed on $($Backend -join ', '): all checks passed, AOT frames identical to JIT frames, injected failures detected."
$global:LASTEXITCODE = 0
