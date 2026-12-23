<#
.SYNOPSIS
    Build MSIX package(s), symbols (.appxsym), and optional .msixbundle for DevTunnel UI.
.DESCRIPTION
    Locates Visual Studio MSBuild and MSVC vcvarsall.bat via vswhere.exe, builds DevTunnelUi.App
    as a single-project MSIX for x64, arm64, or both (using Native AOT by default for Release
    builds), packages per-architecture .appxsym symbols from the publish PDB, optionally bundles
    the packages with makeappx.exe, and optionally registers the layout locally for development.
.PARAMETER Configuration
    Build configuration (Release or Debug). Defaults to Release.
.PARAMETER Platform
    Target architecture: x64, arm64, or both. Defaults to x64.
.PARAMETER NoAot
    Disable Native AOT and trimming (produces a managed self-contained Release build).
.PARAMETER Bundle
    Combine built per-architecture .msix packages into DevTunnelUi.msixbundle.
.PARAMETER OutputDirectory
    Destination directory for artifacts. Defaults to .\out.
.PARAMETER RestoreSources
    Optional override for MSBuild RestoreSources.
.PARAMETER Register
    Register the built layout for the current host architecture.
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

    [switch]$NoAot,

    [switch]$Bundle,

    [string]$OutputDirectory,

    [string]$RestoreSources,

    [switch]$Register
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
$appProject = Join-Path $repoRoot 'src\DevTunnelUi.App\DevTunnelUi.App.csproj'
$proxyProject = Join-Path $repoRoot 'src\DevTunnelUi.Proxy\DevTunnelUi.Proxy.csproj'
$dscProject = Join-Path $repoRoot 'src\DevTunnelUi.Dsc\DevTunnelUi.Dsc.csproj'
$sourceManifest = Join-Path $repoRoot 'src\DevTunnelUi.App\Package.appxmanifest'
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot 'out'
}

$useAot = ($Configuration -eq 'Release') -and (-not $NoAot)

function Resolve-VsToolchain {
    $vsInstallerDir = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    $vswhere = Join-Path $vsInstallerDir 'vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) {
        throw "vswhere.exe not found at '$vswhere'. Install Visual Studio with MSBuild and the Windows App SDK workload."
    }

    $installPath = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath | Select-Object -First 1
    if (-not $installPath -or -not (Test-Path -LiteralPath $installPath -PathType Container)) {
        throw 'Visual Studio installation with MSBuild was not found via vswhere.exe.'
    }

    $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\amd64\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) {
        $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    }

    if (-not $msbuild -or -not (Test-Path -LiteralPath $msbuild -PathType Leaf)) {
        throw 'Visual Studio MSBuild was not found via vswhere.exe.'
    }

    $vcvarsAll = Join-Path $installPath 'VC\Auxiliary\Build\vcvarsall.bat'
    return [pscustomobject]@{
        InstallerDir = $vsInstallerDir
        InstallPath  = $installPath
        MsBuild      = $msbuild
        VcVarsAll    = $vcvarsAll
    }
}

function Resolve-SdkTool([string]$ToolName) {
    $kitsBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (-not (Test-Path -LiteralPath $kitsBin -PathType Container)) {
        throw "Windows 10/11 SDK not found under '$kitsBin'."
    }

    $versions = Get-ChildItem -LiteralPath $kitsBin -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending

    foreach ($v in $versions) {
        $candidate = Join-Path $v.FullName "x64\$ToolName"
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }

    throw "Tool '$ToolName' not found in installed Windows SDK versions under '$kitsBin'."
}

