<#
.SYNOPSIS
Checks that the repository has no font, ROM, archive or theme but the listed ones.

.DESCRIPTION
Packages are checked by pack-local-packages.ps1 (-UseRepositoryVersion, with -ValidateOnly for existing ones), the TVDemo
archives by publish-tvdemo-release.ps1.

.EXAMPLE
pwsh ./scripts/verify-distribution.ps1
#>
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'distribution-guard.ps1')
Assert-RepositoryContent
$global:LASTEXITCODE = 0
