# Which package was restored: compares a NuGet package with what a restore resolved. Dot-sourced by the consumer scripts:
#   . (Join-Path $PSScriptRoot 'package-identity.ps1')
# Defines functions only. Windows, Linux and macOS; PowerShell 7. It only reads packages.
#
# NuGet records a hash of the content (project.assets.json: sha512, .nupkg.metadata: contentHash). For an unsigned package that
# is the SHA-512 of the file. For a signed one, as every package from nuget.org is, the signature is left out: it is the
# SHA-512 of the archive as it was before .signature.p7s was added. Comparing hashes says which package it is and nothing
# about who signed it; the signature is a question of its own, answered by 'dotnet nuget verify'.

# The parts of the archive that matter here: end record, central directory and the entry of the signature, if there is one.
function Read-PackageDirectory([byte[]] $Bytes, [string] $Path) {
    $end = -1
    for ($i = $Bytes.Length - 22; $i -ge 0 -and $i -ge $Bytes.Length - 22 - 65535; $i--) {
        if ([BitConverter]::ToUInt32($Bytes, $i) -eq 0x06054b50 -and $i + 22 + [BitConverter]::ToUInt16($Bytes, $i + 20) -eq $Bytes.Length) { $end = $i; break }
    }
    if ($end -lt 0) { throw "$Path is not a complete ZIP archive." }
    $count = [int] [BitConverter]::ToUInt16($Bytes, $end + 10)
    [long] $size = [BitConverter]::ToUInt32($Bytes, $end + 12)
    [long] $start = [BitConverter]::ToUInt32($Bytes, $end + 16)
    if ($count -eq 0xFFFF -or $size -eq 0xFFFFFFFFL -or $start -eq 0xFFFFFFFFL) { throw "$Path is a ZIP64 archive, which these scripts do not read." }
    if ($start + $size -ne $end) { throw "$Path has a damaged central directory." }
    $records = [Collections.Generic.List[object]]::new()
    [long] $at = $start
    for ($n = 0; $n -lt $count; $n++) {
        if ($at + 46 -gt $end -or [BitConverter]::ToUInt32($Bytes, $at) -ne 0x02014b50) { throw "$Path has a damaged central directory." }
        $nameLength = [BitConverter]::ToUInt16($Bytes, $at + 28)
        $length = 46 + $nameLength + [BitConverter]::ToUInt16($Bytes, $at + 30) + [BitConverter]::ToUInt16($Bytes, $at + 32)
        if ($at + $length -gt $end) { throw "$Path has a damaged central directory." }
        $records.Add([pscustomobject]@{
                At = $at; Length = $length; Offset = [long] [BitConverter]::ToUInt32($Bytes, $at + 42)
                Name = [Text.Encoding]::UTF8.GetString($Bytes, $at + 46, $nameLength)
            })
        $at += $length
    }
    if ($at -ne $end) { throw "$Path has a damaged central directory." }
    $signatures = @($records | Where-Object { $_.Name -ceq '.signature.p7s' })
    if ($signatures.Count -gt 1) { throw "$Path has more than one signature entry." }
    return [pscustomobject]@{ End = $end; Start = $start; Size = $size; Count = $count; Records = $records; Signature = $signatures.Count -eq 1 ? $signatures[0] : $null }
}

# Whether the package carries a signature. Not whether that signature is valid.
function Test-PackageSigned([string] $Path) {
    return $null -ne (Read-PackageDirectory ([IO.File]::ReadAllBytes($Path)) $Path).Signature
}