function Invoke-VcVarsMsBuild {
    param(
        [Parameter(Mandatory)][pscustomobject]$Toolchain,
        [Parameter(Mandatory)][string]$VcArchitecture,
        [Parameter(Mandatory)][string[]]$MsBuildArguments
    )

    if (-not (Test-Path -LiteralPath $Toolchain.VcVarsAll -PathType Leaf)) {
        throw "vcvarsall.bat not found at '$($Toolchain.VcVarsAll)'. Install the Visual Studio C++ build tools workload for Native AOT."
    }

    $dotnetCmd = Get-Command dotnet -ErrorAction Stop
    $dotnetDir = Split-Path $dotnetCmd.Source -Parent

    $quotedArgs = ($MsBuildArguments | ForEach-Object {
        if ($_ -match '\s') { "`"$_`"" } else { $_ }
    }) -join ' '

    $tmpCmd = Join-Path ([System.IO.Path]::GetTempPath()) "devtunnelui-build-$([guid]::NewGuid().ToString('N')).cmd"
    $cmdBody = @"
@echo off
call "$($Toolchain.VcVarsAll)" $VcArchitecture >nul
if errorlevel 1 exit /b %errorlevel%
"$($Toolchain.MsBuild)" $quotedArgs
"@
    Set-Content -LiteralPath $tmpCmd -Value $cmdBody -Encoding ascii

    # Run inside a clean PATH and unset inherited VS vars so vcvarsall.bat never hits cmd.exe's 8KB line limit.
    $varsToSave = @(
        'PATH', 'INCLUDE', 'LIB', 'LIBPATH', 'VSINSTALLDIR', 'VSCMD_VER',
        'VSCMD_ARG_HOST_ARCH', 'VSCMD_ARG_TGT_ARCH', 'VSCMD_ARG_APP_PLAT',
        'DEVENVDIR', 'Platform', '__VSCMD_PREINIT_PATH'
    )
    $savedEnv = @{}
    foreach ($name in $varsToSave) {
        $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        if ($name -ne 'PATH') {
            [Environment]::SetEnvironmentVariable($name, $null, 'Process')
        }
    }

    try {
        $cleanPath = "$($Toolchain.InstallerDir);$dotnetDir;$env:SystemRoot\System32;$env:SystemRoot;$env:SystemRoot\System32\Wbem;$env:SystemRoot\System32\WindowsPowerShell\v1.0"
        [Environment]::SetEnvironmentVariable('PATH', $cleanPath, 'Process')

        & $env:ComSpec /d /s /c "`"$tmpCmd`"" | Out-Host
        return $LASTEXITCODE
    }
    finally {
        foreach ($name in $varsToSave) {
            [Environment]::SetEnvironmentVariable($name, $savedEnv[$name], 'Process')
        }
        Remove-Item -LiteralPath $tmpCmd -Force -ErrorAction SilentlyContinue
    }
}

function New-AppxSym {
    param(
        [Parameter(Mandatory)][string[]]$PdbPaths,
        [Parameter(Mandatory)][string]$DestinationPath
    )

    $zipPath = [System.IO.Path]::ChangeExtension($DestinationPath, '.zip')
    Remove-Item -LiteralPath $zipPath, $DestinationPath -Force -ErrorAction SilentlyContinue
    Compress-Archive -LiteralPath $PdbPaths -DestinationPath $zipPath -Force
    Move-Item -LiteralPath $zipPath -Destination $DestinationPath -Force
}

function Get-ManifestIdentityName {
    [xml]$doc = Get-Content -LiteralPath $sourceManifest -Raw
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
    $identity = $doc.SelectSingleNode('/m:Package/m:Identity', $ns)
    if (-not $identity) {
        throw "Could not read <Identity> from '$sourceManifest'."
    }

    return $identity.GetAttribute('Name').Trim()
}

$toolchain = Resolve-VsToolchain
$arches = if ($Platform -eq 'both') { @('x64', 'arm64') } else { @($Platform) }
$msixOutRoot = Join-Path $OutputDirectory 'msix'
New-Item -ItemType Directory -Path $msixOutRoot -Force | Out-Null

$builtPackages = @{}

foreach ($arch in $arches) {
    $modeLabel = if ($useAot) { 'Native AOT' } else { 'Managed' }
    Write-Host "== Building DevTunnelUi ($Configuration|$arch, $modeLabel) ==" -ForegroundColor Cyan
    $archPkgDir = Join-Path $msixOutRoot $arch
    $archPublishDir = Join-Path $msixOutRoot "$arch-publish"
    $archProxyPublishDir = Join-Path $msixOutRoot "$arch-proxy-publish"
    $archDscPublishDir = Join-Path $msixOutRoot "$arch-dsc-publish"
    Remove-Item -LiteralPath $archPkgDir, $archPublishDir, $archProxyPublishDir, $archDscPublishDir -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Path $archPkgDir, $archProxyPublishDir, $archDscPublishDir -Force | Out-Null

    Write-Host "== Building DevTunnelUi.Proxy ($Configuration|$arch, $modeLabel) ==" -ForegroundColor Cyan
    if ($useAot) {
        $vcArch = if ($arch -eq 'arm64') { 'amd64_arm64' } else { 'amd64' }
        $proxyMsbuildArgs = @(
            $proxyProject,
            '/restore',
            '/t:Publish',
            '/nologo',
            '/v:minimal',
            "/p:Configuration=$Configuration",
            "/p:Platform=$arch",
            "/p:RuntimeIdentifier=win-$arch",
            "/p:RuntimeIdentifiers=win-$arch",
            '/p:PublishAot=true',
            '/p:PublishTrimmed=true',
            '/p:IlcUseEnvironmentalTools=true',
            "/p:PublishDir=$archProxyPublishDir\",
            '/p:RestoreIgnoreFailedSources=true'
        )
        if ($RestoreSources) {
            $proxyMsbuildArgs += "/p:RestoreSources=$RestoreSources"
        }

        $proxyExit = Invoke-VcVarsMsBuild -Toolchain $toolchain -VcArchitecture $vcArch -MsBuildArguments $proxyMsbuildArgs
    }
    else {
        $proxyMsbuildArgs = @(
            $proxyProject,
            '/restore',
            '/t:Publish',
            '/nologo',
            '/v:minimal',
            "/p:Configuration=$Configuration",
            "/p:Platform=$arch",
            "/p:RuntimeIdentifier=win-$arch",
            "/p:RuntimeIdentifiers=win-$arch",
            '/p:PublishAot=false',
            '/p:PublishTrimmed=false',
            '/p:PublishSingleFile=true',
            '/p:SelfContained=true',
            "/p:PublishDir=$archProxyPublishDir\",
            '/p:RestoreIgnoreFailedSources=true'
        )
        if ($RestoreSources) {
            $proxyMsbuildArgs += "/p:RestoreSources=$RestoreSources"
        }

        & $toolchain.MsBuild @proxyMsbuildArgs
        $proxyExit = $LASTEXITCODE
    }

    if ($proxyExit -ne 0) {
        throw "DevTunnelUi.Proxy build failed for $Configuration|$arch with exit code $proxyExit."
    }

    $bundledProxyExe = Join-Path $archProxyPublishDir 'DevTunnelUi.Proxy.exe'
    if (-not (Test-Path -LiteralPath $bundledProxyExe -PathType Leaf)) {
        throw "Expected bundled proxy binary not found at '$bundledProxyExe'."
    }

    Write-Host "== Building DevTunnelUi.Dsc ($Configuration|$arch, $modeLabel) ==" -ForegroundColor Cyan
    if ($useAot) {
        $vcArch = if ($arch -eq 'arm64') { 'amd64_arm64' } else { 'amd64' }
        $dscMsbuildArgs = @(
            $dscProject,
            '/restore',
            '/t:Publish',
            '/nologo',
            '/v:minimal',
            "/p:Configuration=$Configuration",
            "/p:Platform=$arch",
            "/p:RuntimeIdentifier=win-$arch",
            "/p:RuntimeIdentifiers=win-$arch",
            '/p:PublishAot=true',
            '/p:PublishTrimmed=true',
            '/p:IlcUseEnvironmentalTools=true',
            "/p:PublishDir=$archDscPublishDir\",
            '/p:RestoreIgnoreFailedSources=true'
        )
        if ($RestoreSources) {
            $dscMsbuildArgs += "/p:RestoreSources=$RestoreSources"
        }

        $dscExit = Invoke-VcVarsMsBuild -Toolchain $toolchain -VcArchitecture $vcArch -MsBuildArguments $dscMsbuildArgs
    }
    else {
        $dscMsbuildArgs = @(
            $dscProject,
            '/restore',
            '/t:Publish',
            '/nologo',
            '/v:minimal',
            "/p:Configuration=$Configuration",
            "/p:Platform=$arch",
            "/p:RuntimeIdentifier=win-$arch",
            "/p:RuntimeIdentifiers=win-$arch",
            '/p:PublishAot=false',
            '/p:PublishTrimmed=false',
            '/p:PublishSingleFile=true',
            '/p:SelfContained=true',
            "/p:PublishDir=$archDscPublishDir\",
            '/p:RestoreIgnoreFailedSources=true'
        )
        if ($RestoreSources) {
            $dscMsbuildArgs += "/p:RestoreSources=$RestoreSources"
        }

        & $toolchain.MsBuild @dscMsbuildArgs
        $dscExit = $LASTEXITCODE
    }

    if ($dscExit -ne 0) {
        throw "DevTunnelUi.Dsc build failed for $Configuration|$arch with exit code $dscExit."
    }

    $bundledDscExe = Join-Path $archDscPublishDir 'DevTunnelUi.Dsc.exe'
    if (-not (Test-Path -LiteralPath $bundledDscExe -PathType Leaf)) {
        throw "Expected bundled DSC binary not found at '$bundledDscExe'."
    }

    if ($useAot) {
        New-Item -ItemType Directory -Path $archPublishDir -Force | Out-Null
        $vcArch = if ($arch -eq 'arm64') { 'amd64_arm64' } else { 'amd64' }

        $msbuildArgs = @(
            $appProject,
            '/restore',
            '/t:Publish',
            '/nologo',
            '/v:minimal',
            "/p:Configuration=$Configuration",
            "/p:Platform=$arch",
            "/p:RuntimeIdentifier=win-$arch",
            "/p:RuntimeIdentifiers=win-$arch",
            '/p:PublishAot=true',
            '/p:PublishTrimmed=true',
            '/p:PublishAppxPackage=true',
            '/p:IncludePublishItemsOutputGroup=true',
            '/p:EnableMsixTooling=true',
            '/p:AppxBundle=Never',
            '/p:AppxPackageSigningEnabled=false',
            '/p:GenerateTemporaryStoreCertificate=false',
            '/p:GenerateAppInstallerFile=false',
            '/p:GenerateTestArtifacts=false',
            '/p:IlcUseEnvironmentalTools=true',
            "/p:BundledProxyExe=$bundledProxyExe",
            "/p:BundledDscExe=$bundledDscExe",
            "/p:PublishDir=$archPublishDir",
            "/p:AppxPackageDir=$archPkgDir",
            '/p:RestoreIgnoreFailedSources=true'
        )
        if ($RestoreSources) {
            $msbuildArgs += "/p:RestoreSources=$RestoreSources"
        }

        $exitCode = Invoke-VcVarsMsBuild -Toolchain $toolchain -VcArchitecture $vcArch -MsBuildArguments $msbuildArgs
    }
    else {
        $msbuildArgs = @(
            $appProject,
            '/restore',
            '/t:Build',
            '/nologo',
            '/v:minimal',
            "/p:Configuration=$Configuration",
            "/p:Platform=$arch",
            "/p:RuntimeIdentifier=win-$arch",
            "/p:RuntimeIdentifiers=win-$arch",
            '/p:PublishAot=false',
            '/p:PublishTrimmed=false',
            '/p:GenerateAppxPackageOnBuild=true',
            '/p:EnableMsixTooling=true',
            '/p:AppxBundle=Never',
            '/p:AppxPackageSigningEnabled=false',
            "/p:BundledProxyExe=$bundledProxyExe",
            "/p:BundledDscExe=$bundledDscExe",
            "/p:AppxPackageDir=$archPkgDir\",
            '/p:RestoreIgnoreFailedSources=true'
        )
        if ($RestoreSources) {
            $msbuildArgs += "/p:RestoreSources=$RestoreSources"
        }

        & $toolchain.MsBuild @msbuildArgs
        $exitCode = $LASTEXITCODE
    }

    if ($exitCode -ne 0) {
        throw "MSBuild failed for $Configuration|$arch with exit code $exitCode."
    }

    $msix = Get-ChildItem -LiteralPath $archPkgDir -Recurse -Filter '*.msix' -File |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1
    if (-not $msix) {
        throw "No .msix artifact found under '$archPkgDir'."
    }

    $destMsix = Join-Path $msixOutRoot "DevTunnelUi_$arch.msix"
    Copy-Item -LiteralPath $msix.FullName -Destination $destMsix -Force
    Write-Host "  -> $destMsix"
    $builtPackages[$arch] = $destMsix

    if ($useAot) {
        $pdb = Join-Path $archPublishDir 'DevTunnelUi.App.pdb'
        if (-not (Test-Path -LiteralPath $pdb -PathType Leaf)) {
            throw "Expected Native AOT symbol file not found at '$pdb'."
        }

        $pdbFiles = @($pdb)
        $proxyPdb = Join-Path $archProxyPublishDir 'DevTunnelUi.Proxy.pdb'
        if (Test-Path -LiteralPath $proxyPdb -PathType Leaf) {
            $pdbFiles += $proxyPdb
        }

        $dscPdb = Join-Path $archDscPublishDir 'DevTunnelUi.Dsc.pdb'
        if (Test-Path -LiteralPath $dscPdb -PathType Leaf) {
            $pdbFiles += $dscPdb
        }

        $destSym = Join-Path $msixOutRoot "DevTunnelUi_$arch.appxsym"
        New-AppxSym -PdbPaths $pdbFiles -DestinationPath $destSym
        Write-Host "  -> $destSym"

        $verifyScript = Join-Path $PSScriptRoot 'Verify-Msix.ps1'
        if (Test-Path -LiteralPath $verifyScript -PathType Leaf) {
            & $verifyScript -MsixPath $destMsix -AppxSymPath $destSym -ExpectedArchitecture $arch -WorkspaceRoot $repoRoot
        }
    }
    else {
        $verifyScript = Join-Path $PSScriptRoot 'Verify-Msix.ps1'
        if (Test-Path -LiteralPath $verifyScript -PathType Leaf) {
            & $verifyScript -MsixPath $destMsix -ExpectedArchitecture $arch -WorkspaceRoot $repoRoot
        }
    }
}

if ($Bundle) {
    $makeappx = Resolve-SdkTool 'makeappx.exe'
    $staging = Join-Path ([System.IO.Path]::GetTempPath()) "devtunnelui-bundle-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $staging -Force | Out-Null
    try {
        foreach ($pkg in $builtPackages.Values) {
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

        $verifyScript = Join-Path $PSScriptRoot 'Verify-Msix.ps1'
        if (Test-Path -LiteralPath $verifyScript -PathType Leaf) {
            & $verifyScript -MsixBundlePath $bundlePath -ExpectedArchitectures $arches -WorkspaceRoot $repoRoot
        }
    }
    finally {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($Register) {
    $hostArch = if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq [System.Runtime.InteropServices.Architecture]::Arm64) { 'arm64' } else { 'x64' }
    if ($useAot) {
        if (-not $builtPackages.ContainsKey($hostArch)) {
            throw "Cannot register host architecture '$hostArch' because it was not built in this invocation."
        }

        $makeappx = Resolve-SdkTool 'makeappx.exe'
        $layoutDir = Join-Path $msixOutRoot "layout-$hostArch"
        Remove-Item -LiteralPath $layoutDir -Recurse -Force -ErrorAction SilentlyContinue
        & $makeappx unpack /p $builtPackages[$hostArch] /d $layoutDir /o
        if ($LASTEXITCODE -ne 0) {
            throw "makeappx unpack failed with exit code $LASTEXITCODE."
        }

        $manifest = Join-Path $layoutDir 'AppxManifest.xml'
    }
    else {
        $manifest = Get-ChildItem (Join-Path $repoRoot "src\DevTunnelUi.App\bin\$hostArch\$Configuration") -Recurse -Filter 'AppxManifest.xml' |
            Sort-Object LastWriteTimeUtc -Descending |
            Select-Object -First 1 -ExpandProperty FullName
    }

    if (-not $manifest -or -not (Test-Path -LiteralPath $manifest -PathType Leaf)) {
        throw "Could not find built AppxManifest.xml for $hostArch|$Configuration."
    }

    $identityName = Get-ManifestIdentityName
    Write-Host "Registering loose layout: $manifest" -ForegroundColor Cyan
    Add-AppxPackage -Register $manifest -ForceApplicationShutdown
    Get-AppxPackage -Name $identityName | Format-List PackageFullName, InstallLocation, IsDevelopmentMode, Status
}
