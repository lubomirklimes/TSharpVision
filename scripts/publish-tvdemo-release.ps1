[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Version,
    [Parameter(Mandatory)][ValidateSet('win-x64', 'linux-x64', 'osx-x64', 'osx-arm64')]
    [string] $RuntimeIdentifier,
    [string] $OutputDirectory = 'artifacts/tvdemo-release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. (Join-Path $PSScriptRoot 'distribution-guard.ps1')
Assert-PublishableVersion -Version $Version
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Push-Location $root
try {
    $publishDirectory = [IO.Path]::GetFullPath((Join-Path $OutputDirectory $RuntimeIdentifier))
    $archiveDirectory = [IO.Path]::GetFullPath((Join-Path $OutputDirectory 'archives'))
    if (Test-Path $publishDirectory) { throw "Publish directory must be fresh: $publishDirectory" }
    New-Item -ItemType Directory -Path $archiveDirectory -Force | Out-Null
    $extension = if ($RuntimeIdentifier.StartsWith('win-')) { 'zip' } else { 'tar.gz' }
    $archive = Join-Path $archiveDirectory "TVDemo-$Version-$RuntimeIdentifier.$extension"
    if (Test-Path $archive) { throw "Archive already exists: $archive" }

    dotnet publish samples/TSharpVision.Samples.TVDemo/TSharpVision.Samples.TVDemo.csproj `
        -c Release -r $RuntimeIdentifier --self-contained true `
        -p:PublishTrimmed=false -p:PublishSingleFile=false -p:UseAppHost=true -p:ContinuousIntegrationBuild=true `
        -p:TreatWarningsAsErrors=true -warnaserror -v minimal -o $publishDirectory

    $executable = 'TSharpVision.Samples.TVDemo'
    if ($extension -eq 'zip') { $executable += '.exe' }
    # What the archive needs to start. Assert-TVDemoArchive checks the complete list below, but takes these from deps.json.
    $nativeFiles = switch -Wildcard ($RuntimeIdentifier) {
        'win-*' { 'coreclr.dll'; 'SDL3.dll'; 'SDL3_ttf.dll'; 'SDL3_shadercross.dll' }
        'linux-*' { 'libcoreclr.so'; 'libSDL3.so*'; 'libSDL3_ttf.so*'; 'libSDL3_shadercross.so*' }
        'osx-*' { 'libcoreclr.dylib'; 'libSDL3*.dylib'; 'libSDL3_ttf*.dylib'; 'libSDL3_shadercross*.dylib' }
    }
    $required = @('TSharpVision.Drivers.Console.dll', 'TSharpVision.Drivers.Terminal.dll', 'TSharpVision.Drivers.SDL.dll') + @($nativeFiles)
    foreach ($file in $required) {
        if (-not (Test-Path (Join-Path $publishDirectory $file))) { throw "Missing publish payload: $file ($RuntimeIdentifier)" }
    }
    Copy-Item LICENSE $publishDirectory
    # The archive carries the native libraries, so it carries their notices as well.
    Copy-Item resources/licences/THIRD-PARTY-NOTICES.md, resources/licences/NATIVE-NOTICES.md, `
        resources/licences/BORLAND-TURBO-VISION-NOTICE.md $publishDirectory
    @"
TVDemo $Version ($RuntimeIdentifier)

Run $executable from this extracted directory (prefix ./ on Linux/macOS).
No separate .NET runtime is required.
TSharpVision.Samples.TVDemo.cfg selects the SDL driver, which opens a window. To run in a console or terminal, set the
environment variable TSHARPVISION_DRIVER to Win32ConsoleDriver (Windows) or AnsiTerminalDriver (Linux/macOS).
Keep the driver DLLs, native libraries, configuration and Help directory together.
SDL graphics require compatible system graphics libraries and a display.
Windows needs the Microsoft Visual C++ Redistributable, Linux needs glibc 2.38 or newer for SDL.
Windows binaries are unsigned; macOS binaries are unsigned/not notarized.
See the GitHub Release notes for package links and SHA-256 checksums.
"@ | Set-Content (Join-Path $publishDirectory 'README.txt') -Encoding utf8NoBOM
    if ($extension -eq 'zip') {
        Compress-Archive -Path (Join-Path $publishDirectory '*') -DestinationPath $archive
    }
    else {
        # Native Unix runners preserve executable bits inside tar, before artifact upload.
        chmod +x (Join-Path $publishDirectory $executable)
        # Without this, tar on macOS adds a file ._<name> for every file with extended attributes.
        $env:COPYFILE_DISABLE = '1'
        tar -czf $archive -C $publishDirectory .
    }
    Assert-TVDemoArchive $archive
    Write-Host "Created $archive"
}
finally { Pop-Location }
