<#
.SYNOPSIS
Builds a TSharpVision application from freshly packed NuGet packages, the way a consumer does, and checks that it
deploys as one Native AOT executable and as one self-contained single-file executable, configured from code only.

.DESCRIPTION
1. Packs TSharpVision, TSharpVision.Drivers.Console and TSharpVision.Graphics into a local feed (or takes -PackageDirectory).
2. Copies tests/PackageConsumers/PortableApp to a temporary folder outside the repository, with a nuget.config that
   maps TSharpVision* to the local feed only, and an empty package folder for those packages. The restored packages
   must be byte-identical to the feed's (SHA-512 from project.assets.json).
3. Checks that the package's buildTransitive targets are imported and set the discovery switch off under Native AOT.
4. Publishes with PublishAot (no IL warnings allowed). The runtime payload must be the executable alone (debug
   symbols, .pdb, .dbg or .dSYM, are allowed and reported separately). The executable is copied alone to a clean folder and run there; then a
   malformed, conflicting PortableApp.cfg is put beside it and in the working directory, and the output must not
   change. Controls: --legacy-config must reject that file (exit 6), --discover must be refused (exit 4).
5. Publishes a self-contained managed single-file executable (PublishAot=false) and runs the same checks, with
   DOTNET_BUNDLE_EXTRACT_BASE_DIR set to an empty folder, which must stay empty.
6. Publishes tests/PackageConsumers/TvfConsumer with PublishAot from TSharpVision.Graphics alone, and runs it: it creates,
   saves, reads and changes a TVF font. No driver and no SDL package may be restored for it.

Needs the Native AOT linker of the system (MSVC, clang or the Xcode command line tools). summary.txt says where it was
executed. It never pushes a package anywhere.

.PARAMETER OutputDirectory
Where packages, publish outputs and logs go. Defaults to artifacts/portable-consumer.

.PARAMETER PackageDirectory
A folder that already holds the three packages.
When omitted, they are packed from the repository.

.PARAMETER Framework
The framework of the application: net10.0 (default) or net11.0. The packages and libraries are net10.0 in both cases.
net11.0 needs the .NET 11 SDK; the .NET 10 runtime must be there as well, for the tools that the build runs.

.EXAMPLE
pwsh ./scripts/portable-consumer-smoke.ps1
#>
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [string] $PackageDirectory,
    [ValidateSet('net10.0', 'net11.0')]
    [string] $Framework = 'net10.0'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'platform.ps1')

$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/portable-consumer' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$runtime = Get-LocalRuntimeIdentifier
$exeName = Get-ExecutableName 'PortableApp'
$packages = @('TSharpVision', 'TSharpVision.Drivers.Console') # of PortableApp
$packed = $packages + 'TSharpVision.Graphics'

Initialize-NativeToolchain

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
$summary.Add((Get-PlatformLine))
$source = Get-TreeFingerprint $root @('src/TSharpVision', 'src/TSharpVision.Drivers.Console', 'src/TSharpVision.Graphics', 'resources/localization', 'tests/PackageConsumers/PortableApp', 'tests/PackageConsumers/TvfConsumer') @('.', 'src') @('scripts/portable-consumer-smoke.ps1', 'scripts/platform.ps1')
$summary.Add($PackageDirectory ? "source of the packages unknown, consumer and scripts with $source, programs for $runtime" : "source $source, programs for $runtime")

