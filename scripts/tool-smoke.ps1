<#
.SYNOPSIS
Installs the TSharpVision .NET tools (svhc, svrc, svres, svdlgdsn, svtd, svfd) from their .nupkg files into isolated locations
and runs the installed commands, the way a user does after `dotnet tool install`. Never pushes a package anywhere.

.DESCRIPTION
For every selected tool:
1. Takes TSharpVision.<Tool>.<Version>.nupkg from -PackageDirectory (CI and publication: the exact packages produced
   earlier, never repacked; SHA-256 is recorded and, with -PackageHashFile, checked against the producer's list),
   or packs the tool project into a local feed (developer use, when -PackageDirectory is omitted).
2. Checks the package itself: nuspec id/version/DotnetTool type, DotnetToolSettings.xml command and entry point,
   a framework-dependent payload under tools/<tfm>/any/, no apphost; no SDL or runtimes/ assets in the four text
   tools, SDL3 for every platform in the two designers with a window (svtd, svfd).
3. Installs with a nuget.config that clears every other source (so only the local feed can be used) and with an
   empty, per-tool NUGET_PACKAGES folder, three ways, each in its own folder:
   --tool-path, a local tool manifest (`dotnet <command>`), and `--global`, all under a private DOTNET_CLI_HOME: the
   SDK keeps there which package a local tool came from, so an earlier run of the same version cannot interfere.
   DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false keeps the SDK from adding that private home to the user's persistent PATH.
4. Proves provenance: the copy NuGet extracted into the empty cache and the copy kept in the tool store are the
   same bytes as the source package, and the cache holds that one package and nothing else (NuGet's own '.locks'
   directory aside; the rule is self-checked on fixture folders before any install).
5. Runs the installed commands outside the repository (only the installed commands, never project DLLs):
   svhc      --version, --help, invalid option; compiles AotDemo's help with --warn-as-error (FBH2 magic, symbol
             class with every .topic symbol, deterministic output); an unresolved cross-reference fails with no
             output left behind; a missing input fails.
   svrc      --version, --help, unknown command; compiles every committed framework translation (tsharpvision_en
             first) and compares each .tvr byte for byte with the committed one; compiles AotDemo's script; a
             broken script fails and writes nothing; a missing script fails.
   svres     --version, --help, unknown command; validate/list/show of the committed tsharpvision_en.tvr (one
             TStringResource 'sharpvision.intl', no errors), and of svrc's output when svrc is also selected;
             a file that is not a .tvr fails.
   svdlgdsn  every check of the former dialogdesigner-tool-smoke.ps1: payload (command, assembly, Console and
             Terminal drivers, svrc.dll, no apphost, no SDL, no runtimes/), --tool-path, local manifest and global
             installs, --version, --help, unknown option (exit 2), --check of the en/cs translations and AotDemo's
             script (lossless, compile, preview), byte-identical framework translations, broken and missing scripts.
   svtd,     without opening a window: --version, --help, unknown option (exit 2); the installed SDL3 libraries of
   svfd      this platform load. svfd also inspects and validates the sample font, reads an installed mapping
             profile, and exports the font as BDF and imports it again.
6. Checks that the user's persistent PATH (Windows user and machine environment; on Linux/macOS the shell profile
   files) and the process PATH are unchanged, and that the user's own ~/.dotnet/tools was not touched.

Every check prints "ok" or "FAIL" with the tool name; failing commands print their output, and every command's
output is kept under <OutputDirectory>/<command>/. The script exits non-zero if any check failed.

.PARAMETER Tool
svhc, svrc, svres, svdlgdsn, svtd, svfd or all (the default). Several may be given.

.PARAMETER Version
Package version. Defaults to the repository version (Directory.Build.props).

