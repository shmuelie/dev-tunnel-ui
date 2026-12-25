<#
.SYNOPSIS
    Verify packaged MSIX, .appxsym, .msixbundle, and .msixupload artifacts.
.DESCRIPTION
    Inspects built MSIX packaging outputs to confirm:
    1. Package identity (<Identity Name, Publisher, 4-part Version, ProcessorArchitecture>) matches
       Directory.Build.props and src/DevTunnelUi.App/Package.appxmanifest.
    2. Self-contained payload contains zero <PackageDependency> entries (confirming
       WindowsAppSDKSelfContained=true works without preinstalled Windows App Runtime).
    3. Required visual assets, THIRD-PARTY-NOTICES.txt, DevTunnelUi.App.exe, DevTunnelUi.Proxy.exe,
       DevTunnelUi.Dsc.exe, and root *.dsc.resource.json manifests are present, and all bundled
       executables have PE machine headers matching the target architecture (x64 / arm64).
    4. Shipped binaries and optional .appxsym PDBs do not leak local workspace or profile paths.
    5. Optional .msixbundle and .msixupload archives contain valid AppxBundleManifest.xml entries
       and payloads for all expected architectures.
.PARAMETER MsixPath
    Optional path to a built .msix file.
.PARAMETER AppxSymPath
    Optional path to a built .appxsym file.
.PARAMETER MsixBundlePath
    Optional path to a built .msixbundle file.
.PARAMETER MsixUploadPath
    Optional path to a built .msixupload file.
.PARAMETER ExpectedArchitecture
    Expected target architecture for MsixPath ('x64' or 'arm64'). Inferred from AppxManifest.xml if omitted.
.PARAMETER ExpectedArchitectures
    Expected architectures inside MsixBundlePath / MsixUploadPath. Defaults to @('x64', 'arm64').
.PARAMETER WorkspaceRoot
    Local repository root path that must not appear in release binaries. Defaults to the repo root.
.PARAMETER StrictSymbols
    Fail if the native PDB inside .appxsym contains the local workspace root path.
.PARAMETER SkipVersionParity
    Skip comparing packaged version against Directory.Build.props (useful for inspecting archived packages).
