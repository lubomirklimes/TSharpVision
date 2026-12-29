<#
.SYNOPSIS
Builds an application from packed TSharpVision packages, deploys external themes with it and shows each one.

.DESCRIPTION
Copies tests/PackageConsumers/ThemeConsumer outside the repository, restores it from the given packages only, and
publishes it three times: without a themes folder, with one external theme, and with all of them. Each publish output is
moved to a new folder and run there with --check, which applies every theme and shows frames of it. A fourth run reads
the themes from a folder beside the application (TSHARPVISION_SDLGPU_THEMES_DIR).

For each theme the diagnostics of the driver must name the font files of its theme.json, or of the external
themes it builds on, and no fallback. The published
files may not contain a path of the repository or of the theme folder.

Needs a desktop and a GPU backend with the shader pipeline.

.PARAMETER PackageDirectory
A folder with TSharpVision.<version>.nupkg, TSharpVision.Graphics.<version>.nupkg and TSharpVision.Drivers.SDL.<version>.nupkg.

.PARAMETER ThemesDirectory
A folder of theme folders. Defaults to a copy of the test fixtures, with two that have a font of their own.

.PARAMETER Theme
The theme folders to deploy; the first one is also deployed alone. Defaults to all of ThemesDirectory.

.PARAMETER Backend
The GPU backend: direct3d12, vulkan or metal. By default SDL chooses.

.EXAMPLE
pwsh ./scripts/theme-consumer-smoke.ps1 -PackageDirectory artifacts/nuget -Backend vulkan
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $PackageDirectory,
    [string] $ThemesDirectory,
    [string[]] $Theme,
    [string] $OutputDirectory,
    [string] $Backend,
    [ValidateSet('net10.0', 'net11.0')]
    [string] $Framework = 'net10.0'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'platform.ps1')

$root = Split-Path -Parent $PSScriptRoot
$feed = [IO.Path]::GetFullPath($PackageDirectory, $PWD.Path)
$OutputDirectory = [IO.Path]::GetFullPath(($OutputDirectory ? $OutputDirectory : (Join-Path $root 'artifacts/theme-consumer')), $PWD.Path)
$work = Join-Path ([IO.Path]::GetTempPath()) "theme-consumer-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
New-Item -ItemType Directory $work | Out-Null
if ($ThemesDirectory) { $ThemesDirectory = [IO.Path]::GetFullPath($ThemesDirectory, $PWD.Path) }
else {
    $ThemesDirectory = Join-Path $work 'fixtures'
    Copy-Item -Recurse (Join-Path $root 'tests/Fixtures/ThemeCatalog') $ThemesDirectory
    foreach ($name in 'fixture-computer', 'fixture-lined') { Copy-Item -Recurse (Join-Path $root "tests/Fixtures/Themes/$name") $ThemesDirectory }
}
if (-not $Theme) { $Theme = @(Get-ChildItem -LiteralPath $ThemesDirectory -Directory | Sort-Object Name | ForEach-Object Name) }
$builtIn = @('classic', 'modern-light', 'modern-dark')
$runtime = Get-LocalRuntimeIdentifier
$package = @(Get-ChildItem -LiteralPath $feed -Filter 'TSharpVision.Drivers.SDL.*.nupkg')
if ($package.Count -ne 1) { throw "Expected one TSharpVision.Drivers.SDL package in $feed." }
$version = $package[0].BaseName.Substring('TSharpVision.Drivers.SDL.'.Length)

if (Test-Path $OutputDirectory) { Remove-Item -Recurse -Force $OutputDirectory }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$summary = [Collections.Generic.List[string]]::new()
$summary.Add((Get-PlatformLine))
$summary.Add("TSharpVision $version, $Framework, $runtime, backend $($Backend ? $Backend : 'chosen by SDL')")
$savedPackages = $env:NUGET_PACKAGES