.PARAMETER PackageDirectory
A folder that already holds the packages (e.g. the CI pack job's artifact). When omitted, the tools are packed.

.PARAMETER PackageHashFile
Optional "<sha256>  <file name>" list written by the producer of -PackageDirectory; every selected package must be
listed with the same hash.

.PARAMETER OutputDirectory
Where the feed, tool folders and logs go. Defaults to artifacts/tool-smoke. Must be fresh or absent.

.PARAMETER InteractiveStartup
Windows desktop only: also starts `svdlgdsn <script>` in a new console and checks it is still running after 5 s.

.EXAMPLE
pwsh ./scripts/tool-smoke.ps1

.EXAMPLE
pwsh ./scripts/tool-smoke.ps1 -Tool svrc,svres -PackageDirectory artifacts/nuget -OutputDirectory artifacts/tool-smoke
#>
[CmdletBinding()]
param(
    [ValidateSet('all', 'svhc', 'svrc', 'svres', 'svdlgdsn', 'svtd', 'svfd')]
    [string[]] $Tool = @('all'),
    [string] $Version,
    [string] $PackageDirectory,
    [string] $PackageHashFile,
    [string] $OutputDirectory,
    [switch] $InteractiveStartup
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot

function Resolve-RepoPath([string] $Path) {
    if (-not [IO.Path]::IsPathRooted($Path)) { $Path = Join-Path $root $Path }
    [IO.Path]::GetFullPath($Path)
}

# The tools, in the order they run. Payload lists name files the installed tool folder must contain.
$desktopPayload = 'SDL3-CS.dll', 'TSharpVision.Drivers.SDL.dll', 'TSharpVision.Graphics.dll'
$catalog = [ordered]@{
    svhc     = [pscustomobject]@{ PackageId = 'TSharpVision.HelpCompiler'; Assembly = 'svhc'; Banner = 'TSharpVision HelpCompiler'
                                  Project = 'tools/TSharpVision.HelpCompiler/TSharpVision.HelpCompiler.csproj'; Extra = @() }
    svrc     = [pscustomobject]@{ PackageId = 'TSharpVision.ResourceCompiler'; Assembly = 'svrc'; Banner = 'TSharpVision ResourceCompiler'
                                  Project = 'tools/TSharpVision.ResourceCompiler/TSharpVision.ResourceCompiler.csproj'; Extra = @() }
    svres    = [pscustomobject]@{ PackageId = 'TSharpVision.ResourceTools'; Assembly = 'svres'; Banner = 'TSharpVision ResourceTools'
                                  Project = 'tools/TSharpVision.ResourceTools/TSharpVision.ResourceTools.csproj'; Extra = @() }
    svdlgdsn = [pscustomobject]@{ PackageId = 'TSharpVision.DialogDesigner'; Assembly = 'TSharpVision.DialogDesigner'; Banner = 'TSharpVision DialogDesigner'
                                  Project = 'tools/TSharpVision.DialogDesigner/TSharpVision.DialogDesigner.csproj'
                                  Extra = @('TSharpVision.Drivers.Console.dll', 'TSharpVision.Drivers.Terminal.dll', 'svrc.dll') }
    svtd     = [pscustomobject]@{ PackageId = 'TSharpVision.ThemeDesigner'; Assembly = 'svtd'; Banner = 'TSharpVision ThemeDesigner'
                                  Project = 'tools/TSharpVision.ThemeDesigner/TSharpVision.ThemeDesigner.csproj'
                                  Extra = $desktopPayload + @('svtd.cfg', 'Help/theme-designer.hlp') }
    svfd     = [pscustomobject]@{ PackageId = 'TSharpVision.FontDesigner'; Assembly = 'svfd'; Banner = 'TSharpVision FontDesigner'
                                  Project = 'tools/TSharpVision.FontDesigner/TSharpVision.FontDesigner.csproj'
                                  Extra = $desktopPayload + @('svfd.cfg', 'Help/font-designer.hlp', 'MappingProfiles/cp852.tvmap.json') }
}
$windowTools = 'svtd', 'svfd'
# A tool that is released has to be in this table, or nothing would run it.
. (Join-Path $PSScriptRoot 'verify-release-package.ps1')
$released = @($ReleasePackages.Keys | Where-Object { $ReleasePackages[$_] })
if (Compare-Object $released @($catalog.Values.PackageId)) { throw "The release has the tools '$($released -join ', ')'; this script covers '$($catalog.Values.PackageId -join ', ')'." }
$selected = if ($Tool -contains 'all') { @($catalog.Keys) } else { @($catalog.Keys | Where-Object { $_ -in $Tool }) }
if ($InteractiveStartup -and 'svdlgdsn' -notin $selected) { throw '-InteractiveStartup needs svdlgdsn.' }

if (-not $OutputDirectory) { $OutputDirectory = 'artifacts/tool-smoke' }
$OutputDirectory = Resolve-RepoPath $OutputDirectory
if ((Test-Path $OutputDirectory) -and @(Get-ChildItem $OutputDirectory -Force).Count) {
    throw "The output directory '$OutputDirectory' must be empty."
}
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
if ($PackageDirectory) { $PackageDirectory = Resolve-RepoPath $PackageDirectory }
if ($PackageHashFile) {
    if (-not $PackageDirectory) { throw '-PackageHashFile needs -PackageDirectory.' }
    $PackageHashFile = Resolve-RepoPath $PackageHashFile
}
if (-not $Version) {
    $props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
    $Version = [regex]::Match($props, '<Version\b[^>]*>\s*([^<\s]+)\s*</Version>').Groups[1].Value
    if (-not $Version) { throw 'No <Version> in Directory.Build.props.' }
}

Write-Host "TSharpVision tool smoke ${Version}: $($selected -join ', ')"
Write-Host "Packages: $(if ($PackageDirectory) { "taken from $PackageDirectory (not repacked)" } else { 'packed locally' })"
Write-Host "Output:   $OutputDirectory"

# -- Check bookkeeping ----------------------------------------------------------------------------------------------

$failures = [Collections.Generic.List[string]]::new()
$results = [ordered]@{}
foreach ($name in @($selected) + 'environment') { $results[$name] = [pscustomobject]@{ Passed = 0; Failed = 0 } }
$script:current = 'setup'

function Assert-True([bool] $Condition, [string] $Message, $Run = $null) {
    $tag = "[$script:current]"
    if ($Condition) {
        Write-Host "  ok    $tag $Message"
        if ($results.Contains($script:current)) { $results[$script:current].Passed++ }
        return
    }
    Write-Host "  FAIL  $tag $Message"
    if ($Run) {
        Write-Host "        command:   $($Run.Command)"
        Write-Host "        exit code: $($Run.ExitCode)"
        foreach ($stream in 'Out', 'Err') {
            $text = $Run.$stream.TrimEnd()
            if ($text) { ($text -split "`r?`n" | Select-Object -Last 25) | ForEach-Object { Write-Host "        $($stream.ToLowerInvariant())> $_" } }
        }
    }
    $failures.Add("$tag $Message")
    if ($results.Contains($script:current)) { $results[$script:current].Failed++ }
}

function Invoke-Dotnet([string] $Log, [string[]] $Arguments, [string] $WorkingDirectory) {
    Write-Host "  dotnet $($Arguments -join ' ')"
    Push-Location $WorkingDirectory
    try { & dotnet @Arguments *> $Log } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) {
        Get-Content $Log -Tail 40 | Write-Host
        throw "[$script:current] dotnet $($Arguments[0..1] -join ' ') failed with exit code $LASTEXITCODE (log: $Log)."
    }
}

# Runs a program, keeps its output in <log folder>/<n>-<label>.log and returns exit code, stdout and stderr.
$script:runNumber = 0
function Invoke-Tool([string] $FileName, [string[]] $Arguments, [string] $WorkingDirectory, [string] $LogDirectory, [string] $CliHome) {
    $info = [Diagnostics.ProcessStartInfo]::new($FileName)
    foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    $info.WorkingDirectory = $WorkingDirectory
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.UseShellExecute = $false
    if ($CliHome) {
        $info.Environment['DOTNET_CLI_HOME'] = $CliHome
        $info.Environment['DOTNET_ADD_GLOBAL_TOOLS_TO_PATH'] = 'false'
    }
    $commandText = "$([IO.Path]::GetFileName($FileName)) $($Arguments -join ' ')"
    $process = [Diagnostics.Process]::Start($info)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit(120000)) { $process.Kill($true); throw "[$script:current] $commandText timed out." }
    $run = [pscustomobject]@{ Command = $commandText; ExitCode = $process.ExitCode; Out = $stdout.Result; Err = $stderr.Result }
    $script:runNumber++
    $label = ($Arguments -join '_') -replace '[^A-Za-z0-9._-]', '_'
    if ($label.Length -gt 60) { $label = $label.Substring(0, 60) }
    "> $commandText`n(in $WorkingDirectory)`nexit code: $($run.ExitCode)`n--- stdout ---`n$($run.Out)`n--- stderr ---`n$($run.Err)" |
        Set-Content -LiteralPath (Join-Path $LogDirectory ('{0:d2}-{1}.log' -f $script:runNumber, $label)) -Encoding utf8
    $run
}

