# What may leave this repository. Dot-sourced by the pack, publish and release scripts; verify-distribution.ps1 checks the
# repository alone.
#
# A package or archive has exactly the entries that its script expects. Copies of repository files are unchanged, and the
# assemblies built here embed only the resources listed below. Nothing may contain a path of the build machine.
# The built-in themes are compiled code: ThemePackagingE7Tests allows classic, modern-light and modern-dark only.

Set-StrictMode -Version Latest

$script:FontPattern = '\.(ttf|otf|ttc|tvf|fnt|fon|psf|psfu|bdf|pcf|rom|xex)$'
# What is in one of these is not looked at, so none may be in the repository.
$script:ArchivePattern = '\.(zip|7z|rar|gz|tgz|tar|trx)$'
# A font under any name: TrueType, OpenType, a collection, WOFF or TVF by its first bytes.
function Test-FontData([byte[]] $Bytes) {
    return $Bytes.Length -ge 4 -and [Convert]::ToHexString($Bytes, 0, 4) -in '00010000', '4F54544F', '74746366', '774F4646', '774F4632', '5456461A'
}
# The fonts and archives that the repository itself needs: generated test fixtures, the samples of the Font Designer, Unicode data.
$script:RepositoryBinaries = @(
    'samples/TSharpVision.Samples.TVDemo/Unicode/CharacterNames.txt.gz'
    'tests/Fixtures/Fonts/fixture-outline.ttf'
    'tests/Fixtures/Themes/fixture-computer/fixture-computer.ttf'
    'tests/Fixtures/Themes/fixture-lined/Fixture Display.ttf'
    'tools/TSharpVision.FontDesigner/Samples/Construction/construction-base.tvf'
    'tools/TSharpVision.FontDesigner/Samples/Construction/construction-oversized.tvf'
    'tools/TSharpVision.FontDesigner/Samples/Construction/construction-reference.tvf'
    'tools/TSharpVision.FontDesigner/Samples/Production/accents.tvf'
    'tools/TSharpVision.FontDesigner/Samples/Production/tall.tvf'
    'tools/TSharpVision.FontDesigner/Samples/tsharpvision-sample.tvf')

# Every embedded resource of the assemblies built here, and the folder of the file it is made from. Others are named one by one.
$script:EmbeddedResources = @{
    'TSharpVision' = @{ Prefix = 'TSharpVision.Localization.'; Folder = 'resources/localization'; Files = @(
        'tsharpvision_cs.tvr', 'tsharpvision_de.tvr', 'tsharpvision_en.tvr', 'tsharpvision_es.tvr'
        'tsharpvision_fr.tvr', 'tsharpvision_it.tvr', 'tsharpvision_pl.tvr', 'tsharpvision_sk.tvr') }
    'TSharpVision.Drivers.SDL' = @{ Prefix = 'TSharpVision.Drivers.SDL.Gpu.Shaders.'; Folder = 'src/TSharpVision.Drivers.SDL/Gpu/Shaders'; Files = @(
        'BgFrag.spv', 'BgVert.spv', 'ClusterFrag.spv', 'CurvatureFrag.spv', 'GlowFrag.spv', 'GlyphFrag.spv', 'GlyphVert.spv'
        'GraphicsImageFrag.spv', 'GraphicsShapeFrag.spv', 'GraphicsVert.spv', 'PhysicalPaletteFrag.spv', 'PostVert.spv'
        'ShadowMaskFrag.spv', 'StyledShapeFrag.spv', 'StyledShapeVert.spv') }
    'TSharpVision.CodeEditor' = @{ Prefix = 'TSharpVision.CodeEditor.Syntax.TextMate.Grammars.'
        Folder = 'extensions/TSharpVision.CodeEditor/Syntax/TextMate/Grammars'; Files = @('toml.tmLanguage.json') }
    'TSharpVision.Samples.TVDemo' = @{ Prefix = 'TSharpVision.Samples.TVDemo.'
        Folder = 'samples/TSharpVision.Samples.TVDemo/Unicode'; Files = @('CharacterNames.txt.gz')
        Others = @{
            'TVDemo-16.png' = 'samples/TSharpVision.Samples.TVDemo/Assets/TVDemo-16.png'
            'TVDemo-32.png' = 'samples/TSharpVision.Samples.TVDemo/Assets/TVDemo-32.png'
            'TVDemo-48.png' = 'samples/TSharpVision.Samples.TVDemo/Assets/TVDemo-48.png'
            'TVDemo-64.png' = 'samples/TSharpVision.Samples.TVDemo/Assets/TVDemo-64.png'
            'TVDemo-128.png' = 'samples/TSharpVision.Samples.TVDemo/Assets/TVDemo-128.png'
            'TVDemo-256.png' = 'samples/TSharpVision.Samples.TVDemo/Assets/TVDemo-256.png'
        } }
}