# The id of a theme and the font files that it names itself or inherits from an external theme; of a list any one may be
# drawn, as not every system has all. Hash is that of a file in a theme folder, null for a 'system:' font.
function Get-Theme([string] $Folder) {
    $json = Get-Content -Raw -LiteralPath (Join-Path $Folder 'theme.json') | ConvertFrom-Json -AsHashtable
    $fonts = @{}
    $parent = Join-Path (Split-Path -Parent $Folder) $json.baseTheme
    if ($json.baseTheme -notin $builtIn -and (Test-Path -LiteralPath $parent)) { $fonts = (Get-Theme $parent).Fonts }
    if ($json['typography']) {
        foreach ($key in 'uiFont', 'cellFont', 'uiFontSemibold') {
            $files = @(@($json.typography[$key]) | Where-Object { $_ -match '\.(ttf|otf|ttc|tvf)$' })
            if (-not $files.Count) { continue }
            $own = Join-Path $Folder $files[0]
            $fonts[$key] = [pscustomobject]@{
                Files = @($files | ForEach-Object { [IO.Path]::GetFileName(($_ -replace '^system:')) })
                Hash = (Test-Path -LiteralPath $own) ? (Get-FileHash -LiteralPath $own).Hash : $null
            }
            if ($key -eq 'uiFont' -and -not $json.typography['uiFontSemibold']) { $fonts.Remove('uiFontSemibold') }
        }
    }
    [pscustomobject]@{ Id = $json.id; Fonts = $fonts; Base = $json.baseTheme }
}

function Invoke-Consumer([string] $Name, [string] $Folder, [string[]] $Ids, [object[]] $Themes, [string] $External) {
    $exe = Join-Path $Folder (Get-ExecutableName 'ThemeConsumer')
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.WorkingDirectory = [IO.Path]::GetTempPath()
    $start.RedirectStandardOutput = $start.RedirectStandardError = $true
    foreach ($argument in @('--check') + $Ids) { $start.ArgumentList.Add($argument) }
    foreach ($key in @($start.Environment.Keys | Where-Object { $_ -like 'TSHARPVISION_*' -or $_ -like 'TSV_*' })) { [void] $start.Environment.Remove($key) }
    $start.Environment['TSHARPVISION_SDLGPU_DIAGNOSTICS'] = '1'
    if ($Backend) { $start.Environment['TSHARPVISION_SDLGPU_BACKEND'] = $Backend }
    if ($External) { $start.Environment['TSHARPVISION_SDLGPU_THEMES_DIR'] = $External }
    $process = [Diagnostics.Process]::Start($start)
    $errorText = $process.StandardError.ReadToEndAsync()
    $output = $process.StandardOutput.ReadToEndAsync()
    if (-not $process.WaitForExit(120000)) { $process.Kill($true); throw "$Name did not end." }
    $log = $errorText.Result.Replace("`r", '')
    $output.Result, $log | Set-Content (Join-Path $OutputDirectory "$Name.log")
    if ($process.ExitCode -ne 0) { throw "$Name ended with $($process.ExitCode):`n$($output.Result)`n$log" }

    $listed = @([regex]::Matches($output.Result, '(?m)^listed=(\S+) source=(\S+) valid=(\S+)') | ForEach-Object { $_.Groups[1].Value })
    $wanted = @($builtIn) + @($Themes | ForEach-Object Id)
    if (Compare-Object $listed $wanted) { throw "$Name lists $($listed -join ', '); expected $($wanted -join ', ')." }
    if ($output.Result -match 'valid=False') { throw "$Name has an invalid theme:`n$($output.Result)" }
    if ("$log`n$($output.Result)" -match 'fontFallback=|could not be opened|UI text fonts unavailable|Styled (rendering|UI text) unavailable|Not shown:|warning: typography') { throw "${Name}: a font fell back:`n$log" }
    foreach ($id in $Ids) {
        if ($output.Result -notmatch "(?m)^apply=$([regex]::Escape($id)) success=True active=$([regex]::Escape($id)) ") { throw "$Name did not apply $id." }
    }
    # The driver logs a font when it builds one. A theme with the font of the theme before it builds nothing, which counts only
    # when both have the same file.
    $fonts = 0
    $drawn = @{}
    foreach ($part in [regex]::Matches($log, "(?s)applying=(\S+)\n(.*?)(?=\napplying=|\z)")) {
        $t = $Themes | Where-Object Id -eq $part.Groups[1].Value
        $new = @{}
        foreach ($line in [regex]::Matches($part.Groups[2].Value, "surface=screen (uiFont|cellFont)='([^']+)'(?:.*? semibold='([^']+)')?")) {
            $new[$line.Groups[1].Value] = $line.Groups[2].Value
            if ($line.Groups[3].Success) { $new['uiFontSemibold'] = $line.Groups[3].Value }
        }
        foreach ($key in $new.Keys) {
            $drawn[$key] = [pscustomobject]@{ File = $new[$key]; Hash = $t -and $t.Fonts.ContainsKey($key) ? $t.Fonts[$key].Hash : $null }
        }
        if (-not $t) { continue }
        foreach ($key in $t.Fonts.Keys) {
            $file = $drawn.ContainsKey($key) ? $drawn[$key].File : 'nothing'
            if ($file -notin $t.Fonts[$key].Files) { throw "${Name}: $($t.Id) has $key $($t.Fonts[$key].Files -join ', '), but '$file' was drawn." }
            if ($drawn[$key].Hash -ne $t.Fonts[$key].Hash) { throw "${Name}: $($t.Id) has another $file than the theme that drew it." }
            $fonts++
        }
    }
    if ($fonts -eq 0 -and @($Themes | Where-Object { $_.Fonts.Count }).Count) { throw "${Name}: no font was confirmed." }
    $summary.Add("${Name}: $($Ids.Count) themes shown, listed $($listed -join ', '); $fonts fonts of external themes confirmed, no fallback")
    Write-Host $summary[-1]
}

