<#
.SYNOPSIS
Selects the .NET SDK for the commands that follow in this repository, by writing a global.json, and checks the choice.

.DESCRIPTION
For CI and release jobs. Without a global.json dotnet takes the newest SDK of the computer, and the images of the runners
bring SDKs of their own. The file is not part of the repository: a developer may build with any SDK from .NET 10 on. An
existing global.json is not replaced.

.PARAMETER Channel
10.0 or 11.0. The newest installed SDK of that channel is taken, never one of another.

.EXAMPLE
pwsh ./scripts/select-sdk.ps1 -Channel 11.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('10.0', '11.0')]
    [string] $Channel
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$file = Join-Path $root 'global.json'
if (Test-Path $file) { throw "$file exists already." }
[ordered]@{ sdk = [ordered]@{ version = "$Channel.100"; rollForward = 'latestFeature'; allowPrerelease = $false } } | ConvertTo-Json | Set-Content -Encoding utf8 $file
Push-Location $root
try {
    $version = "$(& dotnet --version)"
    if ($LASTEXITCODE -ne 0 -or -not $version.StartsWith("$Channel.")) { throw "The SDK would be '$version', not one of $Channel." }
    Write-Host "SDK $version selected. Installed:"
    & dotnet --list-sdks | Out-Host
    & dotnet --list-runtimes | Out-Host
}
finally { Pop-Location }
$global:LASTEXITCODE = 0