function Get-Sha256([string] $Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

# Package identities in an isolated NUGET_PACKAGES folder: every top-level directory, hidden ones included (-Force,
# so Windows, Linux and macOS see the same set), except NuGet's own lock directory '.locks' (exact, case-sensitive
# name), which NuGet creates for concurrency and is not a package. Returns $null when the cache holds exactly the
# expected package, otherwise a description of what it holds.
$nugetCacheInfrastructure = @('.locks')
function Get-CacheIdentityProblem([string] $Cache, [string] $PackageId) {
    $identities = @(Get-ChildItem -LiteralPath $Cache -Directory -Force |
        Where-Object { $_.Name -cnotin $nugetCacheInfrastructure } | ForEach-Object Name | Sort-Object)
    if ($identities.Count -eq 1 -and $identities[0] -ceq $PackageId.ToLowerInvariant()) { return $null }
    "got: $(if ($identities.Count) { $identities -join ', ' } else { 'nothing' })"
}

function Read-ZipText([IO.Compression.ZipArchive] $Archive, [string] $EntryName) {
    $entry = $Archive.GetEntry($EntryName)
    if (-not $entry) { return $null }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { $reader.ReadToEnd() } finally { $reader.Dispose() }
}

# -- Persistent environment snapshot (the smoke must leave it unchanged) --------------------------------------------

$userHome = [Environment]::GetFolderPath('UserProfile')
$userToolsDirectory = Join-Path $userHome '.dotnet/tools'
function Get-EnvironmentSnapshot {
    $snapshot = [ordered]@{ ProcessPath = $env:PATH }
    if ($IsWindows) {
        $snapshot.UserPath = [Environment]::GetEnvironmentVariable('Path', 'User')
        $snapshot.MachinePath = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    }
    else {
        foreach ($profile in '.profile', '.bash_profile', '.bash_login', '.bashrc', '.zshrc', '.zprofile', '.zshenv') {
            $path = Join-Path $userHome $profile
            $snapshot["profile:$profile"] = if (Test-Path -LiteralPath $path) { Get-Sha256 $path } else { '<absent>' }
        }
    }
    $snapshot.UserTools = if (Test-Path $userToolsDirectory) {
        (@(Get-ChildItem $userToolsDirectory -Force | ForEach-Object { "$($_.Name)|$($_.LastWriteTimeUtc.Ticks)" }) -join ';')
    } else { '<absent>' }
    [pscustomobject]$snapshot
}
$environmentBefore = Get-EnvironmentSnapshot

# -- Self-check of the cache identity rule on fixed fixture folders (deterministic, no dotnet involved) ------------

$script:current = 'environment'
$cacheFixtures = Join-Path $OutputDirectory 'cache-check-fixtures'
$fixtureId = 'TSharpVision.HelpCompiler'
foreach ($case in @(
        [pscustomobject]@{ Name = 'expected-plus-locks';      Dirs = @('tsharpvision.helpcompiler', '.locks');                       Pass = $true }
        [pscustomobject]@{ Name = 'expected-alone';           Dirs = @('tsharpvision.helpcompiler');                                 Pass = $true }
        [pscustomobject]@{ Name = 'unexpected-dependency';    Dirs = @('tsharpvision.helpcompiler', 'system.commandline');           Pass = $false }
        [pscustomobject]@{ Name = 'different-tool-package';   Dirs = @('tsharpvision.helpcompiler', 'tsharpvision.resourcecompiler'); Pass = $false }
        [pscustomobject]@{ Name = 'other-hidden-directory';   Dirs = @('tsharpvision.helpcompiler', '.extra');                       Pass = $false })) {
    $fixture = Join-Path $cacheFixtures $case.Name
    foreach ($dir in $case.Dirs) { New-Item -ItemType Directory -Force -Path (Join-Path $fixture $dir) | Out-Null }
    $problem = Get-CacheIdentityProblem $fixture $fixtureId
    Assert-True ((-not $problem) -eq $case.Pass) `
        "cache identity check $(if ($case.Pass) { 'accepts' } else { 'rejects' }) $($case.Name) ($($case.Dirs -join ', '))"
}
Remove-Item -LiteralPath $cacheFixtures -Recurse -Force
$script:current = 'setup'

# -- Shared inputs (copied outside the repository before use) -------------------------------------------------------

$localization = Join-Path $root 'resources/localization'
$translations = @(Get-ChildItem $localization -Filter 'tsharpvision_*.trc' | Sort-Object { $_.BaseName -ne 'tsharpvision_en' }, Name)
$aotDemoAssets = Join-Path $root 'samples/TSharpVision.Samples.AotDemo/Assets'
foreach ($required in (Join-Path $localization 'tsharpvision_en.trc'), (Join-Path $localization 'tsharpvision_en.tvr'),
                      (Join-Path $aotDemoAssets 'aotdemo.trc'), (Join-Path $aotDemoAssets 'aotdemo-help.txt')) {
    if (-not (Test-Path $required)) { throw "Missing test input $required." }
}
$brokenTrc = 'resource dialog "broken" { bounds = (0, 0, 10, 5) ; control button "x" bounds = }'

# -- 1. Packages ----------------------------------------------------------------------------------------------------

$feed = Join-Path $OutputDirectory 'feed'
New-Item -ItemType Directory -Force -Path $feed | Out-Null
$expectedHashes = @{}
if ($PackageHashFile) {
    foreach ($line in Get-Content -LiteralPath $PackageHashFile) {
        if ($line -match '^\s*([0-9A-Fa-f]{64})\s+\*?(.+?)\s*$') { $expectedHashes[$Matches[2]] = $Matches[1].ToLowerInvariant() }
    }
    if (-not $expectedHashes.Count) { throw "No hashes in $PackageHashFile." }
}

$provenance = [Collections.Generic.List[object]]::new()
$sourceHashes = @{}
foreach ($name in $selected) {
    $script:current = $name
    $info = $catalog[$name]
    $fileName = "$($info.PackageId).$Version.nupkg"
    Write-Host ''
    Write-Host "Package [$name]:"
    if ($PackageDirectory) {
        $source = Join-Path $PackageDirectory $fileName
        if (-not (Test-Path -LiteralPath $source)) { throw "[$name] Missing $source." }
        $sourceHash = Get-Sha256 $source
        Copy-Item -LiteralPath $source $feed
        Assert-True ((Get-Sha256 (Join-Path $feed $fileName)) -eq $sourceHash) "the feed copy of $fileName is byte-identical to $source"
        if ($PackageHashFile) {
            Assert-True ($expectedHashes[$fileName] -eq $sourceHash) "$fileName matches the producer's SHA-256 ($($expectedHashes[$fileName]))"
        }
    }
    else {
        $packLog = Join-Path $OutputDirectory "pack-$name.log"
        Invoke-Dotnet $packLog @('pack', (Join-Path $root $info.Project), '-c', 'Release', '-v', 'minimal',
            "-p:Version=$Version", "-p:PackageVersion=$Version", '-o', $feed) $root
        $source = Join-Path $feed $fileName
        if (-not (Test-Path -LiteralPath $source)) { throw "[$name] Packing produced no $fileName." }
        $sourceHash = Get-Sha256 $source
    }
    $sourceHashes[$name] = [pscustomobject]@{ Path = $source; Hash = $sourceHash }
    $nupkg = Join-Path $feed $fileName
    Write-Host "  $fileName  $([math]::Round((Get-Item $nupkg).Length / 1KB)) KB  sha256 $sourceHash"

    # The package as published: identity, tool type, command, entry point, portable payload.
    $archive = [IO.Compression.ZipFile]::OpenRead($nupkg)
    try {
        $entries = @($archive.Entries | ForEach-Object FullName)
        $nuspecText = Read-ZipText $archive "$($info.PackageId).nuspec"
        Assert-True ($null -ne $nuspecText) "package has $($info.PackageId).nuspec"
        if ($nuspecText) {
            [xml] $nuspec = $nuspecText
            $metadata = $nuspec.SelectSingleNode("/*[local-name()='package']/*[local-name()='metadata']")
            $id = $metadata.SelectSingleNode("*[local-name()='id']").InnerText
            $packageVersion = $metadata.SelectSingleNode("*[local-name()='version']").InnerText
            $packageTypes = @($metadata.SelectNodes(".//*[local-name()='packageType']") | ForEach-Object { $_.GetAttribute('name') })
            Assert-True ($id -eq $info.PackageId -and $packageVersion -eq $Version) "nuspec identity is $($info.PackageId) $Version (got $id $packageVersion)"
            Assert-True ($packageTypes -contains 'DotnetTool') 'nuspec package type is DotnetTool'
            Assert-True (@($metadata.SelectNodes(".//*[local-name()='dependency']")).Count -eq 0) 'nuspec declares no dependencies (libraries are bundled)'
        }
        $settingsEntry = @($entries | Where-Object { $_ -like 'tools/*/any/DotnetToolSettings.xml' })
        Assert-True ($settingsEntry.Count -eq 1) 'package has one tools/<tfm>/any/DotnetToolSettings.xml'
        if ($settingsEntry.Count -eq 1) {
            $payloadRoot = $settingsEntry[0].Substring(0, $settingsEntry[0].LastIndexOf('/') + 1)
            [xml] $settings = Read-ZipText $archive $settingsEntry[0]
            $commandNode = $settings.SelectSingleNode('//Command')
            Assert-True ($null -ne $commandNode -and $commandNode.GetAttribute('Name') -eq $name -and
                         $commandNode.GetAttribute('EntryPoint') -eq "$($info.Assembly).dll" -and $commandNode.GetAttribute('Runner') -eq 'dotnet') `
                "DotnetToolSettings.xml declares command '$name' -> $($info.Assembly).dll (runner dotnet)"
            foreach ($file in @("$($info.Assembly).dll", "$($info.Assembly).runtimeconfig.json", "$($info.Assembly).deps.json", 'TSharpVision.dll') + $info.Extra) {
                Assert-True ($entries -contains "$payloadRoot$file") "package has $payloadRoot$file"
            }
        }
        Assert-True (@($entries | Where-Object { $_ -like 'tools/*' -and ($_ -match '\.exe$' -or [IO.Path]::GetExtension($_) -eq '') -and -not $_.EndsWith('/') }).Count -eq 0) 'package has no apphost'
        if ($name -in $windowTools) {
            foreach ($rid in 'win-x64', 'win-x86', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64') {
                $natives = @($entries | Where-Object { $_ -match "/runtimes/$rid/native/(lib)?SDL3(_ttf|_shadercross)?\.(dll|so|dylib)$" })
                Assert-True ($natives.Count -eq 3) "package has SDL3, SDL3_ttf and SDL3_shadercross for $rid"
            }
        }
        else {
            Assert-True (@($entries | Where-Object { $_ -match 'SDL' }).Count -eq 0) 'package has no SDL assets'
            Assert-True (@($entries | Where-Object { $_ -match '(^|/)runtimes/' }).Count -eq 0) 'package has no runtimes/ assets (portable)'
        }
    }
    finally { $archive.Dispose() }
    $provenance.Add([pscustomobject]@{ Tool = $name; Package = $fileName; Source = $source; Sha256 = $sourceHash
                                       Size = (Get-Item $nupkg).Length; Repacked = -not [bool]$PackageDirectory })
}