try {
    $app = Join-Path $work 'ThemeConsumer'
    Copy-Item -Recurse (Join-Path $root 'tests/PackageConsumers/ThemeConsumer') $app
    Get-ChildItem $app -Directory -Include bin, obj -Recurse | Remove-Item -Recurse -Force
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
    $env:NUGET_PACKAGES = Join-Path $work 'packages'
    $themes = @($Theme | ForEach-Object { Get-Theme (Join-Path $ThemesDirectory $_) })

    $single = @($Theme | Where-Object { (Get-Theme (Join-Path $ThemesDirectory $_)).Base -in $builtIn } | Select-Object -First 1)
    $stages = @(
        [pscustomobject]@{ Name = 'default'; Folders = @() },
        [pscustomobject]@{ Name = 'one'; Folders = $single },
        [pscustomobject]@{ Name = 'several'; Folders = $Theme })
    foreach ($stage in $stages) {
        $publish = Join-Path $work "publish-$($stage.Name)"
        # As an environment variable: on the command line the semicolons would separate properties.
        $env:ThemeFolders = ($stage.Folders | ForEach-Object { Join-Path $ThemesDirectory $_ }) -join ';'
        & dotnet publish (Join-Path $app 'ThemeConsumer.csproj') -c Release -r $runtime --self-contained false -o $publish `
            "-p:TSharpVisionVersion=$version" (Get-FrameworkArgument $Framework) *> (Join-Path $OutputDirectory "publish-$($stage.Name).log")
        if ($LASTEXITCODE -ne 0) { Get-Content (Join-Path $OutputDirectory "publish-$($stage.Name).log") -Tail 30 | Write-Host; throw 'dotnet publish failed.' }

        # Run a copy under another path: nothing may point back to where the application was built or its themes came from.
        $deployed = Join-Path $work "deployed-$($stage.Name)"
        Move-Item $publish $deployed
        $found = @(if (Test-Path (Join-Path $deployed 'themes')) { Get-ChildItem (Join-Path $deployed 'themes') -Directory | ForEach-Object Name })
        if (Compare-Object $found @($stage.Folders)) { throw "$($stage.Name): deployed themes are $($found -join ', ')." }
        foreach ($file in Get-ChildItem $deployed -Recurse -File) {
            $text = [Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes($file.FullName))
            foreach ($path in $root, $ThemesDirectory) {
                foreach ($form in $path, $path.Replace('\', '/'), $path.Replace('\', '\\')) {
                    if ($text.Contains($form, [StringComparison]::OrdinalIgnoreCase)) { throw "$($file.Name) contains $form." }
                }
            }
        }
        $deployedThemes = @($stage.Folders | ForEach-Object { Get-Theme (Join-Path $deployed "themes/$_") })
        Invoke-Consumer $stage.Name $deployed (@($builtIn) + @($deployedThemes | ForEach-Object Id)) $deployedThemes $null
    }
    # The same application without a themes folder, told where the themes are.
    $external = Join-Path $work 'external themes'
    Copy-Item -Recurse (Join-Path $work 'deployed-several/themes') $external
    Invoke-Consumer 'external' (Join-Path $work 'deployed-default') @($themes | ForEach-Object Id) $themes $external
    $summary.Add('PASSED')
}
catch { $summary.Add("FAILED: $($_.Exception.Message)"); throw }
finally {
    $env:NUGET_PACKAGES = $savedPackages
    $env:ThemeFolders = $null
    $summary | Set-Content (Join-Path $OutputDirectory 'summary.txt')
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
Write-Host "Theme consumer passed; logs in $OutputDirectory"