try {
    # 1. Packages.
    if ($PackageDirectory) {
        $feed = [IO.Path]::GetFullPath($PackageDirectory)
    }
    else {
        $feed = Join-Path $OutputDirectory 'feed'
        $restore = New-RestoreArgument (Join-Path $work 'pack')
        foreach ($id in $packed) {
            $project = if ($id -eq 'TSharpVision') { 'src/TSharpVision/TSharpVision.csproj' } else { "src/$id/$id.csproj" }
            Invoke-Logged "pack-$id" @('pack', (Join-Path $root $project), '-c', 'Release', '-o', $feed, $restore) | Out-Null
        }
    }
    $version = $null
    foreach ($id in $packed) {
        $nupkg = Get-ChildItem $feed -Filter "$id.*.nupkg" | Where-Object { $_.Name -match "^$([regex]::Escape($id))\.(\d+\.\d+\.\d+[^\\]*)\.nupkg$" -and $_.Name -notmatch '\.symbols\.' } | Select-Object -First 1
        if (-not $nupkg) { throw "No $id package in $feed." }
        $packageVersion = [regex]::Match($nupkg.Name, "^$([regex]::Escape($id))\.(.+)\.nupkg$").Groups[1].Value
        if ($version -and $version -ne $packageVersion) { throw "Package versions differ: $version and $packageVersion." }
        $version = $packageVersion
    }
    $summary.Add("packages: $($packed -join ', ') $version from $feed")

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
    $common = @("-p:TSharpVisionVersion=$version", "-p:RuntimeIdentifier=$runtime", (Get-FrameworkArgument $Framework))

    $summary.Add("consumer $(Get-RestoreLine $csproj $common)")
    Invoke-Logged 'restore' (@('restore', $csproj, '-v', 'normal', '-p:PublishAot=true') + $common) | Out-Null
    $assets = Get-Content (Join-Path $app 'obj/project.assets.json') -Raw | ConvertFrom-Json
    foreach ($id in $packages) {
        $library = $assets.libraries."$id/$version"
        if (-not $library) { throw "project.assets.json does not resolve $id $version." }
        $expected = Get-Sha512 (Join-Path $feed "$id.$version.nupkg")
        if ($library.sha512 -ne $expected) { throw "$id $version was not restored from $feed (SHA-512 differs)." }
        $summary.Add("package $id $version sha256 $((Get-FileHash -Algorithm SHA256 (Join-Path $feed "$id.$version.nupkg")).Hash.ToLowerInvariant())")
        $summary.Add("restored $id $version from the local feed (SHA-512 matches), into $packageCache")
    }
    # A net11.0 application gets the net10.0 library of the package.
    $target = $assets.targets."$Framework/$runtime"
    if (-not $target) { throw "The consumer was not restored for $Framework." }
    foreach ($id in $packages) {
        $library = @($target."$id/$version".compile.PSObject.Properties.Name)
        if ($library.Count -ne 1 -or $library[0] -ne "lib/net10.0/$id.dll") { throw "The $Framework consumer uses $($library -join ', ') of $id." }
    }
    $summary.Add("the $Framework consumer uses lib/net10.0 of the packages")
    if (@($assets.project.restore.sources.PSObject.Properties.Name | Where-Object { $_ -like "*$((Split-Path $feed -Leaf))*" }).Count -eq 0) {
        throw "The local feed is not among the restore sources."
    }

    # 3. The package's buildTransitive targets are imported and switch discovery off for Native AOT.
    $preprocessed = Join-Path $OutputDirectory 'preprocessed-aot.xml'
    Invoke-Logged 'preprocess' (@('msbuild', $csproj, "-pp:$preprocessed", '-p:PublishAot=true') + $common) | Out-Null
    $targetsPath = Join-Path $packageCache "tsharpvision/$version/buildTransitive/TSharpVision.targets"
    if (-not (Test-Path $targetsPath)) { throw "The restored package has no $targetsPath." }
    if (-not (Get-Content -Raw $preprocessed).Replace('\', '/').Contains("tsharpvision/$version/buildTransitive/TSharpVision.targets")) {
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
        $publishLog = Invoke-Logged "publish-$mode" $publishArgs
        if ($mode -eq 'aot' -and -not (Select-String -Quiet -LiteralPath $publishLog -Pattern 'Generating native code')) { throw "The application was not compiled to native code (log: $publishLog)." }

        # 4. Inventory: the runtime payload must be the executable alone.
        $files = @(Get-ChildItem $publishDir -Recurse -File -Force)
        $isSymbol = { $_.Extension -in '.pdb', '.dbg' -or $_.FullName -match '\.dSYM[\\/]' }
        $runtimeFiles = @($files | Where-Object { -not (& $isSymbol) })
        $symbols = @($files | Where-Object $isSymbol)
        $inventory = $files | ForEach-Object { "{0,12:N0}  {1}" -f $_.Length, $_.FullName.Substring($publishDir.Length + 1) }
        $inventory | Set-Content (Join-Path $OutputDirectory "inventory-$mode.txt")
        $summary.Add("${mode}: $($files.Count) file(s): $(($files | ForEach-Object { "$($_.Name) ($($_.Length) B)" }) -join ', ')")
        if ($runtimeFiles.Count -ne 1 -or $runtimeFiles[0].Name -cne $exeName) {
            throw "${mode}: the runtime payload is not one executable: $(($runtimeFiles | ForEach-Object Name) -join ', ')."
        }
        $summary.Add("${mode}: runtime payload = $exeName only; symbols (optional): $(($symbols | ForEach-Object Name) -join ', ')")

        # The executable alone, in a folder of its own.
        $clean = Join-Path $work "$mode-clean"
        New-Item -ItemType Directory -Force $clean | Out-Null
        Copy-Item $runtimeFiles[0].FullName $clean
        $exe = Join-Path $clean $exeName
        $emptyCwd = Join-Path $work "$mode-empty-cwd"
        New-Item -ItemType Directory -Force $emptyCwd | Out-Null

        $extract = Join-Path $work "$mode-extract"
        New-Item -ItemType Directory -Force $extract | Out-Null
        $envs = @{ DOTNET_BUNDLE_EXTRACT_BASE_DIR = $extract }

        $baseline = Invoke-App $exe $emptyCwd @() $envs
        Assert-Exit $baseline 0 "${mode}: no configuration file anywhere"
        $summary.Add((Assert-Framework $Framework ($baseline.Output -split "`n") $mode))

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

    # 6. TVF fonts with TSharpVision.Graphics alone.
    $fonts = Join-Path $work 'TvfConsumer'
    Copy-Item -Recurse (Join-Path $root 'tests/PackageConsumers/TvfConsumer') $fonts
    Get-ChildItem $fonts -Directory -Include bin, obj -Recurse | Remove-Item -Recurse -Force
    $publishDir = Join-Path $OutputDirectory 'publish-tvf-aot'
    $publishLog = Invoke-Logged 'publish-tvf-aot' (@('publish', (Join-Path $fonts 'TvfConsumer.csproj'), '-c', 'Release', '-o', $publishDir, '-p:PublishAot=true') + $common)
    if (-not (Select-String -Quiet -LiteralPath $publishLog -Pattern 'Generating native code')) { throw "TvfConsumer was not compiled to native code (log: $publishLog)." }
    $libraries = (Get-Content (Join-Path $fonts 'obj/project.assets.json') -Raw | ConvertFrom-Json).libraries
    if ($libraries."TSharpVision.Graphics/$version".sha512 -ne (Get-Sha512 (Join-Path $feed "TSharpVision.Graphics.$version.nupkg"))) { throw "TSharpVision.Graphics $version was not restored from $feed." }
    $restored = @($libraries.PSObject.Properties.Name | Sort-Object)
    $own = @($restored | Where-Object { $_ -match '^(TSharpVision|SDL3)' })
    if (($own -join ' ') -ne "TSharpVision.Graphics/$version TSharpVision/$version") { throw "TvfConsumer uses other packages: $($own -join ', ')." }
    $run = Invoke-App (Join-Path $publishDir (Get-ExecutableName 'TvfConsumer')) $fonts @()
    Assert-Exit $run 0 'TvfConsumer as Native AOT'
    if ($run.Output -notmatch 'dynamic code: False' -or $run.Output -notmatch 'tvf consumer: ok') { throw 'TvfConsumer did not run as expected.' }
    $summary.Add((Assert-Framework $Framework ($run.Output -split "`n") 'tvf aot'))
    $summary.Add("tvf aot: creates, saves, reads and changes a TVF font with $($own -join ' and ') only")
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
    Remove-Item Env:NUGET_PACKAGES -ErrorAction SilentlyContinue
}

$summary | Set-Content (Join-Path $OutputDirectory 'summary.txt')
$summary | ForEach-Object { Write-Host $_ }
Write-Host "Portable consumer smoke passed."
$global:LASTEXITCODE = 0
