# What a release package is. Dot-sourced by pack-local-packages.ps1 (ordinary CI and release) and tool-smoke.ps1.
# Libraries have lib/<tfm>/<Id>.dll and a snupkg; .NET tool packages (PackAsTool) carry the assemblies they need.
. (Join-Path $PSScriptRoot 'distribution-guard.ps1')

# The packages of a release, a tool with its command. A project that becomes packable has to be added here as well.
$script:ReleasePackages = [ordered]@{
    'TSharpVision' = ''; 'TSharpVision.Drivers.Console' = ''; 'TSharpVision.Drivers.Terminal' = ''; 'TSharpVision.Drivers.SDL' = ''
    'TSharpVision.Graphics' = ''; 'TSharpVision.CodeEditor' = ''; 'TSharpVision.HexView' = ''; 'TSharpVision.TableView' = ''
    'TSharpVision.Terminal' = ''
    'TSharpVision.ResourceCompiler' = 'svrc'; 'TSharpVision.HelpCompiler' = 'svhc'; 'TSharpVision.ResourceTools' = 'svres'
    'TSharpVision.DialogDesigner' = 'svdlgdsn'; 'TSharpVision.ThemeDesigner' = 'svtd'; 'TSharpVision.FontDesigner' = 'svfd'
}

# The two tools with a window. They carry SDL3 for every platform, and these files beside the program: a copy of the
# repository file, or '' for what the build makes.
$script:DesktopTools = @{
    'TSharpVision.ThemeDesigner' = @{ 'svtd.cfg' = 'svtd.cfg'; 'Help/theme-designer.hlp' = '' }
    'TSharpVision.FontDesigner' = @{ 'svfd.cfg' = 'svfd.cfg'; 'Help/font-designer.hlp' = ''
        'Samples/tsharpvision-sample.tvf' = 'Samples/tsharpvision-sample.tvf'; 'Samples/illustrative.tvmap.json' = 'Samples/illustrative.tvmap.json'
        'MappingProfiles/cp852.tvmap.json' = 'MappingProfiles/cp852.tvmap.json'
        'MappingProfiles/printable-ascii.tvmap.json' = 'MappingProfiles/printable-ascii.tvmap.json'
        'MappingProfiles/mapping-profile.schema.json' = 'MappingProfiles/mapping-profile.schema.json' }
}

# The files of the SDL3 packages that a desktop tool carries, by their name in the tool folder, from the NuGet folder of the build.
# All but vkd3d, which their projects leave out.
function Get-SdlFiles {
    $folder = $env:NUGET_PACKAGES ? $env:NUGET_PACKAGES : (Join-Path ([Environment]::GetFolderPath('UserProfile')) '.nuget/packages')
    $files = @{}
    [xml] $versions = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../Directory.Packages.props') -Raw
    foreach ($item in $versions.SelectNodes("//PackageVersion[starts-with(@Include, 'SDL3-CS')]")) {
        $package = Join-Path $folder "$($item.Include.ToLowerInvariant())/$($item.Version)"
        if (-not (Test-Path -LiteralPath $package)) { throw "Restore the solution first: $package is missing." }
        if ($item.Include -eq 'SDL3-CS') { $files['SDL3-CS.dll'] = Join-Path $package 'lib/net10.0/SDL3-CS.dll'; continue }
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $package 'runtimes') -Recurse -File -Exclude 'libvkd3d*') {
            $files[[IO.Path]::GetRelativePath($package, $file.FullName).Replace('\', '/')] = $file.FullName
        }
    }
    return $files
}

