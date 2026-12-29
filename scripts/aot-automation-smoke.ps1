<#
.SYNOPSIS
Runs an independent consumer of TSharpVision.Automation as Native AOT and under the JIT, built from the projects of this
repository and from freshly packed NuGet packages, and compares what happened.

.DESCRIPTION
tests/AotProbes/AutomationProbe is an ordinary application on the driver without a screen, with its ordinary event loop. A
scenario on another thread uses it through the public automation API only and checks the state of the application itself.
This script

1. publishes the same sources as project-aot, project-jit, package-aot and package-jit (see -Form). For the package form it
   packs TSharpVision, TSharpVision.TableView and TSharpVision.HexView into a local feed, copies the sources and
   tests/PackageConsumers/AutomationConsumer to a temporary folder outside the repository and restores there into an empty
   package folder. The restored packages must be those of the feed (SHA-512), and the packages' buildTransitive targets must
   be the ones that are used;
2. fails on every warning, trim and AOT warnings above all; the projects suppress TSVAUTO001, the opt-in, and nothing else;
3. checks that each program is what it is called: a native image without managed files, or a managed program;
4. runs every program, the AOT ones -Repeat times, and requires all transcripts to be identical;
5. makes things go wrong on purpose and requires that each is noticed with the right exit code.

Nothing is sent to a package server. Needs no desktop and no GPU; Native AOT needs the linker of the system.
Written for Windows, Linux and macOS; summary.txt says where it was executed.

.PARAMETER OutputDirectory
Where programs, packages, logs and transcripts go. Defaults to artifacts/aot-smoke/automation. It is replaced.

.PARAMETER Form
Project, Package or both (default). Both restore the compiler and analyzers from nuget.org unless they are cached.

.PARAMETER Repeat
How often each AOT program runs. Default 10.

.PARAMETER RuntimeIdentifier
The runtime identifier to publish for. Only that of this system, the default, is accepted: the programs are run.

.PARAMETER Framework
The framework of the application: net10.0 (default) or net11.0. The packages and libraries are net10.0 in both cases.
net11.0 needs the .NET 11 SDK; the .NET 10 runtime must be there as well, for the tools that the build runs.

.PARAMETER InjectFailure
For trying out the script itself: the main runs are made to fail this way, so the script has to fail.

.EXAMPLE
pwsh ./scripts/aot-automation-smoke.ps1 -Form Project
#>
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [ValidateSet('Project', 'Package')]
    [string[]] $Form = @('Project', 'Package'),
    [ValidateRange(1, 1000)]
    [int] $Repeat = 10,
    [string] $RuntimeIdentifier,
    [ValidateSet('net10.0', 'net11.0')]
    [string] $Framework = 'net10.0',
    [ValidateSet('model', 'provider', 'leak', 'unsettled', 'hang')]
    [string] $InjectFailure
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'platform.ps1')
if (-not $RuntimeIdentifier) { $RuntimeIdentifier = Get-LocalRuntimeIdentifier }
Assert-LocalRuntimeIdentifier $RuntimeIdentifier
Initialize-DotnetRoot

$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/aot-smoke/automation' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$probe = Join-Path $root 'tests/AotProbes/AutomationProbe'
$consumer = Join-Path $root 'tests/PackageConsumers/AutomationConsumer/AutomationConsumer.csproj'
$name = 'TSharpVision.AutomationProbe'
$exeName = Get-ExecutableName $name
$packages = [ordered]@{
    'TSharpVision' = 'src/TSharpVision'; 'TSharpVision.TableView' = 'extensions/TSharpVision.TableView'; 'TSharpVision.HexView' = 'extensions/TSharpVision.HexView'
}
$summary = [Collections.Generic.List[string]]::new()
$problems = [Collections.Generic.List[string]]::new()
function Add-Summary([string] $Line) { $summary.Add($Line); Write-Host $Line }

