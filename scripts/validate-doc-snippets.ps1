<#
.SYNOPSIS
Compiles the complete C# examples of README.md, README.NuGet.md and docs.

.DESCRIPTION
An example is complete when its block starts with a using directive; it then has to compile without a nullable warning. Other
blocks are fragments and are listed as skipped. Every example becomes an application, or a library when it only declares
types, that references all libraries: the projects of this repository or, with -PackageDirectory, the packages of a folder.
MyApp stands for the application of the reader. An example with the null driver needs no console and is also run.

.PARAMETER PackageDirectory
A folder with one version of the TSharpVision packages. Other packages come from nuget.org.

.PARAMETER Path
Markdown files to read instead of all.

.EXAMPLE
pwsh ./scripts/validate-doc-snippets.ps1
.EXAMPLE
pwsh ./scripts/validate-doc-snippets.ps1 -PackageDirectory artifacts/nuget -Path docs/drivers.md
#>
[CmdletBinding()]
param([string] $PackageDirectory, [string[]] $Path, [string] $OutputDirectory = 'artifacts/doc-snippets')

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory, $root)
if (Test-Path $OutputDirectory) { throw "The output directory must be fresh: $OutputDirectory" }
New-Item -ItemType Directory $OutputDirectory | Out-Null
$files = @(if ($Path) { $Path | ForEach-Object { Get-Item $_ } }
    else { Get-Item "$root/README.md", "$root/README.NuGet.md"; Get-ChildItem "$root/docs" -Recurse -Filter *.md | Where-Object FullName -notmatch '[\\/]audits[\\/]' })

# The examples do not take the settings of the repository.
foreach ($name in 'Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props') { '<Project />' | Set-Content "$OutputDirectory/$name" }
$projects = @(Get-ChildItem "$root/src", "$root/extensions" -Recurse -Filter *.csproj)
if ($PackageDirectory) {
    $feed = (Get-Item $PackageDirectory).FullName
    $core = @(Get-ChildItem $feed -Filter 'TSharpVision.*.nupkg' | Where-Object Name -match '^TSharpVision\.\d')
    if ($core.Count -ne 1) { throw "Expected one TSharpVision package in $feed." }
    $version = $core[0].BaseName.Substring('TSharpVision.'.Length)
    $references = $projects | ForEach-Object { "<PackageReference Include=`"$($_.BaseName)`" Version=`"[$version]`" />" }
    @"
<configuration>
  <config><add key="globalPackagesFolder" value="$OutputDirectory/packages" /></config>
  <packageSources><clear /><add key="local" value="$feed" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="TSharpVision" /><package pattern="TSharpVision.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content "$OutputDirectory/nuget.config"
}
else { $references = $projects | ForEach-Object { "<ProjectReference Include=`"$($_.FullName)`" />" } }

$examples = @(foreach ($file in $files) {
    $text = [IO.File]::ReadAllText($file.FullName)
    foreach ($block in [regex]::Matches($text, '(?ms)^```(csharp|cs)\b[^\n]*\n(.*?)^```')) {
        $place = "$([IO.Path]::GetRelativePath($root, $file.FullName).Replace('\', '/')):$($text.Substring(0, $block.Index).Split("`n").Count)"
        $code = $block.Groups[2].Value
        if ($code -notmatch '^\s*using\s+(static\s+)?[\w.]+;') { Write-Host "skipped (fragment): $place"; continue }
        $body = $code -replace '(?m)^\s*(using\s+(static\s+)?[\w.]+;|//.*)\s*$', ''
        $library = $body -match '^\s*(\[|namespace\b|((public|internal|static|sealed|abstract|partial)\s+)*(class|record|struct|interface|enum)\b)'
        if ($code -match '\bMyApp\b' -and $code -notmatch '\bclass\s+MyApp\b') { $code += 'class MyApp : TSharpVision.TApplication;' }
        $name = $place -replace '\W+', '_'
        New-Item -ItemType Directory "$OutputDirectory/$name" | Out-Null
        $code | Set-Content "$OutputDirectory/$name/Program.cs"
        @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>$($library ? 'Library' : 'Exe')</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <WarningsAsErrors>nullable</WarningsAsErrors>
    <!-- The native libraries of SDL for every system are large: leave packages where NuGet has them, and run from there. -->
    <CopyLocalLockFileAssemblies>false</CopyLocalLockFileAssemblies>
    <GenerateRuntimeConfigDevFile>true</GenerateRuntimeConfigDevFile>
  </PropertyGroup>
  <ItemGroup>$($references -join '')</ItemGroup>
</Project>
"@ | Set-Content "$OutputDirectory/$name/$name.csproj"
        [pscustomobject]@{ Place = $place; Name = $name; Run = $code -match '\bNullDriver\b' }
    }
})
if (-not $examples.Count) { throw 'No complete example was found.' }

$solution = "$OutputDirectory/examples.slnx"
@('<Solution>') + ($examples | ForEach-Object { '<Project Path="{0}/{0}.csproj" />' -f $_.Name }) + '</Solution>' | Set-Content $solution
$log = @(& dotnet build $solution -v quiet --artifacts-path "$OutputDirectory/build")
$built = $LASTEXITCODE -eq 0
$log | Set-Content "$OutputDirectory/build.log"
$errors = @($log | Where-Object { $_ -match ': error |^error ' } | Sort-Object -Unique)
$failed = 0
foreach ($example in $examples) {
    $problems = @($errors | Where-Object { $_.Contains("$($example.Name).csproj]") })
    $run = $example.Run -and -not $problems.Count
    if ($run) {
        $output = @(& dotnet "$OutputDirectory/build/bin/$($example.Name)/debug/$($example.Name).dll" 2>&1)
        if ($LASTEXITCODE -ne 0) { $problems = @("ended with $LASTEXITCODE") + $output }
    }
    Write-Host "$($problems.Count ? 'FAILED' : $run ? 'compiled and run' : 'compiled'): $($example.Place)"
    $problems | ForEach-Object { Write-Host "    $_" }
    if ($problems.Count) { $failed++ }
}
if ($failed -or -not $built) { throw "$failed of $($examples.Count) examples failed; see $OutputDirectory/build.log." }
Write-Host "$($examples.Count) examples compiled."
