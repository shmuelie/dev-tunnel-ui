<#
.SYNOPSIS
    Build MSIX package(s) and optional .msixbundle for DevTunnel UI.
.DESCRIPTION
    Locates Visual Studio MSBuild via vswhere.exe, builds DevTunnelUi.App as a single-project
    MSIX for x64, arm64, or both, optionally bundles them with makeappx.exe, and optionally
    registers the Release loose layout for local development.
.PARAMETER Configuration
    Build configuration (Release or Debug). Defaults to Release.
.PARAMETER Platform
    Target architecture: x64, arm64, or both. Defaults to x64.
.PARAMETER Bundle
    Combine built per-architecture .msix packages into DevTunnelUi.msixbundle.
.PARAMETER OutputDirectory
    Destination directory for artifacts. Defaults to .\out.
.PARAMETER Register
    Register the built loose layout AppxManifest.xml for the current host architecture.
.EXAMPLE
    .\packaging\Build-Msix.ps1 -Platform both -Bundle
.EXAMPLE
    .\packaging\Build-Msix.ps1 -Platform x64 -Register
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [ValidateSet('x64', 'arm64', 'both')]
    [string]$Platform = 'x64',

    [switch]$Bundle,

    [string]$OutputDirectory,

    [string]$RestoreSources,

    [switch]$Register
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
$appProject = Join-Path $repoRoot 'src\DevTunnelUi.App\DevTunnelUi.App.csproj'
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot 'out'
}

function Resolve-VsMsBuild {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path $vswhere)) {
        throw "vswhere.exe not found at '$vswhere'. Install Visual Studio with MSBuild and the Windows App SDK workload."
    }

    $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\amd64\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) {
        $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    }

    if (-not $msbuild -or -not (Test-Path $msbuild)) {
        throw 'Visual Studio MSBuild was not found via vswhere.exe.'
    }

    return $msbuild
}

function Resolve-SdkTool([string]$ToolName) {
    $kitsBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (-not (Test-Path $kitsBin)) {
        throw "Windows 10/11 SDK not found under '$kitsBin'."
    }

    $versions = Get-ChildItem $kitsBin -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending

    foreach ($v in $versions) {
        $candidate = Join-Path $v.FullName "x64\$ToolName"
        if (Test-Path $candidate) {
            return $candidate
        }
    }

    throw "Tool '$ToolName' not found in installed Windows SDK versions under '$kitsBin'."
}

$msbuild = Resolve-VsMsBuild
$arches = if ($Platform -eq 'both') { @('x64', 'arm64') } else { @($Platform) }
$msixOutRoot = Join-Path $OutputDirectory 'msix'
New-Item -ItemType Directory -Path $msixOutRoot -Force | Out-Null

$builtPackages = @()

foreach ($arch in $arches) {
    Write-Host "== Building DevTunnelUi ($Configuration|$arch) ==" -ForegroundColor Cyan
    $archPkgDir = (Join-Path $msixOutRoot $arch) + '\'
    New-Item -ItemType Directory -Path $archPkgDir -Force | Out-Null

    $msbuildArgs = @(
        $appProject,
        '/restore',
        "/p:Configuration=$Configuration",
        "/p:Platform=$arch",
        "/p:RuntimeIdentifier=win-$arch",
        "/p:RuntimeIdentifiers=win-$arch",
        '/p:GenerateAppxPackageOnBuild=true',
        '/p:EnableMsixTooling=true',
        '/p:AppxBundle=Never',
        '/p:AppxPackageSigningEnabled=false',
        "/p:AppxPackageDir=$archPkgDir",
        '/p:RestoreIgnoreFailedSources=true',
        '/v:minimal'
    )
    if ($RestoreSources) {
        $msbuildArgs += "/p:RestoreSources=$RestoreSources"
    }

    & $msbuild @msbuildArgs

    if ($LASTEXITCODE -ne 0) {
        throw "MSBuild failed for $Configuration|$arch with exit code $LASTEXITCODE."
    }

    $msix = Get-ChildItem $archPkgDir -Recurse -Filter '*.msix' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $msix) {
        throw "No .msix artifact found under '$archPkgDir'."
    }

    $destMsix = Join-Path $msixOutRoot "DevTunnelUi_$arch.msix"
    Copy-Item -LiteralPath $msix.FullName -Destination $destMsix -Force
    Write-Host "  -> $destMsix"
    $builtPackages += $destMsix
}

if ($Bundle) {
    $makeappx = Resolve-SdkTool 'makeappx.exe'
    $staging = Join-Path ([System.IO.Path]::GetTempPath()) "devtunnelui-bundle-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $staging -Force | Out-Null
    try {
        foreach ($pkg in $builtPackages) {
            # Use .appx payload extension so makeappx bundle accepts TargetPlatformMinVersion 10.0.19041.0.
            $appxName = [System.IO.Path]::ChangeExtension([System.IO.Path]::GetFileName($pkg), '.appx')
            Copy-Item -LiteralPath $pkg -Destination (Join-Path $staging $appxName) -Force
        }

        $bundlePath = Join-Path $OutputDirectory 'DevTunnelUi.msixbundle'
        & $makeappx bundle /d $staging /p $bundlePath /o
        if ($LASTEXITCODE -ne 0) {
            throw "makeappx bundle failed with exit code $LASTEXITCODE."
        }

        Write-Host "Bundle created: $bundlePath" -ForegroundColor Green
    }
    finally {
        Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($Register) {
    $hostArch = if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq [System.Runtime.InteropServices.Architecture]::Arm64) { 'arm64' } else { 'x64' }
    $manifest = Get-ChildItem (Join-Path $repoRoot "src\DevTunnelUi.App\bin\$hostArch\$Configuration") -Recurse -Filter 'AppxManifest.xml' |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 -ExpandProperty FullName
    if (-not $manifest) {
        throw "Could not find built AppxManifest.xml for $hostArch|$Configuration."
    }

    Write-Host "Registering loose layout: $manifest" -ForegroundColor Cyan
    Add-AppxPackage -Register $manifest -ForceApplicationShutdown
    Get-AppxPackage -Name 'Shmuelie.DevTunnelUi' | Format-List PackageFullName, InstallLocation, IsDevelopmentMode, Status
}
