<#
.SYNOPSIS
Checks package-identity.ps1: which packages it takes for the restored ones, and which it must refuse.

.DESCRIPTION
Builds small packages in a temporary folder, unsigned and with a signature entry that is no signature, and a package folder
as a restore leaves it. Nothing is restored, installed or sent anywhere, and no package that is passed in is changed.

.PARAMETER SignedPackage
Packages with a real signature, for example from nuget.org. For each, the content hash must be the one that
'dotnet nuget verify' reports, the signature must be accepted, and a changed copy must be refused.

.EXAMPLE
pwsh ./scripts/package-identity-tests.ps1 -SignedPackage (Get-ChildItem ./feed/*.nupkg)
#>
[CmdletBinding()]
param([string[]] $SignedPackage = @())

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'package-identity.ps1')

$work = Join-Path ([IO.Path]::GetTempPath()) ("tsharpvision-identity-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:passed = 0
$language = $env:DOTNET_CLI_UI_LANGUAGE

function New-Package([string] $Folder, [string] $Id, [string] $Version, [string] $Text = 'content', [string] $FileVersion = $Version) {
    New-Item -ItemType Directory -Force $Folder | Out-Null
    $path = Join-Path $Folder "$Id.$FileVersion.nupkg"
    $archive = [IO.Compression.ZipFile]::Open($path, 'Create')
    try {
        foreach ($entry in @(@("$Id.nuspec", "<package><metadata><id>$Id</id><version>$Version</version></metadata></package>"), @('lib/net10.0/a.txt', $Text))) {
            $writer = [IO.StreamWriter]::new($archive.CreateEntry($entry[0]).Open())
            try { $writer.Write($entry[1]) } finally { $writer.Dispose() }
        }
    }
    finally { $archive.Dispose() }
    return $path
}

# Adds .signature.p7s as signing does: stored, between the last entry and the central directory. What is in it signs nothing.
function Add-SignatureEntry([string] $Path) {
    [byte[]] $bytes = [IO.File]::ReadAllBytes($Path)
    $zip = Read-PackageDirectory $bytes $Path
    [byte[]] $name = [Text.Encoding]::ASCII.GetBytes('.signature.p7s')
    [byte[]] $data = 1..40
    $common = [byte[]]::new(26) # from "version needed" to the lengths of name and extra field; the sum is not looked at
    $common[0] = 20
    [BitConverter]::GetBytes([uint32] $data.Length).CopyTo($common, 14)
    [BitConverter]::GetBytes([uint32] $data.Length).CopyTo($common, 18)
    [BitConverter]::GetBytes([uint16] $name.Length).CopyTo($common, 22)
    [byte[]] $local = [BitConverter]::GetBytes([uint32] 0x04034b50) + $common + $name + $data
    [byte[]] $record = [BitConverter]::GetBytes([uint32] 0x02014b50) + [byte[]] @(20, 0) + $common + [byte[]]::new(10) + [BitConverter]::GetBytes([uint32] $zip.Start) + $name
    [byte[]] $end = $bytes[$zip.End..($bytes.Length - 1)]
    [BitConverter]::GetBytes([uint16] ($zip.Count + 1)).CopyTo($end, 8)
    [BitConverter]::GetBytes([uint16] ($zip.Count + 1)).CopyTo($end, 10)
    [BitConverter]::GetBytes([uint32] ($zip.Size + $record.Length)).CopyTo($end, 12)
    [BitConverter]::GetBytes([uint32] ($zip.Start + $local.Length)).CopyTo($end, 16)
    [IO.File]::WriteAllBytes($Path, [byte[]] ($bytes[0..($zip.Start - 1)] + $local + $bytes[$zip.Start..($zip.End - 1)] + $record + $end))
}

# A package folder as a restore leaves it.
function New-Restored([string] $Folder, [string] $Package, [string] $Id, [string] $Version) {
    $target = Join-Path $Folder "$Id/$Version".ToLowerInvariant()
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item $Package (Join-Path $target "$Id.$Version.nupkg".ToLowerInvariant())
    @{ version = 2; contentHash = (Get-PackageContentHash $Package) } | ConvertTo-Json | Set-Content (Join-Path $target '.nupkg.metadata')
}

function Assert-That([string] $What, [bool] $Condition) {
    if (-not $Condition) { throw "FAILED: $What" }
    $script:passed++
    Write-Host "ok  $What"
}

function Assert-Refused([string] $What, [string] $Message, [scriptblock] $Action) {
    $said = $null
    try { & $Action | Out-Null } catch { $said = $_.Exception.Message }
    if ($null -eq $said) { throw "FAILED: $What was accepted" }
    Assert-That "refused: $What" ($said -match $Message)
}

# One byte of the compressed content of the last entry before the signature or the central directory.
function Edit-Package([string] $Path) {
    [byte[]] $bytes = [IO.File]::ReadAllBytes($Path)
    $zip = Read-PackageDirectory $bytes $Path
    $end = $null -ne $zip.Signature ? $zip.Signature.Offset : $zip.Start
    $bytes[$end - 1] = $bytes[$end - 1] -bxor 0xFF
    [IO.File]::WriteAllBytes($Path, $bytes)
}

try {
    $env:DOTNET_CLI_UI_LANGUAGE = 'en'
    $feed = Join-Path $work 'feed'
    $package = New-Package $feed 'Fixture' '1.0.0'
    $plain = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($package)))

    # Unsigned, as packed locally.
    Assert-That 'the content hash of an unsigned package is the SHA-512 of the file' ((Get-PackageContentHash $package) -ceq $plain)
    New-Restored (Join-Path $work 'good') $package 'Fixture' '1.0.0'
    Assert-That 'the unsigned package that was restored is accepted, and called unsigned' `
        ((Assert-RestoredPackage $feed (Join-Path $work 'good') 'Fixture' '1.0.0' $plain) -match 'content hash and file match; unsigned')

    # Another package under the same name and version.
    $other = New-Package (Join-Path $work 'other') 'Fixture' '1.0.0' 'something else'
    New-Restored (Join-Path $work 'substituted') $other 'Fixture' '1.0.0'
    Assert-Refused 'a substituted package' 'content hash differs' { Assert-RestoredPackage $feed (Join-Path $work 'substituted') 'Fixture' '1.0.0' (Get-PackageContentHash $other) }
    Assert-Refused 'a substituted file in the package folder' 'is not the file in' { Assert-RestoredPackage $feed (Join-Path $work 'substituted') 'Fixture' '1.0.0' $plain }
    New-Restored (Join-Path $work 'extracted') $package 'Fixture' '1.0.0'
    @{ version = 2; contentHash = (Get-PackageContentHash $other) } | ConvertTo-Json | Set-Content (Join-Path $work 'extracted/fixture/1.0.0/.nupkg.metadata')
    Assert-Refused 'a folder extracted from another package' 'recorded content hash differs' { Assert-RestoredPackage $feed (Join-Path $work 'extracted') 'Fixture' '1.0.0' $plain }

    # Another version, or none.
    $renamed = New-Package (Join-Path $work 'renamed') 'Fixture' '0.9.0' 'content' '1.0.0'
    New-Restored (Join-Path $work 'renamed-restored') $renamed 'Fixture' '1.0.0'
    Assert-Refused 'a package that has the wrong version inside' 'says that it is Fixture/0\.9\.0' { Assert-RestoredPackage (Join-Path $work 'renamed') (Join-Path $work 'renamed-restored') 'Fixture' '1.0.0' (Get-PackageContentHash $renamed) }
    Assert-Refused 'a version that the feed does not have' 'has no Fixture 1\.0\.1' { Assert-RestoredPackage $feed (Join-Path $work 'good') 'Fixture' '1.0.1' $plain }

    # Changed after the restore, or cut off.
    $tampered = Join-Path $work 'tampered'
    New-Item -ItemType Directory $tampered | Out-Null
    Copy-Item $package $tampered
    Edit-Package (Join-Path $tampered 'Fixture.1.0.0.nupkg')
    Assert-Refused 'a tampered package' 'content hash differs' { Assert-RestoredPackage $tampered (Join-Path $work 'good') 'Fixture' '1.0.0' $plain }
    $cut = Join-Path $work 'cut.nupkg'
    [IO.File]::WriteAllBytes($cut, [IO.File]::ReadAllBytes($package)[0..200])
    Assert-Refused 'a package that is cut off' 'not a complete ZIP' { Get-PackageContentHash $cut }

    # A signature entry: left out of the content hash, and no proof of anything by being there.
    $marked = New-Package (Join-Path $work 'marked') 'Fixture' '1.0.0'
    $before = Get-PackageContentHash $marked
    Assert-That 'a package without a signature is not taken for signed' (-not (Test-PackageSigned $marked))
    Add-SignatureEntry $marked
    Assert-That 'a signature entry is seen' (Test-PackageSigned $marked)
    Assert-That 'the content hash leaves the signature entry out' ((Get-PackageContentHash $marked) -ceq $before)
    Assert-That 'the SHA-512 of that file is another one' ([Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($marked))) -cne $before)
    New-Restored (Join-Path $work 'marked-restored') $marked 'Fixture' '1.0.0'
    Assert-Refused 'matching files with a signature that is none' 'signature that NuGet does not accept' { Assert-RestoredPackage (Join-Path $work 'marked') (Join-Path $work 'marked-restored') 'Fixture' '1.0.0' $before }

    foreach ($signed in $SignedPackage) {
        $file = (Resolve-Path -LiteralPath $signed).ProviderPath
        ($id, $version) = (Get-PackageIdentity $file) -split '/'
        Assert-That "$id $version is signed" (Test-PackageSigned $file)
        $said = @(& dotnet nuget verify --all $file -v normal 2>&1 | ForEach-Object { "$_" } | Where-Object { $_ -match '^Content hash: ' }) -replace '^Content hash: ', ''
        $hash = Get-PackageContentHash $file
        Assert-That "$id $version has the content hash that NuGet reports" ($said.Count -eq 1 -and $said[0] -ceq $hash)
        $folder = Join-Path $work "signed-$id"
        New-Restored $folder $file $id $version
        $copies = Join-Path $work "copy-$id"
        New-Item -ItemType Directory $copies | Out-Null
        $copy = Join-Path $copies "$id.$version.nupkg"
        Copy-Item -LiteralPath $file $copy
        Assert-That "$id $version is accepted with its signature" ((Assert-RestoredPackage $copies $folder $id $version $hash) -match 'signature verified')
        Edit-Package $copy
        Assert-Refused "$id $version with one byte changed" 'content hash differs' { Assert-RestoredPackage $copies $folder $id $version $hash }
        # Changed everywhere alike: the files agree with each other, and only the signature tells.
        $changed = Join-Path $work "changed-$id"
        New-Restored $changed $copy $id $version
        Assert-Refused "$id $version changed in the feed and in the package folder" 'signature that NuGet does not accept' { Assert-RestoredPackage $copies $changed $id $version (Get-PackageContentHash $copy) }
    }
}
finally {
    $env:DOTNET_CLI_UI_LANGUAGE = $language
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
Write-Host "Package identity: $script:passed checks passed."
$global:LASTEXITCODE = 0
