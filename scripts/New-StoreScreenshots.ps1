<#
.SYNOPSIS
    Builds DevTunnelUi.App in Debug mode and captures authentic 1920x1080 live
    WinUI 3 desktop screenshots under store/screenshots/.

.DESCRIPTION
    Compiles src/DevTunnelUi.App in Debug x64 (unpackaged) and launches it with
    --capture-screenshots so the real WinUI 3 application renders each core
    page with offline non-PII demo data and captures exact 1920x1080 PNG frames
    without any synthetic marketing headers, taglines, or pill badges:
      - 01-tunnels.png          (Tunnels dashboard, ports, ACL rules)
      - 02-active-sessions.png  (Active Host and Client tunnel sessions)
      - 03-ssh-host.png         (SSH workspace: This Machine user-mode sshd host)
      - 04-ssh-remote.png       (SSH workspace: Remote Hosts ~/.ssh/config editor)
      - 05-account.png          (Account sign-in & DPAPI token cache)
      - 06-diagnostics.png      (Quotas, clusters, and live SDK trace logs)
      - 07-settings.png         (Appearance, system tray, StartupTask, SSH proxy)

    Works under both Windows PowerShell 5.1 and PowerShell 7.

.PARAMETER RepoRoot
    Optional repository root path. Defaults to the parent of scripts/.

.PARAMETER OutputDirectory
    Optional output directory for screenshots. Defaults to store/screenshots.

.PARAMETER SkipBuild
    Skip dotnet build and reuse the existing Debug x64 executable.

.EXAMPLE
    pwsh .\scripts\New-StoreScreenshots.ps1
#>
[CmdletBinding()]
param(
    [string] $RepoRoot,
    [string] $OutputDirectory,
    [switch] $SkipBuild
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $RepoRoot) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
$RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path

if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $RepoRoot 'store\screenshots'
}
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

$appProj = Join-Path $RepoRoot 'src\DevTunnelUi.App\DevTunnelUi.App.csproj'
if (-not (Test-Path -LiteralPath $appProj -PathType Leaf)) {
    throw "DevTunnelUi.App project not found at '$appProj'."
}

if (-not $SkipBuild) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) {
        throw "vswhere.exe not found at '$vswhere'. Visual Studio MSBuild is required to build the Debug MSIX layout."
    }
    $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\amd64\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) {
        throw 'Visual Studio MSBuild was not found via vswhere.exe.'
    }
    Write-Host 'Building DevTunnelUi.App (Debug, x64 MSIX layout) for live screenshot capture...' -ForegroundColor Cyan
    & $msbuild $appProj /t:Build /p:Configuration=Debug /p:Platform=x64 /p:GenerateAppxPackageOnBuild=false /nologo /v:minimal
    if ($LASTEXITCODE -ne 0) {
        throw "MSBuild failed with exit code $LASTEXITCODE."
    }
}

$manifestPath = Join-Path $RepoRoot 'src\DevTunnelUi.App\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\AppxManifest.xml'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    $found = Get-ChildItem -LiteralPath (Join-Path $RepoRoot 'src\DevTunnelUi.App\bin') -Filter 'AppxManifest.xml' -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -like '*Debug*' -and $_.FullName -like '*win-x64*' } |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1
    if ($found) {
        $manifestPath = $found.FullName
    }
}
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    throw 'Could not locate built Debug x64 AppxManifest.xml layout.'
}

Write-Host "Registering loose-file Debug MSIX layout '$manifestPath'..." -ForegroundColor Cyan
Get-AppxPackage -Name '56889Shmuelie.DevTunnelUI' -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
Add-AppxPackage -Register $manifestPath -DisableDevelopmentMode:$false

$pkg = Get-AppxPackage -Name '56889Shmuelie.DevTunnelUI' | Select-Object -First 1
if (-not $pkg) {
    throw 'Failed to resolve registered 56889Shmuelie.DevTunnelUI package.'
}
$aumid = "$($pkg.PackageFamilyName)!App"

if (-not ('DevTunnelUiAppxActivator' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class DevTunnelUiAppxActivator
{
    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        IntPtr ActivateApplication([In] string appUserModelId, [In] string arguments, [In] uint options, [Out] out uint processId);
    }

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager { }

    public static uint Launch(string aumid, string args)
    {
        var mgr = (IApplicationActivationManager)new ApplicationActivationManager();
        uint pid;
        mgr.ActivateApplication(aumid, args, 0, out pid);
        return pid;
    }
}
'@
}

Write-Host "Activating packaged DevTunnelUi.App ($aumid) for live screenshot capture..." -ForegroundColor Cyan
$appPid = [DevTunnelUiAppxActivator]::Launch($aumid, "--capture-screenshots `"$OutputDirectory`"")
$proc = Get-Process -Id $appPid -ErrorAction SilentlyContinue
if ($proc) {
    $finished = $proc.WaitForExit(120000)
    if (-not $finished) {
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        throw 'Live screenshot capture timed out after 120 seconds.'
    }
}

function Read-PngDimensions {
    param([Parameter(Mandatory)][string] $Path)
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -lt 24) {
        throw "PNG '$Path' is truncated."
    }
    $sig = @(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
    for ($i = 0; $i -lt 8; $i++) {
        if ($bytes[$i] -ne $sig[$i]) {
            throw "File '$Path' is not a valid PNG."
        }
    }
    $w = ([uint32]$bytes[16] -shl 24) -bor ([uint32]$bytes[17] -shl 16) -bor ([uint32]$bytes[18] -shl 8) -bor [uint32]$bytes[19]
    $h = ([uint32]$bytes[20] -shl 24) -bor ([uint32]$bytes[21] -shl 16) -bor ([uint32]$bytes[22] -shl 8) -bor [uint32]$bytes[23]
    return [pscustomobject]@{ Width = [int]$w; Height = [int]$h }
}

$expectedFiles = @(
    '01-tunnels.png',
    '02-active-sessions.png',
    '03-ssh-host.png',
    '04-ssh-remote.png',
    '05-account.png',
    '06-diagnostics.png',
    '07-settings.png'
)

foreach ($name in $expectedFiles) {
    $full = Join-Path $OutputDirectory $name
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        throw "Expected captured screenshot missing: '$full'."
    }
    $dims = Read-PngDimensions -Path $full
    if ($dims.Width -ne 1920 -or $dims.Height -ne 1080) {
        throw "Captured screenshot '$name' has dimensions $($dims.Width)x$($dims.Height), expected 1920x1080."
    }
    $sizeKb = [Math]::Round((Get-Item -LiteralPath $full).Length / 1024.0, 1)
    Write-Host "  [OK] $name (1920x1080, ${sizeKb} KB)" -ForegroundColor Green
}

Write-Host "Captured $($expectedFiles.Count) live WinUI 3 screenshot(s) in '$OutputDirectory'." -ForegroundColor Green
