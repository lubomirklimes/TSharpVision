# What the verification scripts of this folder need to know about the system they run on. Dot-sourced by them:
#   . (Join-Path $PSScriptRoot 'platform.ps1')
# Defines functions only. Windows, Linux and macOS; PowerShell 7.

# The runtime identifier of this system: win-x64, linux-arm64, linux-musl-x64, osx-arm64 ...
function Get-LocalRuntimeIdentifier {
    $system = $IsWindows ? 'win' : $IsMacOS ? 'osx' : 'linux'
    if ($IsLinux -and (Get-ChildItem /lib -Filter 'ld-musl-*' -ErrorAction SilentlyContinue)) { $system = 'linux-musl' }
    return "$system-$([Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant())"
}

# These scripts run what they publish. A program for another system could be published at most, and that verifies nothing.
function Assert-LocalRuntimeIdentifier([string] $RuntimeIdentifier) {
    $local = Get-LocalRuntimeIdentifier
    if ($RuntimeIdentifier -ne $local) { throw "This system is $local and cannot verify $RuntimeIdentifier. Run the script on such a system." }
}

# The frameworks that applications of these scripts are built for. The packages are net10.0 in both cases.
function Get-FrameworkArgument([string] $Framework) { return "-p:TSharpVisionTestFramework=$Framework" }

# A program built for a framework may run on another runtime. The program itself says what it runs on: framework=.NET 11.0.1
function Assert-Framework([string] $Framework, [string[]] $Output, [string] $What) {
    $said = @($Output | Where-Object { $_ -match '\bframework=(\.NET \S+)' } | ForEach-Object { $null = $_ -match '\bframework=(\.NET \S+)'; $Matches[1] } | Sort-Object -Unique)
    $wanted = '^\.NET ' + [regex]::Escape($Framework.Substring(3)) + '\.'
    if ($said.Count -ne 1 -or $said[0] -notmatch $wanted) { throw "$What was to run on $Framework but says: $($said.Count -gt 0 ? ($said -join ', ') : 'nothing')." }
    return "$What ran on $($said[0]) (built for $Framework)"
}

function Get-ExecutableName([string] $Name) { return $IsWindows ? "$Name.exe" : $Name }

# The GPU backends that SDL can have here.
function Get-LocalGpuBackends { return $IsWindows ? @('direct3d12', 'vulkan') : $IsMacOS ? @('metal') : @('vulkan') }

function Assert-LocalGpuBackends([string[]] $Backend) {
    $wrong = @($Backend | Where-Object { $_ -notin (Get-LocalGpuBackends) })
    if ($wrong.Count -gt 0) { throw "$($wrong -join ', ') does not exist on $(Get-LocalRuntimeIdentifier); possible: $((Get-LocalGpuBackends) -join ', ')." }
}

# Whether this is the system itself or one inside another, as far as the system tells: a virtual machine that hides itself is
# reported as native, and where Linux gives no answer (arm64 without systemd) that is said.
function Get-ExecutionEnvironment {
    $kinds = @()
    if ($IsLinux) {
        if ((Test-Path /.dockerenv) -or (Test-Path /run/.containerenv)) { $kinds += 'container' }
        if ((Get-Content -Raw /proc/version) -match 'microsoft') { $kinds += 'WSL' }
        elseif ((Get-Content -Raw /proc/cpuinfo) -match '(?m)^flags\s*:.*\bhypervisor\b') { $kinds += 'virtual machine' }
        elseif (Get-Command systemd-detect-virt -CommandType Application -ErrorAction SilentlyContinue) {
            $machine = "$(& systemd-detect-virt --vm)"
            if ($machine -ne 'none') { $kinds += $machine ? "virtual machine ($machine)" : 'virtualization not determined' }
        }
        elseif ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') { $kinds += 'virtualization not determined' }
    }
    elseif ($IsMacOS -and "$(& sysctl -n kern.hv_vmm_present 2>$null)" -eq '1') { $kinds += 'virtual machine' }
    elseif ($IsWindows -and "$(Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue | ForEach-Object Model)" -match 'Virtual|VMware|KVM|HVM') { $kinds += 'virtual machine' }
    return $kinds.Count -gt 0 ? ($kinds -join ' in ') : 'native'
}

# One line for a report: where something was really executed.
function Get-PlatformLine {
    $parts = @("platform $(Get-LocalRuntimeIdentifier)", (Get-ExecutionEnvironment))
    if ($IsLinux) {
        $name = @(Get-Content /etc/os-release | Where-Object { $_ -match '^PRETTY_NAME=' })[0] -replace '^PRETTY_NAME="?([^"]*)"?$', '$1'
        $parts += $name, "kernel $(& uname -r)"
        $libc = @(& ldd --version 2>&1)[0]
        if ("$libc" -match '(\d+\.\d+)\s*$') { $parts += "glibc $($Matches[1])" }
    }
    elseif ($IsMacOS) { $parts += "macOS $(& sw_vers -productVersion) ($(& sw_vers -buildVersion))" }
    else { $parts += "$([Runtime.InteropServices.RuntimeInformation]::OSDescription)".Trim() }
    return ($parts + "SDK $(& dotnet --version)" + "PowerShell $($PSVersionTable.PSVersion)") -join ', '
}