#>
[CmdletBinding()]
param(
    [string]$MsixPath,

    [string]$AppxSymPath,

    [string]$MsixBundlePath,

    [string]$MsixUploadPath,

    [ValidateSet('', 'x64', 'arm64')]
    [string]$ExpectedArchitecture = '',

    [string[]]$ExpectedArchitectures = @('x64', 'arm64'),

    [string]$WorkspaceRoot,

    [switch]$StrictSymbols,

    [switch]$SkipVersionParity
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression.FileSystem

if (-not $MsixPath -and -not $MsixBundlePath -and -not $MsixUploadPath) {
    throw 'Specify at least one of -MsixPath, -MsixBundlePath, or -MsixUploadPath.'
}

if (-not $WorkspaceRoot) {
    $WorkspaceRoot = Split-Path $PSScriptRoot -Parent
}

$normalizedRoot = $WorkspaceRoot.TrimEnd('\', '/')
$workspaceNeedles = [System.Collections.Generic.List[string]]::new()
$workspaceNeedles.Add($normalizedRoot)
$slashRoot = $normalizedRoot -replace '\\', '/'
if (-not $workspaceNeedles.Contains($slashRoot)) {
    $workspaceNeedles.Add($slashRoot)
}

$forbiddenNeedles = [System.Collections.Generic.List[string]]::new($workspaceNeedles)
if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE) -and $env:USERPROFILE.Length -ge 6) {
    $userProfile = $env:USERPROFILE.TrimEnd('\', '/')
    if (-not $forbiddenNeedles.Contains($userProfile)) {
        $forbiddenNeedles.Add($userProfile)
    }
}

function Get-ExpectedSourceMetadata {
    $propsPath = Join-Path $WorkspaceRoot 'Directory.Build.props'
    $manifestPath = Join-Path $WorkspaceRoot 'src\DevTunnelUi.App\Package.appxmanifest'
    if (-not (Test-Path -LiteralPath $propsPath -PathType Leaf)) {
        throw "Directory.Build.props not found at '$propsPath'."
    }
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
        throw "Source Package.appxmanifest not found at '$manifestPath'."
    }

    [xml]$propsXml = Get-Content -LiteralPath $propsPath -Raw
    $verNode = $propsXml.SelectSingleNode('//PropertyGroup/Version')
    if (-not $verNode -or [string]::IsNullOrWhiteSpace($verNode.InnerText)) {
        throw "Could not read <Version> from '$propsPath'."
    }
    $propsVersion = $verNode.InnerText.Trim()
    $expectedFourPart = "$propsVersion.0"

    [xml]$manifestXml = Get-Content -LiteralPath $manifestPath -Raw
    $ns = New-Object System.Xml.XmlNamespaceManager($manifestXml.NameTable)
    $ns.AddNamespace('m', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
    $ns.AddNamespace('mp', 'http://schemas.microsoft.com/appx/2014/phone/manifest')
    $ns.AddNamespace('uap17', 'http://schemas.microsoft.com/appx/manifest/uap/windows10/17')
    $idNode = $manifestXml.SelectSingleNode('/m:Package/m:Identity', $ns)
    if (-not $idNode) {
        throw "Could not read <Identity> from '$manifestPath'."
    }

    $sourceVersion = $idNode.GetAttribute('Version').Trim()
    if (-not $SkipVersionParity -and $sourceVersion -ne $expectedFourPart) {
        throw "Version drift between Directory.Build.props ('$propsVersion' -> '$expectedFourPart') and Package.appxmanifest ('$sourceVersion')."
    }

    $sourceName = $idNode.GetAttribute('Name').Trim()
    $sourcePublisher = $idNode.GetAttribute('Publisher').Trim()
    if ($sourcePublisher -notmatch '^CN=([0-9A-Fa-f]{8}-([0-9A-Fa-f]{4}-){3}[0-9A-Fa-f]{12})$') {
        throw "Source Package.appxmanifest Publisher '$sourcePublisher' must be a Partner Center GUID CN (CN=XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX) without placeholder or unsigned OID suffixes."
    }
    $publisherGuid = $Matches[1]

    $phoneNode = $manifestXml.SelectSingleNode('/m:Package/mp:PhoneIdentity', $ns)
    if (-not $phoneNode) {
        throw "Source Package.appxmanifest is missing <mp:PhoneIdentity>."
    }
    $sourcePhoneProductId = $phoneNode.GetAttribute('PhoneProductId').Trim()
    $sourcePhonePublisherId = $phoneNode.GetAttribute('PhonePublisherId').Trim()
    if ($sourcePhoneProductId -notmatch '^[0-9A-Fa-f]{8}-([0-9A-Fa-f]{4}-){3}[0-9A-Fa-f]{12}$' -or $sourcePhoneProductId -eq '00000000-0000-0000-0000-000000000000') {
        throw "Source Package.appxmanifest PhoneProductId '$sourcePhoneProductId' must be a non-zero GUID."
    }
    if (-not $sourcePhonePublisherId.Equals($publisherGuid, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Source Package.appxmanifest PhonePublisherId '$sourcePhonePublisherId' must match Identity Publisher GUID '$publisherGuid'."
    }

    $updateWhileInUseNode = $manifestXml.SelectSingleNode('/m:Package/m:Properties/uap17:UpdateWhileInUse', $ns)
    if (-not $updateWhileInUseNode -or $updateWhileInUseNode.InnerText.Trim() -ne 'defer') {
        throw "Source Package.appxmanifest must declare <uap17:UpdateWhileInUse>defer</uap17:UpdateWhileInUse> under <Properties>."
    }

    $pubDisplayNode = $manifestXml.SelectSingleNode('/m:Package/m:Properties/m:PublisherDisplayName', $ns)
    $sourcePublisherDisplayName = if ($pubDisplayNode) { $pubDisplayNode.InnerText.Trim() } else { '' }

    return [pscustomobject]@{
        Name                 = $sourceName
        Publisher            = $sourcePublisher
        PublisherDisplayName = $sourcePublisherDisplayName
        PhoneProductId       = $sourcePhoneProductId
        PhonePublisherId     = $sourcePhonePublisherId
        PropsVersion         = $propsVersion
        FourPart             = $expectedFourPart
        SourceVersion        = $sourceVersion
    }
}

function Get-PeMachineArchitecture {
    param([Parameter(Mandatory)][byte[]]$Bytes)

    if ($Bytes.Length -lt 64 -or $Bytes[0] -ne 0x4D -or $Bytes[1] -ne 0x5A) {
        throw 'Binary does not start with a valid MZ DOS header.'
    }

    $peOffset = [BitConverter]::ToInt32($Bytes, 0x3C)
    if ($peOffset -lt 0 -or ($peOffset + 6) -gt $Bytes.Length) {
        throw "Invalid PE header offset ($peOffset)."
    }

    if ($Bytes[$peOffset] -ne 0x50 -or $Bytes[$peOffset + 1] -ne 0x45 -or $Bytes[$peOffset + 2] -ne 0 -or $Bytes[$peOffset + 3] -ne 0) {
        throw 'Binary does not contain a valid PE signature.'
    }

    $machine = [BitConverter]::ToUInt16($Bytes, $peOffset + 4)
    switch ($machine) {
        0x8664 { return 'x64' }
        0xAA64 { return 'arm64' }
        0x014C { return 'x86' }
        default { return ("unknown(0x{0:X4})" -f $machine) }
    }
}

function Find-LeakedPathsInBytes {
    param(
        [Parameter(Mandatory)][byte[]]$Bytes,
        [Parameter(Mandatory)][string[]]$Needles
    )

    $latin1 = [System.Text.Encoding]::GetEncoding(28591).GetString($Bytes)
    $hits = [System.Collections.Generic.List[string]]::new()

    foreach ($needle in $Needles) {
        if ([string]::IsNullOrWhiteSpace($needle)) {
            continue
        }

        if ($latin1.IndexOf($needle, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $hits.Add("ASCII:$needle")
        }

        $utf16Needle = [System.Text.Encoding]::GetEncoding(28591).GetString([System.Text.Encoding]::Unicode.GetBytes($needle))
        if ($latin1.IndexOf($utf16Needle, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $hits.Add("UTF16:$needle")
        }
    }

    return $hits.ToArray()
}

function Find-LeakedSourceFilesInPdb {
    param(
        [Parameter(Mandatory)][byte[]]$Bytes,
        [Parameter(Mandatory)][string[]]$RootNeedles
    )

    $latin1 = [System.Text.Encoding]::GetEncoding(28591).GetString($Bytes)
    $hits = [System.Collections.Generic.List[string]]::new()

    foreach ($root in $RootNeedles) {
        if ([string]::IsNullOrWhiteSpace($root)) {
            continue
        }

        $pos = 0
        while ($pos -lt $latin1.Length) {
            $idx = $latin1.IndexOf($root, $pos, [System.StringComparison]::OrdinalIgnoreCase)
            if ($idx -lt 0) {
                break
            }

            $end = $idx + $root.Length
            $limit = [Math]::Min($latin1.Length, $idx + 260)
            while ($end -lt $limit -and [int]$latin1[$end] -ge 32 -and [int]$latin1[$end] -le 126) {
                $end++
            }

            $candidate = $latin1.Substring($idx, $end - $idx)
            if ($candidate.EndsWith('.cs', [System.StringComparison]::OrdinalIgnoreCase) -or
                $candidate.EndsWith('.xaml', [System.StringComparison]::OrdinalIgnoreCase)) {
                $hits.Add($candidate)
                if ($hits.Count -ge 5) {
                    return $hits.ToArray()
                }
            }

            $pos = $idx + $root.Length
        }
    }

    return $hits.ToArray()
}

function Read-ZipEntryBytes {
    param(
        [Parameter(Mandatory)][System.IO.Compression.ZipArchiveEntry]$Entry
    )

    $ms = [System.IO.MemoryStream]::new()
    try {
        $stream = $Entry.Open()
        try {
            $stream.CopyTo($ms)
        }
        finally {
            $stream.Dispose()
        }
        return ,$ms.ToArray()
    }
    finally {
        $ms.Dispose()
    }
}

function Read-ZipEntryXml {
    param(
        [Parameter(Mandatory)][System.IO.Compression.ZipArchiveEntry]$Entry
    )

    $doc = New-Object System.Xml.XmlDocument
    $stream = $Entry.Open()
    try {
        $doc.Load($stream)
    }
    finally {
        $stream.Dispose()
    }
    return $doc
}

function Test-ZipContainsAssetPath {
    param(
        [Parameter(Mandatory)][string[]]$NormalizedEntries,
        [Parameter(Mandatory)][string]$AssetRelativePath
    )

    $norm = ($AssetRelativePath -replace '\\', '/').TrimStart('/')
    if ($NormalizedEntries -contains $norm) {
        return $true
    }

    # Allow MRT-qualified variants (e.g., Assets/Square44x44Logo.scale-100.png or targetsize-*)
    $dir = [System.IO.Path]::GetDirectoryName($norm) -replace '\\', '/'
    $stem = [System.IO.Path]::GetFileNameWithoutExtension($norm)
    $ext = [System.IO.Path]::GetExtension($norm)
    $prefix = if ($dir) { "$dir/$stem." } else { "$stem." }
    foreach ($entry in $NormalizedEntries) {
        if ($entry.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase) -and
            $entry.EndsWith($ext, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }

    return $false
}

$expectedMeta = Get-ExpectedSourceMetadata

if ($MsixPath) {
    $resolvedMsix = (Resolve-Path -LiteralPath $MsixPath).Path
    Write-Host "== Verifying MSIX package: $resolvedMsix ==" -ForegroundColor Cyan

    $zip = [System.IO.Compression.ZipFile]::OpenRead($resolvedMsix)
    try {
        $entryNames = @($zip.Entries | ForEach-Object { ($_.FullName -replace '\\', '/') })

        # 1. Inspect AppxManifest.xml
        $manifestEntry = $zip.Entries | Where-Object { $_.FullName -ieq 'AppxManifest.xml' } | Select-Object -First 1
        if (-not $manifestEntry) {
            throw "AppxManifest.xml is missing from MSIX package '$resolvedMsix'."
        }

        $pkgManifest = Read-ZipEntryXml -Entry $manifestEntry
        $ns = New-Object System.Xml.XmlNamespaceManager($pkgManifest.NameTable)
        $ns.AddNamespace('m', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
        $ns.AddNamespace('mp', 'http://schemas.microsoft.com/appx/2014/phone/manifest')
        $ns.AddNamespace('uap', 'http://schemas.microsoft.com/appx/manifest/uap/windows10')
        $ns.AddNamespace('uap5', 'http://schemas.microsoft.com/appx/manifest/uap/windows10/5')
        $ns.AddNamespace('uap17', 'http://schemas.microsoft.com/appx/manifest/uap/windows10/17')

        $identity = $pkgManifest.SelectSingleNode('/m:Package/m:Identity', $ns)
        if (-not $identity) {
            throw "Packaged AppxManifest.xml in '$resolvedMsix' is missing <Identity>."
        }

        $pkgName = $identity.GetAttribute('Name').Trim()
        $pkgPublisher = $identity.GetAttribute('Publisher').Trim()
        $pkgVersion = $identity.GetAttribute('Version').Trim()
        $pkgArch = $identity.GetAttribute('ProcessorArchitecture').Trim().ToLowerInvariant()
        $pkgPubDisplayNode = $pkgManifest.SelectSingleNode('/m:Package/m:Properties/m:PublisherDisplayName', $ns)
        $pkgPubDisplay = if ($pkgPubDisplayNode) { $pkgPubDisplayNode.InnerText.Trim() } else { '' }

        if ($pkgName -ne $expectedMeta.Name) {
            throw "Packaged Identity Name '$pkgName' does not match source manifest '$($expectedMeta.Name)'."
        }
        if ($pkgPublisher -ne $expectedMeta.Publisher) {
            throw "Packaged Identity Publisher '$pkgPublisher' does not match source manifest '$($expectedMeta.Publisher)'."
        }
        if ($expectedMeta.PublisherDisplayName -and $pkgPubDisplay -ne $expectedMeta.PublisherDisplayName) {
            throw "Packaged PublisherDisplayName '$pkgPubDisplay' does not match source manifest '$($expectedMeta.PublisherDisplayName)'."
        }
        if ($pkgVersion -notmatch '^\d+\.\d+\.\d+\.0$') {
            throw "Packaged Identity Version '$pkgVersion' must be a 4-part Store version ending in .0."
        }
        if (-not $SkipVersionParity -and $pkgVersion -ne $expectedMeta.FourPart) {
            throw "Packaged Identity Version '$pkgVersion' does not match expected '$($expectedMeta.FourPart)'."
        }
        if ($pkgArch -notin @('x64', 'arm64')) {
            throw "Unexpected ProcessorArchitecture '$pkgArch' in '$resolvedMsix'."
        }
        if ($ExpectedArchitecture -and $pkgArch -ne $ExpectedArchitecture.ToLowerInvariant()) {
            throw "Expected ProcessorArchitecture '$ExpectedArchitecture', found '$pkgArch' in '$resolvedMsix'."
        }
        $pkgPhone = $pkgManifest.SelectSingleNode('/m:Package/mp:PhoneIdentity', $ns)
        if (-not $pkgPhone) {
            throw "Packaged AppxManifest.xml in '$resolvedMsix' is missing <mp:PhoneIdentity>."
        }
        if (-not $pkgPhone.GetAttribute('PhoneProductId').Trim().Equals($expectedMeta.PhoneProductId, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Packaged PhoneProductId '$($pkgPhone.GetAttribute('PhoneProductId').Trim())' does not match source manifest '$($expectedMeta.PhoneProductId)'."
        }
        if (-not $pkgPhone.GetAttribute('PhonePublisherId').Trim().Equals($expectedMeta.PhonePublisherId, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Packaged PhonePublisherId '$($pkgPhone.GetAttribute('PhonePublisherId').Trim())' does not match source manifest '$($expectedMeta.PhonePublisherId)'."
        }
        $pkgUpdateWhileInUse = $pkgManifest.SelectSingleNode('/m:Package/m:Properties/uap17:UpdateWhileInUse', $ns)
        if (-not $pkgUpdateWhileInUse -or $pkgUpdateWhileInUse.InnerText.Trim() -ne 'defer') {
            throw "Packaged AppxManifest.xml in '$resolvedMsix' must declare <uap17:UpdateWhileInUse>defer</uap17:UpdateWhileInUse>."
        }
        Write-Host "  [OK] Identity: $pkgName v$pkgVersion ($pkgArch, Publisher=$pkgPublisher, UpdateWhileInUse=defer)" -ForegroundColor Green

        # 2. Confirm self-contained (zero framework PackageDependency)
        $pkgDeps = @($pkgManifest.SelectNodes('/m:Package/m:Dependencies/m:PackageDependency', $ns))
        if ($pkgDeps.Count -gt 0) {
            $depList = ($pkgDeps | ForEach-Object { $_.GetAttribute('Name') }) -join ', '
            throw "Unintended <PackageDependency> entries found in self-contained MSIX '$resolvedMsix': $depList"
        }
        $tdf = $pkgManifest.SelectSingleNode('/m:Package/m:Dependencies/m:TargetDeviceFamily[@Name="Windows.Desktop"]', $ns)
        if (-not $tdf) {
            throw "Missing Windows.Desktop <TargetDeviceFamily> in '$resolvedMsix'."
        }
        Write-Host '  [OK] Dependencies: self-contained (0 framework PackageDependency entries)' -ForegroundColor Green

        # 2b. Confirm Microsoft Store single-Application rule and required App Execution Aliases
        $applications = @($pkgManifest.SelectNodes('/m:Package/m:Applications/m:Application', $ns))
        if ($applications.Count -ne 1) {
            throw "Microsoft Store requires exactly 1 <Application> entry in AppxManifest.xml (found $($applications.Count)) in '$resolvedMsix'."
        }
        $aliases = @($pkgManifest.SelectNodes('//uap5:ExecutionAlias/@Alias', $ns) | ForEach-Object { $_.Value.Trim().ToLowerInvariant() })
        foreach ($reqAlias in @('devtunnelui-ssh.exe', 'devtunnelui-dsc.exe')) {
            if ($aliases -notcontains $reqAlias) {
                throw "Required App Execution Alias '$reqAlias' is missing from AppxManifest.xml in '$resolvedMsix'."
            }
        }
        Write-Host "  [OK] Applications: 1 Store-compliant <Application> with aliases ($($aliases -join ', '))" -ForegroundColor Green

        # 3. Verify visual assets referenced by manifest and runtime icons
        $requiredAssets = [System.Collections.Generic.List[string]]::new()
        $logoNode = $pkgManifest.SelectSingleNode('/m:Package/m:Properties/m:Logo', $ns)
        if ($logoNode -and -not [string]::IsNullOrWhiteSpace($logoNode.InnerText)) {
            $requiredAssets.Add($logoNode.InnerText.Trim())
        }
        foreach ($ve in @($pkgManifest.SelectNodes('//uap:VisualElements', $ns))) {
            foreach ($attr in @('Square150x150Logo', 'Square44x44Logo')) {
                $val = $ve.GetAttribute($attr)
                if (-not [string]::IsNullOrWhiteSpace($val)) { $requiredAssets.Add($val.Trim()) }
            }
        }
        foreach ($dt in @($pkgManifest.SelectNodes('//uap:DefaultTile', $ns))) {
            foreach ($attr in @('Wide310x150Logo', 'Square71x71Logo', 'Square310x310Logo')) {
                $val = $dt.GetAttribute($attr)
                if (-not [string]::IsNullOrWhiteSpace($val)) { $requiredAssets.Add($val.Trim()) }
            }
        }
        foreach ($sp in @($pkgManifest.SelectNodes('//uap:SplashScreen', $ns))) {
            $val = $sp.GetAttribute('Image')
            if (-not [string]::IsNullOrWhiteSpace($val)) { $requiredAssets.Add($val.Trim()) }
        }
        foreach ($runtimeIcon in @('Assets/app.ico', 'Assets/tray-active.ico', 'Assets/tray-idle.ico', 'Assets/tray-warning.ico', 'Assets/AppLogo.png')) {
            $requiredAssets.Add($runtimeIcon)
        }

        $uniqueAssets = @($requiredAssets | Select-Object -Unique)
        foreach ($assetPath in $uniqueAssets) {
            if (-not (Test-ZipContainsAssetPath -NormalizedEntries $entryNames -AssetRelativePath $assetPath)) {
                throw "Required visual asset '$assetPath' is missing from MSIX package '$resolvedMsix'."
            }
        }
        Write-Host "  [OK] Visual assets: all $($uniqueAssets.Count) manifest/runtime icons present" -ForegroundColor Green

        # 4. Notices, bundled executables, DSC manifests, PE architectures, and path hygiene
        $noticesEntry = $zip.Entries | Where-Object { $_.FullName -ieq 'THIRD-PARTY-NOTICES.txt' } | Select-Object -First 1
        if (-not $noticesEntry) {
            throw "THIRD-PARTY-NOTICES.txt is missing from MSIX package '$resolvedMsix'."
        }
        if ($noticesEntry.Length -lt 100) {
            throw "THIRD-PARTY-NOTICES.txt inside '$resolvedMsix' appears unexpectedly small ($($noticesEntry.Length) bytes)."
        }
        Write-Host "  [OK] THIRD-PARTY-NOTICES.txt present ($($noticesEntry.Length) bytes)" -ForegroundColor Green

        $requiredExes = @('DevTunnelUi.App.exe', 'DevTunnelUi.Proxy.exe', 'DevTunnelUi.Dsc.exe')
        foreach ($exeName in $requiredExes) {
            $exeEntry = $zip.Entries | Where-Object { $_.FullName -ieq $exeName } | Select-Object -First 1
            if (-not $exeEntry) {
                throw "Expected executable '$exeName' is missing from MSIX package '$resolvedMsix'."
            }
            $exeBytes = Read-ZipEntryBytes -Entry $exeEntry
            $peArch = Get-PeMachineArchitecture -Bytes $exeBytes
            if ($peArch -ne $pkgArch) {
                throw "PE architecture mismatch for '$exeName' in '$resolvedMsix': expected '$pkgArch', found '$peArch'."
            }
            Write-Host "  [OK] $exeName present ($($exeEntry.Length) bytes, PE=$peArch)" -ForegroundColor Green
        }

        $dscManifests = @($zip.Entries | Where-Object { $_.FullName -imatch '^[^/\\]+\.dsc\.resource\.json$' })
        if ($dscManifests.Count -lt 3) {
            throw "Expected at least 3 root *.dsc.resource.json manifests inside '$resolvedMsix', found $($dscManifests.Count)."
        }
        Write-Host "  [OK] $($dscManifests.Count) root DSC v3 resource manifest(s) present" -ForegroundColor Green

        $appBinaries = @($zip.Entries | Where-Object {
            $_.FullName -imatch '^DevTunnelUi\.(App|Core|ViewModels|Proxy|Dsc)\.(exe|dll)$'
        })
        foreach ($entry in $appBinaries) {
            $bytes = Read-ZipEntryBytes -Entry $entry
            $leaks = @(Find-LeakedPathsInBytes -Bytes $bytes -Needles $forbiddenNeedles.ToArray())
            if ($leaks.Count -gt 0) {
                throw "Local filesystem path leak detected in '$($entry.FullName)' inside '$resolvedMsix': $($leaks -join ', ')"
            }
            Write-Host "  [OK] $($entry.FullName): no leaked workspace/profile paths" -ForegroundColor Green
        }
    }
    finally {
        $zip.Dispose()
    }
}

if ($AppxSymPath -and (Test-Path -LiteralPath $AppxSymPath -PathType Leaf)) {
    $resolvedSym = (Resolve-Path -LiteralPath $AppxSymPath).Path
    Write-Host "== Verifying symbols archive: $resolvedSym ==" -ForegroundColor Cyan
    $symZip = [System.IO.Compression.ZipFile]::OpenRead($resolvedSym)
    try {
        $pdbEntries = @($symZip.Entries | Where-Object { $_.FullName -ilike '*.pdb' })
        if ($pdbEntries.Count -eq 0) {
            throw "No .pdb file found inside '$resolvedSym'."
        }

        $pdbNames = @($pdbEntries | ForEach-Object { [System.IO.Path]::GetFileName($_.FullName) })
        foreach ($expectedPdb in @('DevTunnelUi.App.pdb', 'DevTunnelUi.Proxy.pdb', 'DevTunnelUi.Dsc.pdb')) {
            if ($pdbNames -notcontains $expectedPdb) {
                throw "Expected symbol file '$expectedPdb' missing from '$resolvedSym'."
            }
        }

        foreach ($pdb in $pdbEntries) {
            $bytes = Read-ZipEntryBytes -Entry $pdb
            $sourceLeaks = @(Find-LeakedSourceFilesInPdb -Bytes $bytes -RootNeedles $workspaceNeedles.ToArray())
            if ($sourceLeaks.Count -gt 0) {
                throw "Unmapped local .cs/.xaml source path(s) found in '$($pdb.FullName)': $($sourceLeaks -join ', ')"
            }
            Write-Host "  [OK] $($pdb.FullName): no unmapped local .cs/.xaml source paths" -ForegroundColor Green

            if ($StrictSymbols) {
                $allLeaks = @(Find-LeakedPathsInBytes -Bytes $bytes -Needles $forbiddenNeedles.ToArray())
                if ($allLeaks.Count -gt 0) {
                    throw "Local workspace/profile paths found in symbol file '$($pdb.FullName)': $($allLeaks -join ', ')"
                }
            }
        }
    }
    finally {
        $symZip.Dispose()
    }
}

if ($MsixBundlePath) {
    $resolvedBundle = (Resolve-Path -LiteralPath $MsixBundlePath).Path
    Write-Host "== Verifying MSIX bundle: $resolvedBundle ==" -ForegroundColor Cyan
    $bZip = [System.IO.Compression.ZipFile]::OpenRead($resolvedBundle)
    try {
        $bmEntry = $bZip.Entries | Where-Object { ($_.FullName -replace '\\', '/') -ieq 'AppxMetadata/AppxBundleManifest.xml' } | Select-Object -First 1
        if (-not $bmEntry) {
            throw "AppxMetadata/AppxBundleManifest.xml missing from bundle '$resolvedBundle'."
        }

        $bmXml = Read-ZipEntryXml -Entry $bmEntry
        $bns = New-Object System.Xml.XmlNamespaceManager($bmXml.NameTable)
        $bns.AddNamespace('b', 'http://schemas.microsoft.com/appx/2013/bundle')

        $bId = $bmXml.SelectSingleNode('/b:Bundle/b:Identity', $bns)
        if (-not $bId) {
            throw "Missing <Identity> in AppxBundleManifest.xml inside '$resolvedBundle'."
        }
        if ($bId.GetAttribute('Name').Trim() -ne $expectedMeta.Name) {
            throw "Bundle Identity Name '$($bId.GetAttribute('Name'))' does not match '$($expectedMeta.Name)'."
        }
        if ($bId.GetAttribute('Publisher').Trim() -ne $expectedMeta.Publisher) {
            throw "Bundle Identity Publisher '$($bId.GetAttribute('Publisher'))' does not match '$($expectedMeta.Publisher)'."
        }

        $appPkgs = @($bmXml.SelectNodes('/b:Bundle/b:Packages/b:Package[@Type="application"]', $bns))
        $foundArches = @($appPkgs | ForEach-Object { $_.GetAttribute('Architecture').Trim().ToLowerInvariant() })
        foreach ($reqArch in $ExpectedArchitectures) {
            $archLower = $reqArch.ToLowerInvariant()
            if ($foundArches -notcontains $archLower) {
                throw "Bundle '$resolvedBundle' is missing expected architecture '$archLower' (found: $($foundArches -join ', '))."
            }
        }

        foreach ($pkg in $appPkgs) {
            $pArch = $pkg.GetAttribute('Architecture').Trim().ToLowerInvariant()
            $pVer = $pkg.GetAttribute('Version').Trim()
            $pFile = $pkg.GetAttribute('FileName').Trim()
            if (-not $SkipVersionParity -and $pVer -ne $expectedMeta.FourPart) {
                throw "Bundled package '$pFile' ($pArch) version '$pVer' does not match expected '$($expectedMeta.FourPart)'."
            }
            $payloadEntry = $bZip.Entries | Where-Object { $_.FullName -ieq $pFile } | Select-Object -First 1
            if (-not $payloadEntry -or $payloadEntry.Length -le 0) {
                throw "Bundled payload '$pFile' referenced by AppxBundleManifest.xml is missing or empty."
            }
            Write-Host "  [OK] Bundle payload: $pFile ($pArch, v$pVer, $($payloadEntry.Length) bytes)" -ForegroundColor Green
        }
    }
    finally {
        $bZip.Dispose()
    }
}

if ($MsixUploadPath) {
    $resolvedUpload = (Resolve-Path -LiteralPath $MsixUploadPath).Path
    Write-Host "== Verifying Store .msixupload archive: $resolvedUpload ==" -ForegroundColor Cyan
    $uZip = [System.IO.Compression.ZipFile]::OpenRead($resolvedUpload)
    try {
        $bundles = @($uZip.Entries | Where-Object { $_.FullName -ilike '*.msixbundle' })
        if ($bundles.Count -ne 1) {
            throw "Expected exactly 1 .msixbundle inside '$resolvedUpload', found $($bundles.Count)."
        }
        Write-Host "  [OK] Bundle in .msixupload: $($bundles[0].FullName) ($($bundles[0].Length) bytes)" -ForegroundColor Green

        $syms = @($uZip.Entries | Where-Object { $_.FullName -ilike '*.appxsym' })
        foreach ($reqArch in $ExpectedArchitectures) {
            $match = $syms | Where-Object { $_.FullName -imatch "(^|[_\-\.])$([regex]::Escape($reqArch))\.appxsym$" } | Select-Object -First 1
            if (-not $match -or $match.Length -le 0) {
                throw "Expected .appxsym for architecture '$reqArch' missing from '$resolvedUpload'."
            }
            Write-Host "  [OK] Symbols in .msixupload: $($match.FullName) ($($match.Length) bytes)" -ForegroundColor Green
        }
    }
    finally {
        $uZip.Dispose()
    }
}

