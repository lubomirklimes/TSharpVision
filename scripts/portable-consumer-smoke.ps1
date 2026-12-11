<#
.SYNOPSIS
Builds a TSharpVision application from freshly packed NuGet packages, the way a consumer does, and checks that it
deploys as one Native AOT executable and as one self-contained single-file executable, configured from code only.

.DESCRIPTION
1. Packs TSharpVision and TSharpVision.Drivers.Console into a local feed (or takes -PackageDirectory).
2. Copies tests/PackageConsumers/PortableApp to a temporary folder outside the repository, with a nuget.config that
   maps TSharpVision* to the local feed only, and an empty package folder for those packages. The restored packages
   must be byte-identical to the feed's (SHA-512 from project.assets.json).
3. Checks that the package's buildTransitive targets are imported and set the discovery switch off under Native AOT.
4. Publishes with PublishAot (no IL warnings allowed). The runtime payload must be the executable alone (a .pdb is
   allowed and reported separately). The executable is copied alone to a clean folder and run there; then a
   malformed, conflicting PortableApp.cfg is put beside it and in the working directory, and the output must not
   change. Controls: --legacy-config must reject that file (exit 6), --discover must be refused (exit 4).
5. Publishes a self-contained managed single-file executable (PublishAot=false) and runs the same checks, with
   DOTNET_BUNDLE_EXTRACT_BASE_DIR set to an empty folder, which must stay empty.

Windows x64 only (the Native AOT step needs the MSVC linker). It never pushes a package anywhere.

.PARAMETER OutputDirectory
Where packages, publish outputs and logs go. Defaults to artifacts/portable-consumer.

.PARAMETER PackageDirectory
A folder that already holds TSharpVision.<version>.nupkg and TSharpVision.Drivers.Console.<version>.nupkg.
When omitted, both are packed from the repository.

.EXAMPLE
pwsh ./scripts/portable-consumer-smoke.ps1
#>
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [string] $PackageDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/portable-consumer' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$runtime = 'win-x64'
$packages = @('TSharpVision', 'TSharpVision.Drivers.Console')

$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if ((Test-Path $installer) -and ($env:PATH -split ';') -notcontains $installer) { $env:PATH += ";$installer" }

function Invoke-Logged([string] $Name, [string[]] $Arguments) {
    $log = Join-Path $OutputDirectory "$Name.log"
    Write-Host "dotnet $($Arguments -join ' ')"
    & dotnet @Arguments 2>&1 | Out-File -FilePath $log -Encoding utf8
    if ($LASTEXITCODE -ne 0) {
        Get-Content $log -Tail 40 | Write-Host
        throw "dotnet $($Arguments[0]) failed with exit code $LASTEXITCODE (log: $log)."
    }
    $ilWarnings = @(Select-String -Path $log -Pattern 'warning IL\d{4}|error IL\d{4}' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique)
    if ($ilWarnings.Count -gt 0) {
        $ilWarnings | ForEach-Object { Write-Host $_ }
        throw "$Name reported $($ilWarnings.Count) IL diagnostic(s)."
    }
    return $log
}

function Get-Sha512([string] $Path) {
    $sha = [Security.Cryptography.SHA512]::Create()
    try {
        $stream = [IO.File]::OpenRead($Path)
        try { return [Convert]::ToBase64String($sha.ComputeHash($stream)) } finally { $stream.Dispose() }
    }
    finally { $sha.Dispose() }
}

function Invoke-App([string] $Exe, [string] $WorkingDirectory, [string[]] $Arguments, [hashtable] $Environment = @{}) {
    $saved = @{}
    foreach ($key in $Environment.Keys) {
        $saved[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $Environment[$key])
    }
    Push-Location $WorkingDirectory
    try {
        $output = & $Exe @Arguments 2>&1 | ForEach-Object { "$_" }
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = ($output -join "`n") }
    }
    finally {
        Pop-Location
        foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key]) }
    }
}

function Assert-Exit($Result, [int] $Expected, [string] $What) {
    Write-Host "--- $What (exit $($Result.ExitCode))"
    Write-Host $Result.Output
    if ($Result.ExitCode -ne $Expected) { throw "$What exited with $($Result.ExitCode); expected $Expected." }
}

# A configuration that would change the outcome, or fail, if TSharpVision parsed it.
$hostileConfig = "[driver]`nname=NoSuchDriver`n[graphics]`nfontFit=Bogus`nfontSize=-3`n[localization]`nlanguage=cs`n[sdl]`nbackend=nosuch`n"