# A version that may be published: a release, or a numbered alpha, beta, preview or rc. Never a development version
# such as 2.0.0-dev nor a local feed version.
function Assert-PublishableVersion {
    param([Parameter(Mandatory)][string] $Version)

    if ($Version -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-(alpha|beta|preview|rc)\.[1-9]\d*)?$') {
        throw "Version '$Version' must not be published. Use X.Y.Z or X.Y.Z-preview.N (alpha, beta, preview, rc)."
    }
}

# Whether these bytes are the repository file. Git may change line ends, so they do not count. Equals and HashSet compare
# exactly; -ceq and -cin would ignore some control characters.
function Test-RepositoryCopy([byte[]] $Bytes, [string] $File) {
    $texts = foreach ($content in $Bytes, [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '..' $File))) {
        [Text.Encoding]::Latin1.GetString($content).Replace("`r", '')
    }
    return $texts[0].Equals($texts[1])
}

# An assembly built here has the name of its file, and embeds what the table above says.
function Get-AssemblyProblems([string] $Name, [byte[]] $Bytes) {
    $assembly = [IO.Path]::GetFileNameWithoutExtension($Name)
    $table = $script:EmbeddedResources[$assembly]
    $missing = [Collections.Generic.Dictionary[string, string]]::new() # the resource and its file
    if ($table) {
        foreach ($file in $table.Files) { $missing[$table.Prefix + $file] = "$($table.Folder)/$file" }
        if ($table.Contains('Others')) { foreach ($resourceName in $table.Others.Keys) { $missing[$resourceName] = $table.Others[$resourceName] } }
    }
    $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.MemoryStream]::new($Bytes))
    try {
        $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $real = $reader.GetString($reader.GetAssemblyDefinition().Name)
        if ($real -cne $assembly) { "$Name is the assembly $real" }
        $section = $pe.GetSectionData($pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress)
        foreach ($handle in $reader.ManifestResources) {
            $resource = $reader.GetManifestResource($handle)
            $resourceName = $reader.GetString($resource.Name)
            $source = $null
            if (-not $missing.Remove($resourceName, [ref] $source)) { $problem = 'is not expected' }
            elseif (-not $resource.Implementation.IsNil) { $problem = 'is in another file' }
            else {
                $blob = $section.GetReader([int] $resource.Offset, $section.Length - [int] $resource.Offset)
                $data = $blob.ReadBytes($blob.ReadInt32())
                if (Test-RepositoryCopy $data $source) { continue }
                $problem = 'differs from the repository'
            }
            "${Name}: the embedded $resourceName $problem"
        }
        foreach ($resourceName in $missing.Keys) { "$Name does not embed $resourceName" }
    }
    finally { $pe.Dispose() }
}