# NuGet's content hash, in Base64 as NuGet writes it.
function Get-PackageContentHash([string] $Path) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    $zip = Read-PackageDirectory $bytes $Path
    $hash = [Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA512)
    try {
        if ($null -eq $zip.Signature) { $hash.AppendData($bytes) }
        else {
            $signature = $zip.Signature
            # The entry of the signature ends where the next one begins, or the central directory.
            $after = @($zip.Records | Where-Object { $_.Offset -gt $signature.Offset } | ForEach-Object Offset | Sort-Object) + $zip.Start
            [long] $next = $after[0]
            [long] $removed = $next - $signature.Offset
            if ($removed -le 0 -or [BitConverter]::ToUInt32($bytes, $signature.Offset) -ne 0x04034b50) { throw "$Path has a damaged signature entry." }
            $hash.AppendData($bytes, 0, $signature.Offset)
            $hash.AppendData($bytes, $next, $zip.Start - $next)
            foreach ($record in $zip.Records) {
                if ($record -eq $signature) { continue }
                $header = [byte[]]::new($record.Length)
                [Array]::Copy($bytes, $record.At, $header, 0, $record.Length)
                if ($record.Offset -gt $signature.Offset) { [BitConverter]::GetBytes([uint32] ($record.Offset - $removed)).CopyTo($header, 42) }
                $hash.AppendData($header)
            }
            $last = [byte[]]::new($bytes.Length - $zip.End)
            [Array]::Copy($bytes, $zip.End, $last, 0, $last.Length)
            [BitConverter]::GetBytes([uint16] ($zip.Count - 1)).CopyTo($last, 8)
            [BitConverter]::GetBytes([uint16] ($zip.Count - 1)).CopyTo($last, 10)
            [BitConverter]::GetBytes([uint32] ($zip.Size - $signature.Length)).CopyTo($last, 12)
            [BitConverter]::GetBytes([uint32] ($zip.Start - $removed)).CopyTo($last, 16)
            $hash.AppendData($last)
        }
        return [Convert]::ToBase64String($hash.GetHashAndReset())
    }
    finally { $hash.Dispose() }
}

# What the package itself says it is, from its .nuspec: "Id/Version".
function Get-PackageIdentity([string] $Path) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $entries = @($archive.Entries | Where-Object { $_.FullName -match '^[^/\\]+\.nuspec$' })
        if ($entries.Count -ne 1) { throw "$Path has $($entries.Count) .nuspec files." }
        $reader = [IO.StreamReader]::new($entries[0].Open())
        try { $metadata = ([xml] $reader.ReadToEnd()).package.metadata } finally { $reader.Dispose() }
        return "$($metadata.id)/$($metadata.version)"
    }
    finally { $archive.Dispose() }
}

# Checks the signature of a signed package with NuGet and the trust it has on this system. An unsigned one, as packed locally,
# has nothing to check. Returns what the package is and, for a repository's signature, whose; throws when a signature is there
# and NuGet does not accept it.
function Assert-PackageSignature([string] $Path) {
    if (-not (Test-PackageSigned $Path)) { return 'unsigned' }
    $language = $env:DOTNET_CLI_UI_LANGUAGE
    $env:DOTNET_CLI_UI_LANGUAGE = 'en'
    try { $output = @(& dotnet nuget verify --all $Path -v normal 2>&1 | ForEach-Object { "$_" }) } finally { $env:DOTNET_CLI_UI_LANGUAGE = $language }
    if ($LASTEXITCODE -ne 0) { throw "$Path has a signature that NuGet does not accept (dotnet nuget verify, exit code $LASTEXITCODE):`n$($output -join "`n")" }
    $origin = @($output | Where-Object { $_ -match '^\s*(Signature type|Service index|Owners): ' } | ForEach-Object { $_.Trim() })
    return "signature verified by dotnet nuget verify$($origin.Count -gt 0 ? ": $($origin -join ', ')" : '')"
}

# The restore took this package and no other: the feed's package is what its name says, NuGet resolved its content, and the
# package folder holds the same file. -ResolvedHash is sha512 of the library in project.assets.json. Returns a line for a report.
function Assert-RestoredPackage([string] $Feed, [string] $PackageFolder, [string] $Id, [string] $Version, [string] $ResolvedHash) {
    $source = Join-Path $Feed "$Id.$Version.nupkg"
    if (-not (Test-Path -LiteralPath $source)) { throw "$Feed has no $Id $Version." }
    $identity = Get-PackageIdentity $source
    if ($identity -ne "$Id/$Version") { throw "$source says that it is $identity." }
    $expected = Get-PackageContentHash $source
    if ($ResolvedHash -cne $expected) { throw "$Id $Version was not restored from $Feed (the content hash differs)." }

    $name = "$Id/$Version".ToLowerInvariant()
    $folder = Join-Path $PackageFolder $name
    $restored = Join-Path $folder "$($name.Replace('/', '.')).nupkg"
    if (-not (Test-Path -LiteralPath $restored)) { throw "$PackageFolder has no $Id $Version." }
    if ((Get-FileHash -Algorithm SHA256 $restored).Hash -ne (Get-FileHash -Algorithm SHA256 $source).Hash) { throw "$restored is not the file in $Feed." }
    $recorded = (Get-Content -Raw (Join-Path $folder '.nupkg.metadata') | ConvertFrom-Json).contentHash
    if ($recorded -cne $expected) { throw "$folder was extracted from another package (the recorded content hash differs)." }
    return "restored $Id $Version from the local feed (content hash and file match; $(Assert-PackageSignature $source)), into $PackageFolder"
}