if (Test-Path $OutputDirectory) { Remove-Item -Recurse -Force $OutputDirectory }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$work = Join-Path ([IO.Path]::GetTempPath()) ("tsharpvision-portable-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $work | Out-Null
$summary = [Collections.Generic.List[string]]::new()

try {
    # 1. Packages.
    if ($PackageDirectory) {
        $feed = [IO.Path]::GetFullPath($PackageDirectory)
    }
    else {
        $feed = Join-Path $OutputDirectory 'feed'
        foreach ($id in $packages) {
            $project = if ($id -eq 'TSharpVision') { 'src/TSharpVision/TSharpVision.csproj' } else { "src/$id/$id.csproj" }
            Invoke-Logged "pack-$id" @('pack', (Join-Path $root $project), '-c', 'Release', '-o', $feed) | Out-Null
        }
    }
    $version = $null
    foreach ($id in $packages) {
        $nupkg = Get-ChildItem $feed -Filter "$id.*.nupkg" | Where-Object { $_.Name -match "^$([regex]::Escape($id))\.(\d+\.\d+\.\d+[^\\]*)\.nupkg$" -and $_.Name -notmatch '\.symbols\.' } | Select-Object -First 1
        if (-not $nupkg) { throw "No $id package in $feed." }
        $packageVersion = [regex]::Match($nupkg.Name, "^$([regex]::Escape($id))\.(.+)\.nupkg$").Groups[1].Value
        if ($version -and $version -ne $packageVersion) { throw "Package versions differ: $version and $packageVersion." }
        $version = $packageVersion
    }
    $summary.Add("packages: $($packages -join ', ') $version from $feed")

    # 2. An isolated consumer.
    $app = Join-Path $work 'PortableApp'
    Copy-Item -Recurse (Join-Path $root 'tests/PackageConsumers/PortableApp') $app
    Get-ChildItem $app -Directory -Include bin, obj -Recurse | Remove-Item -Recurse -Force
    # Stop MSBuild from importing the repository's (or any parent folder's) build files.
    '<Project />' | Set-Content (Join-Path $work 'Directory.Build.props')
    '<Project />' | Set-Content (Join-Path $work 'Directory.Build.targets')
    '<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>' |
        Set-Content (Join-Path $work 'Directory.Packages.props')
    @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local-tsharpvision" value="$feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local-tsharpvision"><package pattern="TSharpVision" /><package pattern="TSharpVision.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content (Join-Path $work 'nuget.config')
    # Own package folder, so no TSharpVision package cached by an earlier build can be used.
    $packageCache = Join-Path $OutputDirectory 'packages'
    $env:NUGET_PACKAGES = $packageCache
    $csproj = Join-Path $app 'PortableApp.csproj'
    $common = @("-p:TSharpVisionVersion=$version", "-p:RuntimeIdentifier=$runtime")

    Invoke-Logged 'restore' (@('restore', $csproj, '-v', 'normal', '-p:PublishAot=true') + $common) | Out-Null
    $assets = Get-Content (Join-Path $app 'obj/project.assets.json') -Raw | ConvertFrom-Json
    foreach ($id in $packages) {
        $library = $assets.libraries."$id/$version"
        if (-not $library) { throw "project.assets.json does not resolve $id $version." }
        $expected = Get-Sha512 (Join-Path $feed "$id.$version.nupkg")
        if ($library.sha512 -ne $expected) { throw "$id $version was not restored from $feed (SHA-512 differs)." }
        $summary.Add("restored $id $version from the local feed (SHA-512 matches), into $packageCache")
    }
    if (@($assets.project.restore.sources.PSObject.Properties.Name | Where-Object { $_ -like "*$((Split-Path $feed -Leaf))*" }).Count -eq 0) {
        throw "The local feed is not among the restore sources."
    }

    # 3. The package's buildTransitive targets are imported and switch discovery off for Native AOT.
    $preprocessed = Join-Path $OutputDirectory 'preprocessed-aot.xml'
    Invoke-Logged 'preprocess' (@('msbuild', $csproj, "-pp:$preprocessed", '-p:PublishAot=true') + $common) | Out-Null
    $targetsPath = Join-Path $packageCache "tsharpvision/$version/buildTransitive/TSharpVision.targets"
    if (-not (Test-Path $targetsPath)) { throw "The restored package has no $targetsPath." }
    if (-not (Select-String -Path $preprocessed -SimpleMatch "tsharpvision\$version\buildTransitive\TSharpVision.targets" -Quiet)) {
        throw "The consumer project does not import the package's buildTransitive/TSharpVision.targets."
    }
    $option = & dotnet msbuild $csproj -getItem:RuntimeHostConfigurationOption -p:PublishAot=true @common | ConvertFrom-Json
    $switch = @($option.Items.RuntimeHostConfigurationOption | Where-Object { $_.Identity -eq 'TSharpVision.Drivers.ScreenDriverFactory.IsDiscoverySupported' })
    if ($switch.Count -ne 1 -or $switch[0].Value -ne 'false' -or $switch[0].Trim -ne 'true') {
        throw "The discovery switch is not set to false (Trim) for a Native AOT publish."
    }
    $summary.Add("buildTransitive/TSharpVision.targets imported from the package; discovery switch = false (Trim=true) under PublishAot")

    $hostileDir = Join-Path $work 'untrusted-cwd'
    New-Item -ItemType Directory -Force $hostileDir | Out-Null
    Set-Content (Join-Path $hostileDir 'PortableApp.cfg') $hostileConfig -NoNewline
    Set-Content (Join-Path $hostileDir '.tsvision.cfg') $hostileConfig -NoNewline

    foreach ($mode in @('aot', 'singlefile')) {
        $publishDir = Join-Path $OutputDirectory "publish-$mode"
        $publishArgs = @('publish', $csproj, '-c', 'Release', '-o', $publishDir) + $common
        if ($mode -eq 'aot') { $publishArgs += @('-p:PublishAot=true') }
        else { $publishArgs += @('-p:PublishAot=false', '-p:PublishSingleFile=true', '-p:SelfContained=true') }
        Invoke-Logged "publish-$mode" $publishArgs | Out-Null

        # 4. Inventory: the runtime payload must be the executable alone.
        $files = @(Get-ChildItem $publishDir -Recurse -File)
        $runtimeFiles = @($files | Where-Object { $_.Extension -ne '.pdb' })
        $symbols = @($files | Where-Object { $_.Extension -eq '.pdb' })
        $inventory = $files | ForEach-Object { "{0,12:N0}  {1}" -f $_.Length, $_.FullName.Substring($publishDir.Length + 1) }
        $inventory | Set-Content (Join-Path $OutputDirectory "inventory-$mode.txt")
        $summary.Add("${mode}: $($files.Count) file(s): $(($files | ForEach-Object { "$($_.Name) ($($_.Length) B)" }) -join ', ')")
        if ($runtimeFiles.Count -ne 1 -or $runtimeFiles[0].Name -ne 'PortableApp.exe') {
            throw "${mode}: the runtime payload is not one executable: $(($runtimeFiles | ForEach-Object Name) -join ', ')."
        }
        $summary.Add("${mode}: runtime payload = PortableApp.exe only; symbols (optional): $(($symbols | ForEach-Object Name) -join ', ')")

        # The executable alone, in a folder of its own.
        $clean = Join-Path $work "$mode-clean"
        New-Item -ItemType Directory -Force $clean | Out-Null
        Copy-Item $runtimeFiles[0].FullName $clean
        $exe = Join-Path $clean 'PortableApp.exe'
        $emptyCwd = Join-Path $work "$mode-empty-cwd"
        New-Item -ItemType Directory -Force $emptyCwd | Out-Null

        $extract = Join-Path $work "$mode-extract"
        New-Item -ItemType Directory -Force $extract | Out-Null
        $envs = @{ DOTNET_BUNDLE_EXTRACT_BASE_DIR = $extract }

        $baseline = Invoke-App $exe $emptyCwd @() $envs
        Assert-Exit $baseline 0 "${mode}: no configuration file anywhere"

        Set-Content (Join-Path $clean 'PortableApp.cfg') $hostileConfig -NoNewline
        $hostile = Invoke-App $exe $hostileDir @() $envs
        Assert-Exit $hostile 0 "${mode}: hostile PortableApp.cfg beside the executable and in the working directory"
        if ($hostile.Output -ne $baseline.Output) { throw "${mode}: the output changed with the hostile configuration files present." }

        $legacy = Invoke-App $exe $hostileDir @('--legacy-config') $envs
        Assert-Exit $legacy 6 "${mode}: control, --legacy-config reads the hostile file beside the executable"

        if ($mode -eq 'aot') {
            if ($baseline.Output -notmatch 'discovery switch: false') { throw "aot: the discovery switch is not false at run time." }
            $discover = Invoke-App $exe $hostileDir @('--discover') $envs
            Assert-Exit $discover 4 "aot: control, --discover (no UseDriver) is refused"
        }
        $extracted = @(Get-ChildItem $extract -Recurse -Force)
        if ($extracted.Count -ne 0) { throw "${mode}: files were extracted to $extract." }
        $summary.Add("${mode}: exit 0 with no file and with the hostile files (identical output); --legacy-config exit 6$(if ($mode -eq 'aot') { '; --discover exit 4' }); nothing extracted")
    }
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
    Remove-Item Env:NUGET_PACKAGES -ErrorAction SilentlyContinue
}

$summary | Set-Content (Join-Path $OutputDirectory 'summary.txt')
$summary | ForEach-Object { Write-Host $_ }
Write-Host "Portable consumer smoke passed."
$global:LASTEXITCODE = 0