$config = Join-Path $OutputDirectory 'nuget.config'
@"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$feed" />
  </packageSources>
</configuration>
"@ | Set-Content -LiteralPath $config -Encoding utf8

# -- 2. Install each tool three ways, each in its own folders ------------------------------------------------------

$installs = @{}
$savedPackages = $env:NUGET_PACKAGES
$savedHome = $env:DOTNET_CLI_HOME
$savedAddToPath = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
$savedNoLogo = $env:DOTNET_NOLOGO
# The SDK's first run under a new DOTNET_CLI_HOME would otherwise append <home>/.dotnet/tools to the user's
# persistent PATH (on Windows, HKCU\Environment): the smoke must leave the user's environment untouched.
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:DOTNET_NOLOGO = 'true'
try {
    foreach ($name in $selected) {
        $script:current = $name
        $info = $catalog[$name]
        $base = Join-Path $OutputDirectory $name
        $paths = [pscustomobject]@{
            Base = $base; Logs = (Join-Path $base 'logs'); Cache = (Join-Path $base 'nuget-packages')
            ToolPath = (Join-Path $base 'tool'); Manifest = (Join-Path $base 'manifest'); Home = (Join-Path $base 'home')
            Work = (Join-Path $base 'work')
        }
        New-Item -ItemType Directory -Force -Path $paths.Logs, $paths.Manifest, $paths.Work | Out-Null
        Copy-Item $config $paths.Manifest
        $installs[$name] = $paths
        Write-Host ''
        Write-Host "Install [$name]:"
        # An empty package cache per tool: nothing can come from an earlier install.
        $env:NUGET_PACKAGES = $paths.Cache
        # A private home for every install: the user's own global tools and the SDK's cache of local tools are not touched.
        $env:DOTNET_CLI_HOME = $paths.Home
        Invoke-Dotnet (Join-Path $paths.Logs 'install-tool-path.log') @('tool', 'install', $info.PackageId, '--version', $Version,
            '--tool-path', $paths.ToolPath, '--configfile', $config) $base
        Invoke-Dotnet (Join-Path $paths.Logs 'new-manifest.log') @('new', 'tool-manifest') $paths.Manifest
        Invoke-Dotnet (Join-Path $paths.Logs 'install-local.log') @('tool', 'install', $info.PackageId, '--version', $Version,
            '--configfile', $config) $paths.Manifest
        Invoke-Dotnet (Join-Path $paths.Logs 'install-global.log') @('tool', 'install', '--global', $info.PackageId,
            '--version', $Version, '--configfile', $config) $base

        # Provenance: what NuGet extracted is the source package, byte for byte.
        $source = $sourceHashes[$name]
        # NuGet keeps the package as <id>.<version>.nupkg (and the .NET 10 SDK also as <Id>.nupkg): every copy counts.
        $cached = @(Get-ChildItem $paths.Cache -Recurse -File -Filter '*.nupkg' | Where-Object Extension -eq '.nupkg')
        Assert-True ($cached.Count -ge 1 -and @($cached | Where-Object { (Get-Sha256 $_.FullName) -ne $source.Hash }).Count -eq 0) `
            "every package copy NuGet extracted into the empty cache ($($cached.Count)) has the source SHA-256"
        $stored = @(Get-ChildItem (Join-Path $paths.ToolPath '.store') -Recurse -File -Filter '*.nupkg' -ErrorAction SilentlyContinue |
            Where-Object Extension -eq '.nupkg')
        Assert-True ($stored.Count -ge 1 -and @($stored | Where-Object { (Get-Sha256 $_.FullName) -ne $source.Hash }).Count -eq 0) `
            "every package copy kept in the tool store ($($stored.Count)) has the source SHA-256"
        $cacheProblem = Get-CacheIdentityProblem $paths.Cache $info.PackageId
        $cacheContents = @(Get-ChildItem -LiteralPath $paths.Cache -Directory -Force | ForEach-Object Name | Sort-Object) -join ', '
        Assert-True (-not $cacheProblem) `
            "the install restored only $($info.PackageId) into the cache ($(if ($cacheProblem) { $cacheProblem } else { "cache: $cacheContents" }))"
    }
}
finally {
    $env:NUGET_PACKAGES = $savedPackages
    $env:DOTNET_CLI_HOME = $savedHome
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $savedAddToPath
    $env:DOTNET_NOLOGO = $savedNoLogo
}

# -- 3. Common checks: payload, three installs, --version, --help --------------------------------------------------

function Get-CommandPath([string] $Directory, [string] $Command) { Join-Path $Directory ($IsWindows ? "$Command.exe" : $Command) }

$helpMarker = @{ svhc = 'Syntax  svhc'; svrc = 'compile <input.trc> <output.tvr>'; svres = 'svres validate <file.tvr>'; svdlgdsn = 'svdlgdsn --check'; svtd = 'Usage: svtd '; svfd = 'Usage: svfd ' }
$commands = @{}
foreach ($name in $selected) {
    $script:current = $name
    $info = $catalog[$name]
    $paths = $installs[$name]
    $logs = $paths.Logs
    Write-Host ''
    Write-Host "Installed payload [$name]:"
    $exe = Get-CommandPath $paths.ToolPath $name
    $commands[$name] = $exe
    Assert-True (Test-Path $exe) "the '$name' command exists in the tool path"
    $store = Get-ChildItem (Join-Path $paths.ToolPath '.store') -Recurse -Filter "$($info.Assembly).dll" | Select-Object -First 1
    Assert-True ($null -ne $store) 'the tool assembly is in the tool store'
    if ($store) {
        $payload = $store.Directory.FullName
        foreach ($file in @("$($info.Assembly).dll", "$($info.Assembly).runtimeconfig.json", "$($info.Assembly).deps.json", 'TSharpVision.dll') + $info.Extra) {
            Assert-True (Test-Path (Join-Path $payload $file)) "payload has $file"
        }
        $apphosts = @(Get-ChildItem $payload -Recurse -File | Where-Object { $_.Extension -in '.exe', '' })
        Assert-True ($apphosts.Count -eq 0) 'payload has no apphost (.exe or extensionless executable)'
        if ($name -in $windowTools) {
            # The libraries that the installed tool would load here, in the order in which they need each other.
            $system = $IsWindows ? 'win' : ($IsMacOS ? 'osx' : 'linux')
            $native = Join-Path $payload "runtimes/$system-$([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant())/native"
            foreach ($library in 'SDL3', 'SDL3_ttf', 'SDL3_shadercross') {
                $file = Join-Path $native ($IsWindows ? "$library.dll" : ($IsMacOS ? "lib$library.dylib" : "lib$library.so"))
                $problem = try { [void] [Runtime.InteropServices.NativeLibrary]::Load($file) } catch { $_.Exception.InnerException.Message }
                Assert-True (-not $problem) "the installed $([IO.Path]::GetFileName($file)) loads on this platform $problem"
            }
        }
        else {
            Assert-True (@(Get-ChildItem $payload -Recurse -Filter '*SDL*').Count -eq 0) 'payload has no SDL assets'
            Assert-True (-not (Test-Path (Join-Path $payload 'runtimes'))) 'payload has no runtimes/ folder (portable)'
        }
    }

    Write-Host "Command line [$name]:"
    $expectedVersion = "$($info.Banner) $Version"
    $r = Invoke-Tool $exe @('--version') $paths.Work $logs
    Assert-True ($r.ExitCode -eq 0 -and $r.Out.Trim() -eq $expectedVersion) "tool path: '$name --version' prints '$expectedVersion' (got '$($r.Out.Trim())')" $r
    $r = Invoke-Tool 'dotnet' @($name, '--version') $paths.Manifest $logs $paths.Home
    Assert-True ($r.ExitCode -eq 0 -and $r.Out.Trim() -eq $expectedVersion) "local manifest: 'dotnet $name --version'" $r
    $globalExe = Get-CommandPath (Join-Path $paths.Home '.dotnet/tools') $name
    Assert-True (Test-Path $globalExe) "--global install put '$name' in <home>/.dotnet/tools"
    if (Test-Path $globalExe) {
        $r = Invoke-Tool $globalExe @('--version') $paths.Work $logs
        Assert-True ($r.ExitCode -eq 0 -and $r.Out.Trim() -eq $expectedVersion) "global install: '$name --version'" $r
    }
    $r = Invoke-Tool $exe @('--help') $paths.Work $logs
    Assert-True ($r.ExitCode -eq 0 -and $r.Out.Contains($helpMarker[$name])) "'$name --help' prints the usage and exits with 0" $r
}

# -- 4. Functional checks ------------------------------------------------------------------------------------------

$svrcOutputs = @()

if ('svhc' -in $selected) {
    $script:current = 'svhc'
    $paths = $installs.svhc; $exe = $commands.svhc; $work = $paths.Work; $logs = $paths.Logs
    Write-Host ''
    Write-Host 'Help compilation [svhc]:'
    Copy-Item (Join-Path $aotDemoAssets 'aotdemo-help.txt') $work
    $r = Invoke-Tool $exe @('--format', 'v9', 'aotdemo-help.txt') $work $logs
    Assert-True ($r.ExitCode -eq 1 -and $r.Err.Contains('--format requires v1 or v2')) 'an invalid --format value exits with 1 and says why' $r
    $r = Invoke-Tool $exe @('--format', 'v2', '--warn-as-error', 'aotdemo-help.txt', 'aotdemo.hlp', 'aotdemo-help.cs') $work $logs
    $topics = @(Select-String -LiteralPath (Join-Path $work 'aotdemo-help.txt') -Pattern '^\.topic\s+(.+)$' |
        ForEach-Object { $_.Matches[0].Groups[1].Value -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    Assert-True ($r.ExitCode -eq 0 -and $r.Out.Contains("Compiled $($topics.Count) topic definition(s)")) "--warn-as-error compile of aotdemo-help.txt ($($topics.Count) topics) succeeds" $r
    $hlp = Join-Path $work 'aotdemo.hlp'
    $symbols = Join-Path $work 'aotdemo-help.cs'
    Assert-True ((Test-Path $hlp) -and (Get-Item $hlp).Length -gt 64) 'aotdemo.hlp was written'
    if (Test-Path $hlp) {
        $magic = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($hlp), 0, 4)
        Assert-True ($magic -eq 'FBH2') "aotdemo.hlp has the v2 help magic 'FBH2' (got '$magic')"
    }
    Assert-True (Test-Path $symbols) 'aotdemo-help.cs was written'
    if (Test-Path $symbols) {
        $text = Get-Content -LiteralPath $symbols -Raw
        Assert-True ($text.Contains('public static class HelpCtx')) 'the symbol file declares HelpCtx'
        foreach ($topic in $topics) {
            $parts = $topic -split '='
            $pattern = if ($parts.Count -eq 2) { "public const ushort hc$($parts[0].Trim()) = $($parts[1].Trim());" } else { "public const ushort hc$($parts[0].Trim()) =" }
            Assert-True ($text.Contains($pattern)) "the symbol file has '$pattern'"
        }
    }
    $r = Invoke-Tool $exe @('--quiet', '--warn-as-error', 'aotdemo-help.txt', 'again.hlp', 'again.cs') $work $logs
    Assert-True ($r.ExitCode -eq 0 -and (Test-Path (Join-Path $work 'again.hlp')) -and
        (Get-Sha256 (Join-Path $work 'again.hlp')) -eq (Get-Sha256 $hlp)) 'a second compilation writes the same .hlp bytes (deterministic)' $r
    ".topic Start=1`nSee {the missing topic:Nowhere}." | Set-Content -LiteralPath (Join-Path $work 'broken-help.txt') -Encoding utf8
    $r = Invoke-Tool $exe @('--warn-as-error', 'broken-help.txt', 'broken-help.hlp', 'broken-help.cs') $work $logs
    Assert-True ($r.ExitCode -eq 1 -and ($r.Out + $r.Err).Contains('SVHC0004')) 'an unresolved cross-reference exits with 1 (SVHC0004)' $r
    Assert-True (-not (Test-Path (Join-Path $work 'broken-help.hlp')) -and -not (Test-Path (Join-Path $work 'broken-help.cs')) -and
        @(Get-ChildItem $work -Force -Filter '*.tmp').Count -eq 0) 'a failed compilation leaves no output or temporary file'
    $r = Invoke-Tool $exe @('missing-help.txt') $work $logs
    Assert-True ($r.ExitCode -eq 1 -and $r.Err.Contains('not found')) 'a missing input exits with 1' $r
}

if ('svrc' -in $selected) {
    $script:current = 'svrc'
    $paths = $installs.svrc; $exe = $commands.svrc; $work = $paths.Work; $logs = $paths.Logs
    Write-Host ''
    Write-Host 'Resource compilation [svrc]:'
    $r = Invoke-Tool $exe @('bogus-command') $work $logs
    Assert-True ($r.ExitCode -eq 1) 'an unknown command exits with 1' $r
    foreach ($translation in $translations) {
        Copy-Item $translation.FullName $work
        $output = "$($translation.BaseName).tvr"
        $r = Invoke-Tool $exe @('compile', $translation.Name, $output) $work $logs
        Assert-True ($r.ExitCode -eq 0 -and $r.Out.Contains('OK -')) "compile $($translation.Name)" $r
        $committed = [IO.Path]::ChangeExtension($translation.FullName, '.tvr')
        $produced = Join-Path $work $output
        if ((Test-Path $committed) -and (Test-Path $produced)) {
            $same = [Linq.Enumerable]::SequenceEqual([IO.File]::ReadAllBytes($committed), [IO.File]::ReadAllBytes($produced))
            Assert-True $same "$output equals the committed resources/localization/$output byte for byte"
            if ($same -and $translation.BaseName -eq 'tsharpvision_en') { $svrcOutputs += $produced }
        }
        else { Assert-True $false "$output was produced and the committed $output exists" }
    }
    Copy-Item (Join-Path $aotDemoAssets 'aotdemo.trc') $work
    $r = Invoke-Tool $exe @('compile', 'aotdemo.trc', 'aotdemo.tvr') $work $logs
    Assert-True ($r.ExitCode -eq 0 -and $r.Out.Contains('OK -') -and (Test-Path (Join-Path $work 'aotdemo.tvr'))) "compile AotDemo's aotdemo.trc" $r
    if (Test-Path (Join-Path $work 'aotdemo.tvr')) { $svrcOutputs += (Join-Path $work 'aotdemo.tvr') }
    $brokenTrc | Set-Content -LiteralPath (Join-Path $work 'broken.trc') -Encoding utf8
    $r = Invoke-Tool $exe @('compile', 'broken.trc', 'broken.tvr') $work $logs
    Assert-True ($r.ExitCode -eq 1 -and $r.Err.Contains('Compilation failed')) 'a broken script exits with 1' $r
    Assert-True (-not (Test-Path (Join-Path $work 'broken.tvr'))) 'a broken script writes no .tvr'
    $r = Invoke-Tool $exe @('compile', 'missing.trc', 'missing.tvr') $work $logs
    Assert-True ($r.ExitCode -eq 1 -and $r.Err.Contains('not found')) 'a missing script exits with 1' $r
}

if ('svres' -in $selected) {
    $script:current = 'svres'
    $paths = $installs.svres; $exe = $commands.svres; $work = $paths.Work; $logs = $paths.Logs
    Write-Host ''
    Write-Host 'Resource inspection [svres]:'
    $r = Invoke-Tool $exe @('bogus-command') $work $logs
    Assert-True ($r.ExitCode -eq 1 -and $r.Err.Contains('unknown command')) 'an unknown command exits with 1' $r
    Copy-Item (Join-Path $localization 'tsharpvision_en.tvr') $work
    $r = Invoke-Tool $exe @('validate', 'tsharpvision_en.tvr') $work $logs
    Assert-True ($r.ExitCode -eq 0 -and $r.Out -match 'Resources:\s+1\b' -and $r.Out -match 'Errors:\s+0\b') 'validate tsharpvision_en.tvr: 1 resource, 0 errors' $r
    $r = Invoke-Tool $exe @('list', 'tsharpvision_en.tvr') $work $logs
    Assert-True ($r.ExitCode -eq 0 -and $r.Out -match '(?m)^sharpvision\.intl\s+\d+\s+\d+\s+TStringResource\s*$') "list tsharpvision_en.tvr: 'sharpvision.intl' is a TStringResource" $r
    $r = Invoke-Tool $exe @('show', 'tsharpvision_en.tvr', 'sharpvision.intl') $work $logs
    Assert-True ($r.ExitCode -eq 0 -and $r.Out -match '(?m)^Type:\s+TStringResource\s*$') "show sharpvision.intl reports Type: TStringResource" $r
    $r = Invoke-Tool $exe @('show', 'tsharpvision_en.tvr', 'no.such.key') $work $logs
    Assert-True ($r.ExitCode -ne 0) 'show of an unknown key fails' $r
    [IO.File]::WriteAllBytes((Join-Path $work 'not-a-resource.tvr'), [Text.Encoding]::ASCII.GetBytes('FBH2 this is not a resource file'))
    $r = Invoke-Tool $exe @('validate', 'not-a-resource.tvr') $work $logs
    Assert-True ($r.ExitCode -eq 1 -and $r.Err.Contains('TRV0001')) 'validate of a file that is not a .tvr exits with 1 (TRV0001)' $r
    # svrc's own output, when svrc ran in this smoke: the installed tools work together.
    foreach ($tvr in $svrcOutputs) {
        $leaf = 'svrc-' + [IO.Path]::GetFileName($tvr)
        Copy-Item $tvr (Join-Path $work $leaf)
        $r = Invoke-Tool $exe @('validate', $leaf) $work $logs
        Assert-True ($r.ExitCode -eq 0 -and $r.Out -match 'Errors:\s+0\b') "validate svrc's $([IO.Path]::GetFileName($tvr))" $r
        $r = Invoke-Tool $exe @('list', $leaf) $work $logs
        Assert-True ($r.ExitCode -eq 0 -and $r.Out -match 'T\w+Resource|TDialog|TMenu|TStatus') "list svrc's $([IO.Path]::GetFileName($tvr))" $r
    }
}

if ('svdlgdsn' -in $selected) {
    $script:current = 'svdlgdsn'
    $paths = $installs.svdlgdsn; $exe = $commands.svdlgdsn; $work = $paths.Work; $logs = $paths.Logs
    Write-Host ''
    Write-Host 'Open, save, compile and preview [svdlgdsn]:'
    $r = Invoke-Tool $exe @('--bogus') $work $logs
    Assert-True ($r.ExitCode -eq 2) 'an unknown option exits with 2' $r
    $scripts = @(
        (Join-Path $localization 'tsharpvision_en.trc'),
        (Join-Path $localization 'tsharpvision_cs.trc'),
        (Join-Path $aotDemoAssets 'aotdemo.trc')
    ) | Where-Object { Test-Path $_ }
    foreach ($script in $scripts) { Copy-Item $script $work }
    $brokenTrc | Set-Content -LiteralPath (Join-Path $work 'broken.trc') -Encoding utf8
    foreach ($script in $scripts) {
        $name = [IO.Path]::GetFileNameWithoutExtension($script)
        $r = Invoke-Tool $exe @('--check', "$name.trc", "$name.tvr") $work $logs
        Assert-True ($r.ExitCode -eq 0 -and $r.Out.Contains('unchanged text (lossless)') -and $r.Out.Contains('preview:')) "--check $name.trc" $r
        $committed = [IO.Path]::ChangeExtension($script, '.tvr')
        if ((Test-Path $committed) -and $script -like '*localization*') {
            $same = (Get-Sha256 $committed) -eq (Get-Sha256 (Join-Path $work "$name.tvr"))
            Assert-True $same "$name.tvr equals the committed framework translation byte for byte"
        }
    }
    $r = Invoke-Tool $exe @('--check', 'broken.trc') $work $logs
    Assert-True ($r.ExitCode -eq 1) 'a broken script exits with 1' $r
    $r = Invoke-Tool $exe @('--check', 'missing.trc') $work $logs
    Assert-True ($r.ExitCode -eq 1) 'a missing script exits with 1' $r

    # Optional interactive startup (Windows desktop): the TUI starts with a script and keeps running.
    if ($InteractiveStartup) {
        if (-not $IsWindows) { throw '-InteractiveStartup is supported on Windows only.' }
        Write-Host 'Interactive startup [svdlgdsn]:'
        $process = Start-Process -FilePath $exe -ArgumentList @("$([IO.Path]::GetFileNameWithoutExtension($scripts[-1])).trc") `
            -WorkingDirectory $work -PassThru -WindowStyle Normal
        Start-Sleep -Seconds 5
        $running = -not $process.HasExited
        Assert-True $running "svdlgdsn started in a new console and was still running after 5 s (exit code: $(if ($running) { 'n/a' } else { $process.ExitCode }))"
        if ($running) { Stop-Process -Id $process.Id -Force }
    }
}

foreach ($name in $windowTools | Where-Object { $_ -in $selected }) {
    $script:current = $name
    $r = Invoke-Tool $commands[$name] @('--bogus') $installs[$name].Work $installs[$name].Logs
    Assert-True ($r.ExitCode -eq 2 -and $r.Err.Contains("Usage: $name")) 'an unknown option exits with 2 and prints the usage' $r
}

if ('svfd' -in $selected) {
    $script:current = 'svfd'
    $paths = $installs.svfd; $exe = $commands.svfd; $work = $paths.Work; $logs = $paths.Logs
    Write-Host ''
    Write-Host 'Fonts without a window [svfd]:'
    Copy-Item (Join-Path $root 'tools/TSharpVision.FontDesigner/Samples/tsharpvision-sample.tvf') (Join-Path $work 'sample.tvf')
    $summary = '8x12, baseline 10, 125 glyphs, 125 Unicode mappings'
    $r = Invoke-Tool $exe @('--inspect', 'sample.tvf') $work $logs
    Assert-True ($r.ExitCode -eq 0 -and $r.Out.Contains($summary)) 'inspect the sample font' $r
    $r = Invoke-Tool $exe @('--validate', 'sample.tvf') $work $logs
    Assert-True ($r.ExitCode -eq 0) 'validate the sample font' $r
    $r = Invoke-Tool $exe @('--profile', 'cp852') $work $logs
    Assert-True ($r.ExitCode -eq 0) 'read the installed mapping profile cp852' $r
    $r = Invoke-Tool $exe @('--export', 'sample.tvf', 'bdf', 'sample.bdf') $work $logs
    Assert-True ($r.ExitCode -eq 0 -and (Test-Path (Join-Path $work 'sample.bdf'))) 'export the font as BDF' $r
    $r = Invoke-Tool $exe @('--import', 'bdf', 'sample.bdf', 'again.tvf') $work $logs
    Assert-True ($r.ExitCode -eq 0) 'import the BDF file' $r
    $r = Invoke-Tool $exe @('--inspect', 'again.tvf') $work $logs
    Assert-True ($r.ExitCode -eq 0 -and $r.Out.Contains($summary)) 'the imported font has the same cell, glyphs and mappings' $r
    [IO.File]::WriteAllBytes((Join-Path $work 'broken.tvf'), [Text.Encoding]::ASCII.GetBytes('this is not a font'))
    $r = Invoke-Tool $exe @('--validate', 'broken.tvf') $work $logs
    Assert-True ($r.ExitCode -eq 1) 'a file that is not a TVF font exits with 1' $r
}

# -- 5. Nothing outside the output folder changed ------------------------------------------------------------------

$script:current = 'environment'
Write-Host ''
Write-Host 'Environment:'
$environmentAfter = Get-EnvironmentSnapshot
foreach ($property in $environmentBefore.PSObject.Properties) {
    $after = $environmentAfter.($property.Name)
    Assert-True ($after -ceq $property.Value) "$($property.Name) is unchanged"
}
foreach ($name in $selected) {
    $source = $sourceHashes[$name]
    Assert-True ((Get-Sha256 $source.Path) -eq $source.Hash) "the source package $([IO.Path]::GetFileName($source.Path)) is unchanged after the smoke"
}

$provenance | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'provenance.json') -Encoding utf8

Write-Host ''
Write-Host 'Summary:'
foreach ($name in $results.Keys) {
    $result = $results[$name]
    Write-Host ('  {0,-11} {1,3} passed  {2,3} failed  {3}' -f $name, $result.Passed, $result.Failed, $(if ($result.Failed) { 'FAIL' } else { 'ok' }))
}
if ($failures.Count) {
    Write-Host ''
    Write-Host 'Failed checks:'
    $failures | ForEach-Object { Write-Host "  $_" }
    throw "$($failures.Count) tool smoke check(s) failed."
}
Write-Host ''
Write-Host "TSharpVision tools $Version ($($selected -join ', ')) installed from the local feed and passed all checks."