# Everything of this repository that decides what the programs do. Paths and contents count, times do not.
function Get-SourceFingerprint {
    return Get-TreeFingerprint $root @('src/TSharpVision', 'extensions/TSharpVision.TableView', 'extensions/TSharpVision.HexView', 'resources/localization',
        'tests/AotProbes/AutomationProbe', 'tests/PackageConsumers/AutomationConsumer') @('.', 'src', 'extensions', 'tests', 'tests/AotProbes') `
        @('scripts/aot-automation-smoke.ps1', 'scripts/platform.ps1')
}

# Starts a program with its output in a log. An argument with a space is quoted.
function Start-Logged([string] $File, [string[]] $Arguments, [string] $Log, [string] $Directory = $root) {
    $quoted = @($Arguments | ForEach-Object { $_ -match '\s' ? "`"$_`"" : $_ })
    $process = Start-Process -FilePath $File -ArgumentList $quoted -WorkingDirectory $Directory -PassThru -NoNewWindow `
        -RedirectStandardOutput $Log -RedirectStandardError "$Log.err"
    $null = $process.Handle # keeps the exit code readable
    return [pscustomobject]@{ Process = $process; Log = $Log; Command = "$([IO.Path]::GetFileNameWithoutExtension($File)) $($quoted -join ' ')"; Exit = $null }
}

# Waits, with a limit that does not depend on the program's own; returns the exit code, or 'timeout' after ending the program.
function Wait-Logged($Run, [int] $Seconds) {
    if ($Run.Process.WaitForExit($Seconds * 1000)) {
        $Run.Process.WaitForExit()
        $Run.Exit = $Run.Process.ExitCode
    }
    else {
        $Run.Process.Kill($true)
        $Run.Process.WaitForExit()
        $Run.Exit = 'timeout'
    }
    $extra = @(Get-Content -LiteralPath "$($Run.Log).err") + "exit code $($Run.Exit)"
    Add-Content -LiteralPath $Run.Log $extra
    Remove-Item -LiteralPath "$($Run.Log).err"
    return $Run.Exit
}

# Waits for a dotnet command. Every warning is a failure.
function Complete-Dotnet($Run, [string] $What) {
    $exit = $null -ne $Run.Exit ? $Run.Exit : (Wait-Logged $Run 1200)
    $lines = @(Get-Content -LiteralPath $Run.Log)
    $bad = @($lines | Where-Object { $_ -match '\b(warning|error) [A-Z]+\d+|(AOT|Trim) analysis (warning|error)' } | Sort-Object -Unique)
    if ($exit -ne 0 -or $bad.Count -gt 0) {
        $bad | Select-Object -First 20 | ForEach-Object { Write-Host $_ }
        if ($bad.Count -eq 0) { $lines | Select-Object -Last 20 | ForEach-Object { Write-Host $_ } }
        throw "$What failed: exit code $exit, $($bad.Count) warning(s) or error(s) (log: $($Run.Log))."
    }
}

function Start-Dotnet([string] $LogName, [string[]] $Arguments, [string] $Directory = $root) {
    $run = Start-Logged 'dotnet' $Arguments (Join-Path $OutputDirectory "logs/$LogName.log") $Directory
    Write-Host $run.Command
    return $run
}

function Get-Sha512([string] $Path) {
    return [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($Path)))
}

# A native image was compiled by the Native AOT compiler, has no managed file beside it, does not start a runtime from elsewhere
# (hostfxr) and carries the export for debuggers, whose name depends on the version of .NET. The program says besides what it runs
# on, and that is compared as well.
function Assert-Kind([string] $Label, [string] $Folder) {
    $exe = Join-Path $Folder $exeName
    $managed = @(Get-ChildItem -LiteralPath $Folder -Recurse -File | Where-Object { $_.Name -match '\.(dll|runtimeconfig\.json|deps\.json)$' })
    $text = [Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes($exe))
    $export = $Framework -eq 'net10.0' ? 'DotNetRuntimeDebugHeader' : 'DotNetRuntimeContractDescriptor'
    $native = $text.Contains($export) -and -not $text.Contains('hostfxr')
    if ($Label -like '*-aot') {
        if ($managed.Count -gt 0) { throw "$Label has managed files: $($managed.Name -join ', ')." }
        if (-not $native) { throw "$Label`: $exeName is not a Native AOT image." }
        if (-not (Select-String -Quiet -LiteralPath (Join-Path $OutputDirectory "logs/publish-$Label.log") -Pattern 'Generating native code')) { throw "$Label was not compiled to native code." }
    }
    elseif ($native -or 'TSharpVision.dll' -notin $managed.Name) { throw "$Label is not a managed program." }
    if ($Label -like '*-jit') {
        # Nobody made the consumer a friend: the libraries do not even know its name.
        foreach ($id in $packages.Keys) {
            if ([Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes((Join-Path $Folder "$id.dll"))).Contains($name)) { throw "$id.dll names $name." }
        }
    }
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash.ToLowerInvariant()
    Add-Summary "$Label`: $exeName $((Get-Item $exe).Length) bytes sha256 $hash, $($native ? 'Native AOT image' : 'managed program'), $($managed.Count) managed files"
}

