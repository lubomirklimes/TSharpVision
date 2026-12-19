<#
.SYNOPSIS
Publishes the AotDemo sample as a Native AOT executable and runs its headless self-check.

.DESCRIPTION
The regression gate for the explicit-driver Native AOT path (TSharpVisionRuntime.UseDriver): the publish must succeed
with no IL (trim or AOT) warning, the help and resource files must be beside the executable, and the self-check must
pass when the executable runs from another working directory. Driver discovery must still be refused under Native AOT.

Runs on Windows x64 (CI: windows-latest), which provides the MSVC linker the Native AOT compiler needs. It verifies
win-x64 only; it says nothing about Linux, macOS or arm64.

.PARAMETER OutputDirectory
Publish directory. Defaults to artifacts/aot-smoke/win-x64.

.PARAMETER Sdl
Publishes the SDL tier (-p:AotDemoSdl=true) instead of the text tier. The self-check still uses the null driver, so
no window or GPU is needed.

.EXAMPLE
pwsh ./scripts/aot-smoke.ps1
#>
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [switch] $Sdl
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'samples/TSharpVision.Samples.AotDemo/TSharpVision.Samples.AotDemo.csproj'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/aot-smoke/win-x64' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$log = "$OutputDirectory.publish.log"

# The Native AOT compiler finds the MSVC toolchain with vswhere; a non-developer shell may not have it on PATH.
$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if ((Test-Path $installer) -and ($env:PATH -split ';') -notcontains $installer) { $env:PATH += ";$installer" }

if (Test-Path $OutputDirectory) { Remove-Item -Recurse -Force $OutputDirectory }
New-Item -ItemType Directory -Force (Split-Path -Parent $OutputDirectory) | Out-Null
$publishArgs = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '-o', $OutputDirectory, '-p:TrimmerSingleWarn=false')
if ($Sdl) { $publishArgs += '-p:AotDemoSdl=true' }
Write-Host "dotnet $($publishArgs -join ' ')"
& dotnet @publishArgs 2>&1 | Tee-Object -FilePath $log
if ($LASTEXITCODE -ne 0) { throw "Native AOT publish failed with exit code $LASTEXITCODE (log: $log)." }

$ilWarnings = @(Select-String -Path $log -Pattern 'warning IL\d{4}' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique)
if ($ilWarnings.Count -gt 0) {
    $ilWarnings | ForEach-Object { Write-Host $_ }
    throw "Native AOT publish reported $($ilWarnings.Count) IL warning(s)."
}

$exe = Join-Path $OutputDirectory 'TSharpVision.Samples.AotDemo.exe'
foreach ($file in @($exe, (Join-Path $OutputDirectory 'aotdemo.tvr'), (Join-Path $OutputDirectory 'Help/aotdemo.hlp'))) {
    if (-not (Test-Path $file)) { throw "The publish directory has no $file." }
}

# A working directory unrelated to the executable: help and resources must be found beside the executable.
$foreign = Join-Path ([IO.Path]::GetTempPath()) "tsharpvision-aot-smoke-$PID"
New-Item -ItemType Directory -Force $foreign | Out-Null
Push-Location $foreign
try {
    & $exe --smoke
    $smoke = $LASTEXITCODE
    & $exe --smoke --discover 2>&1 | Write-Host
    $discover = $LASTEXITCODE
}
finally {
    Pop-Location
    Remove-Item -Recurse -Force $foreign -ErrorAction SilentlyContinue
}

if ($smoke -ne 0) { throw "AotDemo --smoke exited with $smoke; expected 0." }
if ($discover -ne 4) { throw "AotDemo --smoke --discover exited with $discover; expected 4 (discovery refused under Native AOT)." }

# The semantic adapters decide from virtual dispatch which views they describe; this probe checks that decision as a
# Native AOT executable, where the member metadata of application types is not available to reflection.
$probeProject = Join-Path $root 'tests/AotProbes/SemanticTrustProbe/SemanticTrustProbe.csproj'
$probeOutput = "$OutputDirectory-semantic-probe"
$probeLog = "$probeOutput.publish.log"
if (Test-Path $probeOutput) { Remove-Item -Recurse -Force $probeOutput }
& dotnet publish $probeProject -c Release -r win-x64 -o $probeOutput 2>&1 | Tee-Object -FilePath $probeLog
if ($LASTEXITCODE -ne 0) { throw "Semantic trust probe publish failed with exit code $LASTEXITCODE (log: $probeLog)." }
$probeWarnings = @(Select-String -Path $probeLog -Pattern 'warning IL\d{4}' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique)
if ($probeWarnings.Count -gt 0) {
    $probeWarnings | ForEach-Object { Write-Host $_ }
    throw "Semantic trust probe publish reported $($probeWarnings.Count) IL warning(s)."
}
& (Join-Path $probeOutput 'TSharpVision.SemanticTrustProbe.exe')
if ($LASTEXITCODE -ne 0) { throw "Semantic trust probe exited with $LASTEXITCODE; expected 0." }

Write-Host "Native AOT smoke passed: publish without IL warnings, self-check passed, discovery refused, semantic trust probe passed."
$global:LASTEXITCODE = 0