# Finds what the Native AOT compiler needs to link, or says what is missing before a long publish fails on it.
function Initialize-NativeToolchain {
    if ($IsWindows) {
        # The compiler finds MSVC with vswhere; a non-developer shell may not have it on PATH.
        $installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
        if ((Test-Path $installer) -and ($env:PATH -split ';') -notcontains $installer) { $env:PATH += ";$installer" }
        return
    }
    if (-not (Get-Command clang, gcc -CommandType Application -ErrorAction SilentlyContinue)) {
        throw ($IsMacOS ? 'Native AOT needs the Xcode command line tools (xcode-select --install).' : 'Native AOT needs clang or gcc, and the development files of zlib.')
    }
    if ($IsMacOS) {
        & xcrun --find ld *> $null     # a clang without the tools behind it only shows an installer
        if ($LASTEXITCODE -ne 0) { throw 'Native AOT needs the Xcode command line tools (xcode-select --install).' }
    }
}

# Writes a nuget.config that knows nuget.org and nothing else, and returns the argument that makes a restore use it. The
# sources of the user would decide otherwise: with a second one, central package management stops with NU1507.
function New-RestoreArgument([string] $Folder) {
    New-Item -ItemType Directory -Force $Folder | Out-Null
    $file = Join-Path $Folder 'nuget.config'
    '<configuration><packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>' | Set-Content $file
    return "-p:RestoreConfigFile=$file"
}

# One line for a report: what a restore of this project uses. Packages with known vulnerabilities have to be reported.
function Get-RestoreLine([string] $Project, [string[]] $Arguments) {
    $json = & dotnet msbuild $Project '-getProperty:NuGetAudit,NuGetAuditMode,NuGetAuditLevel' @Arguments
    if ($LASTEXITCODE -ne 0) { throw "The restore settings of $Project cannot be read: $json" }
    $of = ($json | ConvertFrom-Json).Properties
    if ($of.NuGetAudit -eq 'false') { throw "NuGetAudit is switched off for $Project." }
    $config = @($Arguments | Where-Object { $_ -like '-p:RestoreConfigFile=*' }) -replace '^-p:RestoreConfigFile=', ''
    return "restore: $($config ? 'nuget.org only (own nuget.config)' : 'nuget.config beside the project'), NuGetAudit $($of.NuGetAudit ? $of.NuGetAudit : 'default') mode $($of.NuGetAuditMode ? $of.NuGetAuditMode : 'default') level $($of.NuGetAuditLevel ? $of.NuGetAuditLevel : 'default')"
}

# A framework-dependent program looks for .NET in the usual places only; an SDK elsewhere (~/.dotnet) has to be named. A
# DOTNET_ROOT that is set stays, with one exception: Homebrew starts its pwsh through a script that puts its own .NET there,
# whatever the shell had. That one may lack the runtime that the dotnet of the PATH builds for.
function Initialize-DotnetRoot {
    if ($env:DOTNET_ROOT -and -not ($IsMacOS -and $env:DOTNET_ROOT -match '/opt/dotnet(@\d+)?/libexec/?$')) { return }
    if (@(& dotnet --list-sdks)[-1] -match '\[(.+)[\\/]sdk\]\s*$') { $env:DOTNET_ROOT = $Matches[1] }
}

# SHA-256 over the paths and contents of these files and folders (relative to Root) and of whatever MSBuild, NuGet and the
# SDK read in the folders of BuildFolder. Times do not count, nor do bin and obj. Local project settings (*.csproj.user,
# often git-ignored) do: MSBuild imports them. Lines end as they are in this working copy.
function Get-TreeFingerprint([string] $Root, [string[]] $Folder, [string[]] $BuildFolder, [string[]] $File) {
    $files = @(foreach ($one in $Folder) { Get-ChildItem -LiteralPath (Join-Path $Root $one) -Recurse -File -Force })
    $files += @($BuildFolder | ForEach-Object { Get-ChildItem -LiteralPath (Join-Path $Root $_) -File -Force } | Where-Object {
            $_.Name -match '^(.+\.(props|targets|rsp|globalconfig)|global\.json|nuget\.config|\.editorconfig|\.globalconfig)$' })
    $files += @($File | ForEach-Object { Get-Item -LiteralPath (Join-Path $Root $_) })
    $lines = [Collections.Generic.List[string]]::new()
    foreach ($one in $files) {
        $relative = [IO.Path]::GetRelativePath($Root, $one.FullName).Replace('\', '/')
        if ($relative -match '/(bin|obj)/') { continue }
        $lines.Add("$relative $((Get-FileHash -Algorithm SHA256 -LiteralPath $one.FullName).Hash)")
    }
    $lines.Sort([StringComparer]::Ordinal)
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($lines -join "`n"))).ToLowerInvariant()
}