function Get-PublishArguments([string] $Project, [string] $Label) {
    $arguments = @('publish', $Project, '-c', 'Release', '-r', $RuntimeIdentifier, '-o', (Join-Path $OutputDirectory $Label), "-p:ProbeSource=$source", (Get-FrameworkArgument $Framework))
    if ($Label -like '*-jit') { $arguments += @('-p:PublishAot=false', '--self-contained', 'false') }
    return $arguments
}

Initialize-NativeToolchain

if (Test-Path $OutputDirectory) { Remove-Item -Recurse -Force $OutputDirectory }
foreach ($folder in 'logs', 'runs', 'transcripts') { New-Item -ItemType Directory -Force (Join-Path $OutputDirectory $folder) | Out-Null }
$source = Get-SourceFingerprint
$work = "$OutputDirectory-build"     # always new: a compiler that is skipped as up to date reports no warning
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
$restore = New-RestoreArgument $work
$outside = Join-Path ([IO.Path]::GetTempPath()) ('tsharpvision-automation-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$savedPackages = $env:NUGET_PACKAGES
$savedNoWarn = $env:NoWarn
Add-Summary (Get-PlatformLine)
Add-Summary "source $source, SDK $(& dotnet --version), $RuntimeIdentifier, $Framework"

$labels = [Collections.Generic.List[string]]::new()
try {
    # No warning is hidden: MSBuild would take NoWarn from the environment as well.
    $env:NoWarn = $null
    foreach ($file in @(Get-ChildItem (Join-Path $probe '*.cs')) + @(Get-Item (Join-Path $probe 'AutomationProbe.csproj'), $consumer)) {
        $hidden = @(Get-Content -LiteralPath $file | Where-Object {
                $_ -match 'SuppressMessage|#pragma\s+warning|SuppressTrimAnalysisWarnings|SuppressAotAnalysisWarnings|WarningsNotAsErrors|NoWarn' -and
                $_.Trim() -ne '<NoWarn>$(NoWarn);TSVAUTO001</NoWarn>' })
        if ($hidden.Count -gt 0) { throw "$($file.Name) hides warnings: $($hidden -join ' ')" }
    }
    Add-Summary 'the consumer suppresses TSVAUTO001 and no other warning'
    Add-Summary (Get-RestoreLine (Join-Path $probe 'AutomationProbe.csproj') $restore)
    if ('Project' -in $Form) {
        $project = Join-Path $probe 'AutomationProbe.csproj'
        $runs = @(foreach ($label in 'project-aot', 'project-jit') {
                $labels.Add($label)
                Start-Dotnet "publish-$label" ((Get-PublishArguments $project $label) + @($restore, '--artifacts-path', "$work/$label"))
            })
        foreach ($run in $runs) { $null = Wait-Logged $run 1200 }     # all of them, before one is judged
        for ($i = 0; $i -lt $runs.Count; $i++) { Complete-Dotnet $runs[$i] "publish $($labels[$i])" }
    }

    if ('Package' -in $Form) {
        # 1. The packages as they would be released, from the present sources.
        $feed = Join-Path $OutputDirectory 'feed'
        foreach ($id in $packages.Keys) {
            Complete-Dotnet (Start-Dotnet "pack-$id" @('pack', (Join-Path $root "$($packages[$id])/$id.csproj"), '-c', 'Release', '-o', $feed, $restore, '--artifacts-path', "$work/pack")) "pack $id"
        }
        $version = @(Get-ChildItem $feed -Filter 'TSharpVision.TableView.*.nupkg')[0].Name -replace '^TSharpVision\.TableView\.(.+)\.nupkg$', '$1'
        foreach ($id in $packages.Keys) {
            $file = Join-Path $feed "$id.$version.nupkg"
            if (-not (Test-Path $file)) { throw "$feed has no $id $version." }
            Add-Summary "package $id $version $((Get-Item $file).Length) bytes sha256 $((Get-FileHash -Algorithm SHA256 $file).Hash.ToLowerInvariant())"
        }

        # 2. A folder that knows nothing of this repository.
        New-Item -ItemType Directory -Force $outside | Out-Null
        # Nor of its SDK: without this, the newest one of the computer would build the consumer.
        if (Test-Path (Join-Path $root 'global.json')) { Copy-Item (Join-Path $root 'global.json') $outside }
        '<Project />' | Set-Content (Join-Path $outside 'Directory.Build.props')
        '<Project />' | Set-Content (Join-Path $outside 'Directory.Build.targets')
        '<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>' | Set-Content (Join-Path $outside 'Directory.Packages.props')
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
"@ | Set-Content (Join-Path $outside 'nuget.config')
        $cache = Join-Path $OutputDirectory 'packages'
        $env:NUGET_PACKAGES = $cache       # empty: nothing that was restored earlier can be taken
        $runs = @(foreach ($label in 'package-aot', 'package-jit') {
                $labels.Add($label)
                $folder = Join-Path $outside $label
                New-Item -ItemType Directory $folder | Out-Null
                Copy-Item (Join-Path $probe '*.cs') $folder
                Copy-Item $consumer $folder
                Start-Dotnet "publish-$label" ((Get-PublishArguments (Join-Path $folder 'AutomationConsumer.csproj') $label) + "-p:TSharpVisionVersion=$version") $folder
            })
        foreach ($run in $runs) { $null = Wait-Logged $run 1200 }
        foreach ($run in $runs) { Complete-Dotnet $run "publish of the package consumer" }

        # 3. What it was really built from.
        foreach ($label in 'package-aot', 'package-jit') {
            $folder = Join-Path $outside $label
            foreach ($file in Get-ChildItem (Join-Path $probe '*.cs')) {
                if ((Get-FileHash $file).Hash -ne (Get-FileHash (Join-Path $folder $file.Name)).Hash) { throw "$label was built from another $($file.Name)." }
            }
            $assetsText = Get-Content -Raw (Join-Path $folder 'obj/project.assets.json')
            $inside = "$root$([IO.Path]::DirectorySeparatorChar)".Replace('\', '\\')      # as JSON writes it
            if ($assetsText.Contains("${inside}src") -or $assetsText.Contains("${inside}extensions")) { throw "$label refers to the sources of the repository." }
            $assets = $assetsText | ConvertFrom-Json -AsHashtable
            $foreign = @($assets['libraries'].Keys | Where-Object { $assets['libraries'][$_]['type'] -ne 'package' })
            if ($foreign.Count -gt 0) { throw "$label has references that are no packages: $($foreign -join ', ')." }
            foreach ($id in $packages.Keys) {
                $resolved = @($assets['libraries'].Keys | Where-Object { $_ -like "$id/*" })
                if ($resolved.Count -ne 1 -or $resolved[0] -ne "$id/$version") { throw "$label resolved $($resolved -join ', ') instead of $id/$version." }
                if ($assets['libraries']["$id/$version"]['sha512'] -ne (Get-Sha512 (Join-Path $feed "$id.$version.nupkg"))) { throw "$label did not take $id $version from the feed." }
            }
            if ((Split-Path (@($assets['packageFolders'].Keys)[0].TrimEnd('\', '/')) -Leaf) -ne 'packages') { throw "$label used another package folder." }
            if ($label -eq 'package-aot') { Add-Summary "packages resolved: $(@($assets['libraries'].Keys | Sort-Object) -join ', ')" }
        }
        # The managed files that run are those inside the packages.
        foreach ($id in $packages.Keys) {
            $inside = Join-Path $cache "$($id.ToLowerInvariant())/$version/lib/net10.0/$id.dll"
            if ((Get-FileHash $inside).Hash -ne (Get-FileHash (Join-Path $OutputDirectory "package-jit/$id.dll")).Hash) { throw "package-jit runs another $id.dll than the package has." }
        }

        # 4. The targets of the package, not a copy, switch the discovery of drivers off.
        $csproj = Join-Path $outside 'package-aot/AutomationConsumer.csproj'
        $preprocessed = Join-Path $OutputDirectory 'logs/preprocessed.xml'
        Complete-Dotnet (Start-Dotnet 'preprocess' @('msbuild', $csproj, "-pp:$preprocessed", (Get-FrameworkArgument $Framework), "-p:TSharpVisionVersion=$version", "-p:RuntimeIdentifier=$RuntimeIdentifier") (Split-Path $csproj)) 'preprocess'
        $targets = [regex]::Matches((Get-Content -Raw $preprocessed), '(?im)^.*[\\/]buildTransitive[\\/]TSharpVision\.targets\s*$') | ForEach-Object { $_.Value.Trim() } | Sort-Object -Unique
        $wanted = [IO.Path]::GetFullPath((Join-Path $cache "tsharpvision/$version/buildTransitive/TSharpVision.targets"))
        if (@($targets).Count -ne 1 -or [IO.Path]::GetFullPath(@($targets)[0]) -ne $wanted) { throw "The consumer imports $($targets -join ', ') instead of $wanted." }
        Remove-Item $preprocessed
        $option = & dotnet msbuild $csproj -getItem:RuntimeHostConfigurationOption (Get-FrameworkArgument $Framework) "-p:TSharpVisionVersion=$version" "-p:RuntimeIdentifier=$RuntimeIdentifier" | ConvertFrom-Json
        $switch = @($option.Items.RuntimeHostConfigurationOption | Where-Object { $_.Identity -eq 'TSharpVision.Drivers.ScreenDriverFactory.IsDiscoverySupported' })
        if ($switch.Count -ne 1 -or $switch[0].Value -ne 'false' -or $switch[0].Trim -ne 'true') { throw 'The discovery of drivers is not switched off for Native AOT.' }
        Add-Summary 'buildTransitive/TSharpVision.targets comes from the package; driver discovery is off'

        # 5. What is internal cannot be used by such a consumer.
        $folder = Join-Path $outside 'internal'
        New-Item -ItemType Directory $folder | Out-Null
        Copy-Item $consumer $folder
        'object o = typeof(TSharpVision.Automation.AutomationEvidence); System.Console.WriteLine(o);' | Set-Content (Join-Path $folder 'Program.cs')
        $run = Start-Dotnet 'internal-type' @('build', (Join-Path $folder 'AutomationConsumer.csproj'), "-p:TSharpVisionVersion=$version", (Get-FrameworkArgument $Framework), '-p:PublishAot=false') $folder
        $exit = Wait-Logged $run 600
        if ($exit -eq 0 -or -not (Select-String -LiteralPath $run.Log -Pattern 'error CS0122' -Quiet)) { throw "An internal type was not refused (log: $($run.Log))." }
        Add-Summary 'an internal type of TSharpVision is refused by the compiler (CS0122)'
    }
}
finally {
    $env:NUGET_PACKAGES = $savedPackages
    $env:NoWarn = $savedNoWarn
    $summary | Set-Content (Join-Path $OutputDirectory 'summary.txt')     # what is known, also when it failed
    Remove-Item -Recurse -Force $work, $outside, (Join-Path $OutputDirectory 'packages') -ErrorAction SilentlyContinue
}
if ((Get-SourceFingerprint) -ne $source) { throw 'The sources changed while the programs were built; start again.' }

foreach ($label in $labels) { Assert-Kind $label (Join-Path $OutputDirectory $label) }

function Start-Probe([string] $Label, [string] $RunName, [string[]] $Arguments) {
    $transcript = Join-Path $OutputDirectory "transcripts/$RunName.txt"
    return Start-Logged (Join-Path $OutputDirectory "$Label/$exeName") ($Arguments + @('--out', $transcript)) (Join-Path $OutputDirectory "runs/$RunName.log") $OutputDirectory
}

# --- every program, the AOT ones again and again

$plan = @(foreach ($label in $labels) {
        $times = $label -like '*-aot' ? $Repeat : 1
        for ($i = 1; $i -le $times; $i++) { [pscustomobject]@{ Label = $label; Name = "$label-$('{0:d2}' -f $i)" } }
    })
$reference = $null
$counts = @{}
for ($at = 0; $at -lt $plan.Count; $at += 4) {
    $batch = @($plan[$at..([Math]::Min($at + 3, $plan.Count - 1))])
    $runs = @(foreach ($one in $batch) {
            $arguments = @('--expect-runtime', ($one.Label -split '-')[1])
            if ($InjectFailure) { $arguments += @('--inject-failure', $InjectFailure) }
            Start-Probe $one.Label $one.Name $arguments
        })
    for ($i = 0; $i -lt $runs.Count; $i++) {
        $exit = Wait-Logged $runs[$i] 150
        $one = $batch[$i]
        $log = @(Get-Content -LiteralPath $runs[$i].Log)
        $kind = ($one.Label -split '-')[1]
        $file = Join-Path $OutputDirectory "transcripts/$($one.Name).txt"
        if ($log[0] -ne "runtime=$kind source=$source") { $problems.Add("$($one.Name) says of itself: $($log[0])"); continue }
        if ($exit -ne 0) {
            $log | Where-Object { $_ -match 'FAIL|WATCHDOG|exit code' } | Select-Object -First 20 | ForEach-Object { Write-Host "  $_" }
            $problems.Add("$($one.Name): exit code $exit (log: $($runs[$i].Log))")
            continue
        }
        $text = [IO.File]::ReadAllText($file)
        if ($null -eq $reference) { $reference = $text; $referenceName = $one.Name; Write-Host "$($one.Name): $(@($text -split "`n")[-2])" }
        elseif ($text -cne $reference) {
            Compare-Object ($reference -split "`n") ($text -split "`n") | Select-Object -First 10 | ForEach-Object { Write-Host "  $($_.SideIndicator) $($_.InputObject)" }
            $problems.Add("$($one.Name): its transcript differs from that of $referenceName")
            continue
        }
        $counts[$one.Label] = 1 + $counts[$one.Label]
        if ($counts[$one.Label] -eq 1) { Add-Summary (Assert-Framework $Framework $log $one.Label) }
    }
}
foreach ($label in $labels) { Add-Summary "$label`: $([int]$counts[$label]) run(s) passed with the same transcript" }
if ($reference) {
    $verdict = @($reference -split "`n")[-2]
    if ($verdict -notmatch '^[1-9]\d* passed, 0 failed, 0 leaked$') { $problems.Add("the transcript ends with '$verdict'") }
    Add-Summary "transcript: $(@($reference -split "`n").Count - 1) lines, $verdict, sha256 $([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($reference))).ToLowerInvariant())"
}

# --- what goes wrong is noticed

if (-not $InjectFailure) {
    # Failed checks and exit code of each, and a text that says it was this failure and no other.
    $faults = [ordered]@{
        model     = @(1, 1, 'the order was changed: expected Nobody, was Miller')
        provider  = @(1, 1, 'the scenario comes to its end: NotSupportedException, the provider failed')
        leak      = @(1, 1, 'a line held a protected text and is withheld')
        unsettled = @(1, 1, 'the scenario comes to its end: ScenarioException, settling took too long')
        hang      = @(5, 0, 'WATCHDOG  no progress')
    }
    $label = @($labels | Where-Object { $_ -like '*-aot' })[-1]
    $runs = @(foreach ($fault in $faults.Keys) { Start-Probe $label "inject-$fault" @('--inject-failure', $fault) })
    $i = 0
    foreach ($fault in $faults.Keys) {
        $exit = Wait-Logged $runs[$i] 150
        $log = @(Get-Content -LiteralPath $runs[$i].Log)
        $failed = @($log | Where-Object { $_ -match '^\s*FAIL' }).Count
        $told = @($log | Where-Object { $_.Contains($faults[$fault][2]) }).Count -gt 0
        $right = $exit -eq $faults[$fault][0] -and $failed -eq $faults[$fault][1] -and $told
        Add-Summary "injected ${fault}: exit code $exit, $failed failed check(s), named $told"
        if (-not $right) { $problems.Add("injected $fault was not noticed as it should be (log: $($runs[$i].Log))") }
        $i++
    }
    $exit = Wait-Logged (Start-Probe $label 'inject-runtime' @('--expect-runtime', 'jit')) 60
    Add-Summary "the AOT program taken for a JIT one: exit code $exit"
    if ($exit -ne 1) { $problems.Add('the wrong runtime was not noticed') }
}

$summary | Set-Content (Join-Path $OutputDirectory 'summary.txt')
if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host "PROBLEM: $_" }
    throw "Automation consumer smoke failed with $($problems.Count) problem(s)."
}
Write-Host "Automation consumer smoke passed: $($labels -join ', ')."
$global:LASTEXITCODE = 0