# What is wrong with the content of a file whose name is right: another format, or another assembly.
function Get-FormatProblems([string] $Name, [byte[]] $Bytes) {
    try {
        switch -Regex ($Name) {
            '\.(xml|nuspec|psmdcp|rels|targets)$' { [void] [Xml.Linq.XDocument]::Load([IO.MemoryStream]::new($Bytes)) }
            '\.json$' { [void] [Text.Json.JsonDocument]::Parse([Text.Encoding]::UTF8.GetString($Bytes).TrimStart([char] 0xFEFF)) }
            '\.pdb$' {
                $provider = [System.Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream([IO.MemoryStream]::new($Bytes))
                try { [void] $provider.GetMetadataReader() } finally { $provider.Dispose() }
            }
            '(^|/)(TSharpVision[^/]*|sv(rc|hc|res|td|fd))\.dll$' { Get-AssemblyProblems $Name $Bytes }
        }
    }
    catch { "$Name cannot be read: $($_.Exception.Message)" }
}

# The files of a .nupkg, .snupkg, .zip or .tar.gz as name and bytes.
function Read-DistributionEntries([string] $Path) {
    $Path = [IO.Path]::GetFullPath($Path, $PWD.Path)
    $file = [IO.File]::OpenRead($Path)
    try {
        if ($Path -match '\.(nupkg|snupkg|zip)$') {
            foreach ($entry in [IO.Compression.ZipArchive]::new($file).Entries) {
                if ($entry.FullName -match '[\\/]$' -and $entry.Length -eq 0) { continue }
                $buffer = [IO.MemoryStream]::new()
                $stream = $entry.Open()
                try { $stream.CopyTo($buffer) } finally { $stream.Dispose() }
                [pscustomobject]@{ Name = $entry.FullName.Replace('\', '/'); Bytes = $buffer.ToArray() }
            }
        }
        elseif ($Path -match '\.tar\.gz$') {
            $tar = [System.Formats.Tar.TarReader]::new([IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionMode]::Decompress))
            while ($null -ne ($entry = $tar.GetNextEntry())) {
                if ($entry.EntryType -eq 'Directory') { continue }
                $buffer = [IO.MemoryStream]::new()
                if ($entry.DataStream) { $entry.DataStream.CopyTo($buffer) }
                [pscustomobject]@{ Name = $entry.Name -creplace '^\./'; Bytes = $buffer.ToArray() }
            }
        }
        else { throw "No package or archive: $Path" }
    }
    finally { $file.Dispose() }
}

# Expected: the name of every entry, no more and no less. CopyOf: entries that are unchanged copies of a repository file.
function Assert-DistributionContent {
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)][object[]] $Entries,
        [Parameter(Mandatory)][string[]] $Expected, [hashtable] $CopyOf = @{})

    # The folder names of the checkout and of the user, with either separator; a short one (/root) would match by chance.
    $forms = { param($folder) if ($folder.Length -ge 8) { @($folder, $folder.Replace('\', '/'), $folder.Replace('\', '\\')) | Sort-Object -Unique } }
    $checkout = @(& $forms ([IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))))
    $userProfile = @(& $forms ([Environment]::GetFolderPath('UserProfile')))
    $missing = [Collections.Generic.HashSet[string]]::new($Expected)
    $problems = @(
        foreach ($entry in $Entries) {
            $name = $entry.Name
            if (-not $missing.Remove($name)) { "$name is not expected, or is there twice" }
            # A sample of the repository may be a font; that it is this one is checked below.
            $sample = $CopyOf.ContainsKey($name) -and $CopyOf[$name] -cin $script:RepositoryBinaries
            if (-not $sample -and ($name -match "$script:FontPattern|$script:ArchivePattern" -or (Test-FontData $entry.Bytes))) { "$name is a font, ROM or archive" }
            if ($CopyOf.ContainsKey($name) -and -not (Test-RepositoryCopy $entry.Bytes $CopyOf[$name])) { "$name differs from $($CopyOf[$name])" }
            Get-FormatProblems $name $entry.Bytes
            # The profile of a GitHub runner (/home/runner) is also in native libraries that others built on one.
            $own = $name -match '(^|/)(TSharpVision|sv(rc|hc|res|td|fd)\.)[^/]*$'
            $paths = $checkout + @(if ($own -or $name -notmatch '\.(dll|exe|so|dylib|a)(\.[0-9.]+)?$') { $userProfile })
            $latin = [Text.Encoding]::Latin1.GetString($entry.Bytes)
            foreach ($folder in $paths) {
                $wide = [Text.Encoding]::Latin1.GetString([Text.Encoding]::Unicode.GetBytes($folder))
                if ($latin.Contains($folder, [StringComparison]::OrdinalIgnoreCase) -or $latin.Contains($wide, [StringComparison]::OrdinalIgnoreCase)) {
                    "$name contains a path of this machine"
                    break
                }
            }
        }
        foreach ($name in $missing) { "$name is missing" })
    if ($problems.Count) { throw "$Path must not be distributed:`n  $($problems -join "`n  ")" }
    Write-Host "Content is as expected: $([IO.Path]::GetFileName($Path)), $($Entries.Count) files"
}

# The self-contained TVDemo: the assemblies and native libraries that its own deps.json names, .NET included, and the files
# listed here. What deps.json names comes from the projects and packages of the build and is not looked at again.
function Assert-TVDemoArchive([string] $Path) {
    $app = 'TSharpVision.Samples.TVDemo'
    $entries = @(Read-DistributionEntries $Path)
    $depsFile = @($entries | Where-Object Name -ceq "$app.deps.json")
    if ($depsFile.Count -ne 1) { throw "$Path has no $app.deps.json." }
    $deps = [Text.Encoding]::UTF8.GetString($depsFile[0].Bytes) | ConvertFrom-Json -AsHashtable
    $copies = @{
        "$app.cfg" = "samples/$app/$app.cfg"
        'Help/tvdemo.hlp' = "samples/$app/Help/tvdemo.hlp"
        'Help/tvdemo.txt' = "samples/$app/Help/tvdemo.txt"
        'LICENSE' = 'LICENSE'
        'THIRD-PARTY-NOTICES.md' = 'resources/licences/THIRD-PARTY-NOTICES.md'
        'NATIVE-NOTICES.md' = 'resources/licences/NATIVE-NOTICES.md'
        'BORLAND-TURBO-VISION-NOTICE.md' = 'resources/licences/BORLAND-TURBO-VISION-NOTICE.md'
    }
    $expected = @(
        $copies.Keys
        "$app.deps.json", "$app.runtimeconfig.json", "$app.pdb", 'README.txt', ($Path -like '*.zip' ? "$app.exe" : $app)
        $target = $deps.targets[$deps.runtimeTarget.name]
        foreach ($library in $target.Keys) {
            foreach ($kind in 'runtime', 'native') {
                if ($target[$library][$kind]) { $target[$library][$kind].Keys | ForEach-Object { $_.Split('/')[-1] } }
            }
            $resources = $target[$library]['resources']
            if ($resources) { $resources.Keys | ForEach-Object { "$($resources[$_].locale)/$($_.Split('/')[-1])" } }
            $name = $library.Split('/')[0]
            if ($deps.libraries[$library].type -eq 'project' -and $name -cne $app) { "$name.pdb", "$name.xml" }
        })
    Assert-DistributionContent -Path $Path -Entries $entries -Expected $expected -CopyOf $copies
}

# The files of the repository, committed or about to be: the two files of themes/, no theme outside the fixtures, no font or
# archive but the listed ones.
function Assert-RepositoryContent {
    $root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    $files = @(git -C $root -c core.quotepath=off ls-files --cached --others --exclude-standard)
    if ($LASTEXITCODE -ne 0 -or $files.Count -eq 0) { throw 'git ls-files failed.' }
    $problems = @(foreach ($file in $files | Sort-Object -Unique) {
        $path = Join-Path $root $file
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }     # deleted, not yet committed
        if ($file -match '^themes/' -and $file -cnotin 'themes/README.md', 'themes/theme.schema.json') { "$file is an optional theme" }
        if ($file -match '(^|[/.])theme\.json$' -and $file -notmatch '^tests/Fixtures/(Themes|ThemeCatalog)/[a-z-]*fixture') { "$file is a theme, but no test fixture" }
        if ($file -cnotin $script:RepositoryBinaries -and ($file -match "$script:FontPattern|$script:ArchivePattern" -or (Test-FontData @(Get-Content -LiteralPath $path -AsByteStream -TotalCount 4)))) {
            "$file is a font, ROM or archive that is not in the list of this script"
        }
    })
    if ($problems.Count) { throw "The repository has files that must not be in it:`n  $($problems -join "`n  ")" }
    Write-Host "Repository content is clean: $($files.Count) files"
}