function Assert-ReleasePackageSet([object[]] $Packages) {
    $expected = $script:ReleasePackages.Keys | ForEach-Object { "$_ $($script:ReleasePackages[$_])".Trim() }
    $found = $Packages | ForEach-Object { "$($_.PackageId) $(if ($_.IsTool) { $_.Properties.ToolCommandName })".Trim() }
    $difference = @(Compare-Object $expected $found -CaseSensitive | ForEach-Object { "$($_.SideIndicator -eq '<=' ? 'missing' : 'not in the list'): $($_.InputObject)" })
    if ($difference.Count) { throw "The packable projects are not the packages of a release (verify-release-package.ps1):`n  $($difference -join "`n  ")" }
}

function Read-Nuspec {
    param([Parameter(Mandatory)][string] $PackagePath)

    $nuspec = @(Read-DistributionEntries $PackagePath | Where-Object Name -like '*.nuspec')
    if ($nuspec.Count -ne 1) { throw "Package '$PackagePath' contains $($nuspec.Count) nuspec files; expected exactly one." }
    $document = [xml]::new()
    $document.Load([IO.MemoryStream]::new($nuspec[0].Bytes))
    $metadata = $document.SelectSingleNode("/*[local-name()='package']/*[local-name()='metadata']")
    if ($null -eq $metadata) { throw "Package '$PackagePath' has no nuspec metadata element." }

    [pscustomobject]@{
        Id           = $metadata.SelectSingleNode("*[local-name()='id']").InnerText
        Version      = $metadata.SelectSingleNode("*[local-name()='version']").InnerText
        Dependencies = @($metadata.SelectNodes(".//*[local-name()='dependency']"))
        Metadata     = $metadata
    }
}

# An assembly must not reference test, sample, diagnostics or application code.
function Assert-AssemblyReferences {
    param($Entry, [string] $Path)

    $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.MemoryStream]::new([byte[]] $Entry.Bytes))
    try {
        $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $names = @(
            foreach ($handle in $reader.AssemblyReferences) {
                $reader.GetString($reader.GetAssemblyReference($handle).Name)
            }
            foreach ($handle in $reader.TypeReferences) {
                $type = $reader.GetTypeReference($handle)
                $reader.GetString($type.Namespace) + '.' + $reader.GetString($type.Name)
            }
            foreach ($handle in $reader.TypeDefinitions) {
                $type = $reader.GetTypeDefinition($handle)
                $reader.GetString($type.Namespace) + '.' + $reader.GetString($type.Name)
            }
        )
        if (@($names | Where-Object { $_ -match 'TSharpCommander|TSharpVision\.(Diagnostics|Tests?|TestSupport|Samples)(?:\.|$)' }).Count) {
            throw "Forbidden assembly/type reference in '$($Entry.Name)' of '$Path'."
        }
    }
    finally { $pe.Dispose() }
}

# The entries of a package: what NuGet writes, the common files of Directory.Build.props and .targets, and the payload.
function Get-ExpectedPackageEntries {
    param($Package, [bool] $IsSymbol)

    $id = $Package.PackageId
    '[Content_Types].xml', '_rels/.rels', 'package/services/metadata/core-properties/nuget.psmdcp', "$id.nuspec"
    if ($IsSymbol) { return "lib/net10.0/$id.pdb" }
    'LICENSE', 'README.md', 'THIRD-PARTY-NOTICES.md', 'TSharpVision.png'
    if (-not $Package.IsTool) {
        "lib/net10.0/$id.dll", "lib/net10.0/$id.xml"
        if ($id -eq 'TSharpVision') { 'buildTransitive/TSharpVision.targets' }
        return
    }
    'tools/net10.0/any/DotnetToolSettings.xml'
    foreach ($part in @($Package) + @($Package.Bundled)) {
        $extensions = $part.IsTool ? @('dll', 'pdb', 'deps.json', 'runtimeconfig.json') : @('dll', 'pdb', 'xml')
        $extensions | ForEach-Object { "tools/net10.0/any/$($part.Properties.AssemblyName).$_" }
    }
    if ($script:DesktopTools.Contains($id)) {
        'NATIVE-NOTICES.md'
        @($script:DesktopTools[$id].Keys) + @((Get-SdlFiles).Keys) | ForEach-Object { "tools/net10.0/any/$_" }
    }
}

function Assert-ReleasePackage {
    param($Package, [string] $Path, [string] $ExpectedCommit)

    $isSymbol = [IO.Path]::GetExtension($Path) -eq '.snupkg'
    $properties = $Package.Properties
    if ($properties.TargetFramework -ne 'net10.0' -or $properties.TargetFrameworks) { throw "'$($Package.PackageId)' must target net10.0 only." }
    if ($Package.IsTool -and $isSymbol) { throw "Tool package '$($Package.PackageId)' must not produce '$Path'." }

    $entries = @(Read-DistributionEntries $Path)
    # An older SDK gives this file a random name.
    foreach ($entry in $entries) { $entry.Name = $entry.Name -creplace '^(package/services/metadata/core-properties/)[0-9a-f]{32}(?=\.psmdcp$)', '$1nuget' }
    $copies = @{
        'LICENSE' = 'LICENSE'
        'README.md' = 'README.NuGet.md'
        'THIRD-PARTY-NOTICES.md' = 'resources/licences/THIRD-PARTY-NOTICES.md'
        'TSharpVision.png' = 'TSharpVision.png'
        'buildTransitive/TSharpVision.targets' = 'src/TSharpVision/buildTransitive/TSharpVision.targets'
        'NATIVE-NOTICES.md' = 'resources/licences/NATIVE-NOTICES.md'
    }
    $desktopFiles = $script:DesktopTools[$Package.PackageId]
    if ($desktopFiles) {
        foreach ($name in $desktopFiles.Keys | Where-Object { $desktopFiles[$_] }) { $copies["tools/net10.0/any/$name"] = "tools/$($Package.PackageId)/$($desktopFiles[$name])" }
    }
    Assert-DistributionContent -Path $Path -Entries $entries -Expected @(Get-ExpectedPackageEntries $Package $isSymbol) -CopyOf $copies
    if ($desktopFiles) {
        $sdl = Get-SdlFiles
        foreach ($name in $sdl.Keys) {
            $bytes = ($entries | Where-Object Name -ceq "tools/net10.0/any/$name").Bytes
            if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([byte[]] $bytes)) -ne (Get-FileHash -LiteralPath $sdl[$name] -Algorithm SHA256).Hash) {
                throw "$name in '$Path' is not the file of its SDL3 package."
            }
        }
    }

    $metadata = (Read-Nuspec -PackagePath $Path).Metadata
    $repository = $metadata.SelectSingleNode("*[local-name()='repository']")
    if ($null -eq $repository -or $repository.url -ne $properties.RepositoryUrl -or
        $repository.type -ne $properties.RepositoryType) {
        throw "Invalid repository metadata in '$Path'."
    }
    if ($ExpectedCommit -and $repository.GetAttribute('commit') -ne $ExpectedCommit) {
        throw "Repository commit in '$Path' does not match the dispatch commit."
    }
    # NuGet writes 'Package Description' when a project has none.
    $description = $metadata.SelectSingleNode("*[local-name()='description']")
    if ($null -eq $description -or $description.InnerText.Trim() -in '', 'Package Description') { throw "No description in '$Path'." }
    if (-not $isSymbol) {
        $license = $metadata.SelectSingleNode("*[local-name()='license']")
        $readme = $metadata.SelectSingleNode("*[local-name()='readme']")
        $icon = $metadata.SelectSingleNode("*[local-name()='icon']")
        if ($null -eq $license -or $license.type -ne 'expression' -or
            $license.InnerText -ne $properties.PackageLicenseExpression -or
            $null -eq $readme -or $readme.InnerText -ne 'README.md') {
            throw "Missing or incorrect license/README in '$Path'."
        }
        if ($null -eq $icon -or $icon.InnerText -cne 'TSharpVision.png' -or
            $null -ne $metadata.SelectSingleNode("*[local-name()='iconUrl']")) {
            throw "Missing or incorrect package icon metadata in '$Path'."
        }
    }

    $groups = @($metadata.SelectNodes("*[local-name()='dependencies']/*[local-name()='group']"))
    if ($Package.IsTool) {
        $types = @($metadata.SelectNodes("*[local-name()='packageTypes']/*[local-name()='packageType']") |
            ForEach-Object { $_.GetAttribute('name') })
        if (($types -join ',') -ne 'DotnetTool') {
            throw "Tool package '$Path' must have exactly the DotnetTool package type; found '$($types -join ', ')'."
        }
        if ($groups.Count -or $metadata.SelectNodes(".//*[local-name()='dependency']").Count) {
            throw "Tool package '$Path' must not declare NuGet dependencies."
        }
        $settings = [xml]::new()
        $settings.Load([IO.MemoryStream]::new(($entries | Where-Object Name -like '*/DotnetToolSettings.xml').Bytes))
        $commands = @($settings.SelectNodes('/DotNetCliTool/Commands/Command'))
        $entryPoint = "$($properties.AssemblyName).dll"
        if ($commands.Count -ne 1 -or $commands[0].Name -cne $properties.ToolCommandName -or
            $commands[0].EntryPoint -cne $entryPoint -or $commands[0].Runner -ne 'dotnet') {
            throw "DotnetToolSettings.xml in '$Path' must declare one '$($properties.ToolCommandName)' command running '$entryPoint'."
        }
    }
    else {
        if ($groups.Count -ne 1 -or $groups[0].GetAttribute('targetFramework') -ne 'net10.0') {
            throw "'$Path' must have one dependency group, for net10.0."
        }
        foreach ($dependency in $metadata.SelectNodes(".//*[local-name()='dependency']")) {
            if ($dependency.id -match 'TSharpCommander|\.Diagnostics(?:\.|$)|\.Tests?(?:\.|$)|\.Samples(?:\.|$)') {
                throw "Forbidden dependency '$($dependency.id)' in '$Path'."
            }
        }
    }
    foreach ($entry in $entries | Where-Object { $_.Name -like '*.dll' -and $_.Name -notlike '*/runtimes/*' }) { Assert-AssemblyReferences $entry $Path }
}
