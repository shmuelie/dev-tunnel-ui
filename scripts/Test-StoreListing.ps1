<#
.SYNOPSIS
    Validates Microsoft Store Partner Center listing metadata, release notes,
    privacy-policy parity, visual assets, trailers, and Package.appxmanifest alignment.

.DESCRIPTION
    Enforces Microsoft Store Partner Center MSIX submission requirements against
    store/listing.json and its referenced assets without requiring network access:
    - Text field presence, character limits, word counts (<= 21 total keyword words),
      no HTML/URLs in descriptions, no raw URLs in release notes, no leading bullets
      in features/hardware, and no implementation jargon in shopper-facing copy or
      release notes (exempting notesForCertification, minimumHardware, and
      recommendedHardware)
    - Exact PNG dimensions (via direct IHDR byte parsing) and file-size caps for
      the 7 Store artwork imageTypes, desktop screenshots (1..10), and all MSIX icons
    - Multi-size ICO ICONDIR header validation (app.ico + tray-*.ico)
    - MP4 container Fast Start (moov before mdat), file-size cap, unique 1920x1080
      thumbnails, PromotionalArt16x9 prerequisite, WebVTT caption headers, and
      optional ffprobe codec/profile/audio checks
    - Privacy policy parity between PRIVACY.md and store/privacy-policy.txt
    - Release notes existence, plain-text rule, and 1500-character Store limit
    - Cross-file consistency with Directory.Build.props and Package.appxmanifest
      (Identity Name/Publisher/Version, DisplayName, PublisherDisplayName,
      PhoneProductId, PhonePublisherId, uap17:UpdateWhileInUse=defer,
      TargetDeviceFamily, MinVersion, and App Execution Aliases)

    Pass -SelfTest to execute offline policy regression tests covering both
    valid fixtures and rejected violations.

    Compatible with both Windows PowerShell 5.1 and PowerShell 7.

.PARAMETER RepoRoot
    Repository root path. Defaults to the parent of scripts/.

.PARAMETER ListingPath
    Path to listing.json. Defaults to <RepoRoot>\store\listing.json.

.PARAMETER Version
    Expected release version (e.g. '1.0.0' or 'v1.0.0'). Defaults to <Version>
    in Directory.Build.props.

.PARAMETER ReleaseNotesPath
    Optional explicit path to the Store release notes file. Defaults to
    <RepoRoot>\store\release-notes\v<Version>.txt.

.PARAMETER SkipReleaseNotes
    Skip checking for store/release-notes/v<Version>.txt.

.PARAMETER AllowedJargonTerms
    Optional per-app domain allowlist of technology terms (for example '.NET' or
    'MSIX') permitted in shopper-facing Store copy when the app's user-facing
    domain directly targets that technology. Build and packaging internals
    (such as 'Native AOT', 'NAOT', 'PublishAot', 'self-contained', or '.appxsym')
    remain disallowed even if listed here.

.PARAMETER SelfTest
    Run built-in validation regression self-tests against temporary fixtures.

.EXAMPLE
    pwsh .\scripts\Test-StoreListing.ps1

.EXAMPLE
    pwsh .\scripts\Test-StoreListing.ps1 -SelfTest
#>
[CmdletBinding()]
param(
    [string] $RepoRoot,
    [string] $ListingPath,
    [string] $Version,
    [string] $ReleaseNotesPath,
    [switch] $SkipReleaseNotes,
    [string[]] $AllowedJargonTerms = @(),
    [switch] $SelfTest
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $RepoRoot) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
$RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path

function Read-PngDimensions {
    param([Parameter(Mandatory = $true)][string] $Path)
    $fs = [System.IO.File]::OpenRead($Path)
    try {
        if ($fs.Length -lt 24) {
            throw "File '$Path' is too small to be a valid PNG ($($fs.Length) bytes)."
        }
        $buf = New-Object byte[] 24
        $read = $fs.Read($buf, 0, 24)
        if ($read -ne 24) { throw "Could not read PNG header from '$Path'." }
        $sig = @(137, 80, 78, 71, 13, 10, 26, 10)
        for ($i = 0; $i -lt 8; $i++) {
            if ($buf[$i] -ne $sig[$i]) {
                throw "File '$Path' does not have a valid PNG signature."
            }
        }
        if ($buf[12] -ne 73 -or $buf[13] -ne 72 -or $buf[14] -ne 68 -or $buf[15] -ne 82) {
            throw "File '$Path' is missing the PNG IHDR chunk."
        }
        $width = ([int]$buf[16] -shl 24) -bor ([int]$buf[17] -shl 16) -bor ([int]$buf[18] -shl 8) -bor [int]$buf[19]
        $height = ([int]$buf[20] -shl 24) -bor ([int]$buf[21] -shl 16) -bor ([int]$buf[22] -shl 8) -bor [int]$buf[23]
        return [pscustomobject]@{
            Width  = $width
            Height = $height
            Bytes  = $fs.Length
        }
    } finally {
        $fs.Dispose()
    }
}

function Test-IcoHeader {
    param([Parameter(Mandatory = $true)][string] $Path)
    $fs = [System.IO.File]::OpenRead($Path)
    try {
        if ($fs.Length -lt 22) { throw "ICO file '$Path' is too small." }
        $buf = New-Object byte[] 6
        [void]$fs.Read($buf, 0, 6)
        $reserved = [int]$buf[0] -bor ([int]$buf[1] -shl 8)
        $type = [int]$buf[2] -bor ([int]$buf[3] -shl 8)
        $count = [int]$buf[4] -bor ([int]$buf[5] -shl 8)
        if ($reserved -ne 0 -or $type -ne 1 -or $count -lt 1) {
            throw "ICO file '$Path' has an invalid ICONDIR header (reserved=$reserved, type=$type, count=$count)."
        }
        return $count
    } finally {
        $fs.Dispose()
    }
}

function Read-Mp4TopLevelAtoms {
    param([Parameter(Mandatory = $true)][string] $Path)
    $fs = [System.IO.File]::OpenRead($Path)
    $atoms = [System.Collections.Generic.List[string]]::new()
    try {
        $hdr = New-Object byte[] 8
        $ext = New-Object byte[] 8
        while ($fs.Position + 8 -le $fs.Length) {
            $pos = $fs.Position
            $read = $fs.Read($hdr, 0, 8)
            if ($read -lt 8) { break }
            $size = ([uint64]$hdr[0] -shl 24) -bor ([uint64]$hdr[1] -shl 16) -bor ([uint64]$hdr[2] -shl 8) -bor [uint64]$hdr[3]
            $type = [System.Text.Encoding]::ASCII.GetString($hdr, 4, 4)
            $atoms.Add($type)
            if ($size -eq 0) {
                break
            } elseif ($size -eq 1) {
                if ($fs.Read($ext, 0, 8) -lt 8) { break }
                $size = ([uint64]$ext[0] -shl 56) -bor ([uint64]$ext[1] -shl 48) -bor ([uint64]$ext[2] -shl 40) -bor ([uint64]$ext[3] -shl 32) -bor
                        ([uint64]$ext[4] -shl 24) -bor ([uint64]$ext[5] -shl 16) -bor ([uint64]$ext[6] -shl 8) -bor [uint64]$ext[7]
            }
            if ($size -lt 8) { break }
            $next = $pos + [long]$size
            if ($next -gt $fs.Length -or $next -le $pos) { break }
            $fs.Position = $next
        }
        return [pscustomobject]@{
            Atoms = @($atoms)
            Bytes = $fs.Length
        }
    } finally {
        $fs.Dispose()
    }
}

function Resolve-RepoRelativePath {
    param(
        [Parameter(Mandatory = $true)][string] $Root,
        [Parameter(Mandatory = $true)][string] $RelativePath
    )
    if ([string]::IsNullOrWhiteSpace($RelativePath)) {
        throw 'Referenced asset path cannot be empty.'
    }
    if ([System.IO.Path]::IsPathRooted($RelativePath) -or $RelativePath -match '(^|[\\/])\.\.([\\/]|$)') {
        throw "Path '$RelativePath' must be a safe repository-relative path without '..'."
    }
    $normalized = $RelativePath -replace '/', '\'
    $full = [System.IO.Path]::GetFullPath((Join-Path $Root $normalized))
    $rootPrefix = $Root.TrimEnd('\') + '\'
    if (-not $full.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Path '$RelativePath' escapes repository root '$Root'."
    }
    return $full
}

function Get-NormalizedPolicyTokens {
    param([string] $Text)
    $t = $Text
    # Strip markdown links keeping label text, formatting markers, and punctuation
    $t = [regex]::Replace($t, '\[([^\]]+)\]\([^)]+\)', '$1')
    $t = $t -replace 'https?://\S+', ''
    $t = $t.ToLowerInvariant()
    $t = [regex]::Replace($t, '[^a-z0-9]+', ' ')
    $tokens = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($tok in ($t -split '\s+')) {
        if ($tok.Length -ge 4) {
            [void]$tokens.Add($tok)
        }
    }
    return $tokens
}

function Test-PrivacyPolicyParity {
    param(
        [Parameter(Mandatory = $true)][string] $MarkdownText,
        [Parameter(Mandatory = $true)][string] $PlainText
    )
    $mdTokens = Get-NormalizedPolicyTokens -Text $MarkdownText
    $txtTokens = Get-NormalizedPolicyTokens -Text $PlainText
    if ($mdTokens.Count -eq 0 -or $txtTokens.Count -eq 0) {
        return $false
    }
    $overlap = 0
    foreach ($tok in $txtTokens) {
        if ($mdTokens.Contains($tok)) { $overlap++ }
    }
    $ratio = $overlap / [double]$txtTokens.Count
    return ($ratio -ge 0.70)
}

function Get-WebVttCaptionText {
    param([AllowEmptyString()][string[]] $Lines)
    $cueLines = [System.Collections.Generic.List[string]]::new()
    $inNote = $false
    foreach ($line in @($Lines)) {
        $trimmed = if ($null -ne $line) { $line.Trim() } else { '' }
        if ($inNote) {
            if ([string]::IsNullOrWhiteSpace($trimmed)) { $inNote = $false }
            continue
        }
        if ([string]::IsNullOrWhiteSpace($trimmed)) { continue }
        if ($trimmed -match '^WEBVTT(\s|$)') { continue }
        if ($trimmed -match '^NOTE(\s|$)') { $inNote = $true; continue }
        if ($trimmed -match '^\d{2}:\d{2}(?::\d{2})?\.\d{3}\s+-->\s+\d{2}:\d{2}(?::\d{2})?\.\d{3}') { continue }
        $cueLines.Add($trimmed)
    }
    return ($cueLines -join "`n")
}

function Find-ImplementationJargonMatches {
    param(
        [AllowEmptyString()][string] $Text,
        [string[]] $AllowedTerms = @()
    )
    if ([string]::IsNullOrWhiteSpace($Text)) {
        return @()
    }

    $allowedSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($term in @($AllowedTerms)) {
        if (-not [string]::IsNullOrWhiteSpace($term)) {
            [void]$allowedSet.Add($term.Trim())
        }
    }

    # Build/compilation/packaging internals are always disallowed in shopper-facing copy.
    $rules = @(
        @{ Name = 'Native AOT';           Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])Native[\s-]+AOT(?![A-Za-z0-9])' },
        @{ Name = 'NAOT';                 Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])NAOT(?![A-Za-z0-9])' },
        @{ Name = 'AOT-compiled';         Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])AOT[\s-]+compiled(?![A-Za-z0-9])' },
        @{ Name = 'AOT';                  Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])AOT(?![A-Za-z0-9])' },
        @{ Name = 'PublishAot';           Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])PublishAot(?![A-Za-z0-9])' },
        @{ Name = 'IL trimming';          Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])IL[\s-]+trimm(?:ing|ed)(?![A-Za-z0-9])' },
        @{ Name = 'ReadyToRun';           Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])ReadyToRun(?![A-Za-z0-9])' },
        @{ Name = 'R2R';                  Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])R2R(?![A-Za-z0-9])' },
        @{ Name = 'self-contained';       Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])self[\s-]+contained(?![A-Za-z0-9])' },
        @{ Name = 'msixbundle';           Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])msixbundle(?![A-Za-z0-9])' },
        @{ Name = 'msixupload';           Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])msixupload(?![A-Za-z0-9])' },
        @{ Name = '.appxsym';             Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])\.appxsym(?![A-Za-z0-9])' },
        @{ Name = 'Package.appxmanifest'; Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])Package\.appxmanifest(?![A-Za-z0-9])' },
        @{ Name = 'PDB';                  Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])PDBs?(?![A-Za-z0-9])' },
        @{ Name = 'source generator';     Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])source[\s-]+generators?(?![A-Za-z0-9])' },
        @{ Name = 'CI/CD';                Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])CI/CD(?![A-Za-z0-9])' },
        @{ Name = 'GitHub Actions';       Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])GitHub\s+Actions(?![A-Za-z0-9])' },
        @{ Name = 'JSON Schema';          Allowlistable = $false; Family = '';        Pattern = '(?i)(?<![A-Za-z0-9])JSON\s+Schema(?![A-Za-z0-9])' },
        # Stack/framework/packaging terms: disallowed by default, optionally allowlistable per app domain.
        @{ Name = 'WinUI';                Allowlistable = $true;  Family = 'WinUI';   Pattern = '(?i)(?<![A-Za-z0-9])WinUI(?:\s*\d+)?(?![A-Za-z0-9])' },
        @{ Name = 'Windows App SDK';      Allowlistable = $true;  Family = 'WinUI';   Pattern = '(?i)(?<![A-Za-z0-9])Windows\s+App\s+SDK(?![A-Za-z0-9])' },
        @{ Name = 'WinAppSDK';            Allowlistable = $true;  Family = 'WinUI';   Pattern = '(?i)(?<![A-Za-z0-9])WinAppSDK(?![A-Za-z0-9])' },
        @{ Name = '.NET SDK';             Allowlistable = $true;  Family = '.NET';    Pattern = '(?i)(?<![A-Za-z0-9])\.NET\s+SDK(?![A-Za-z0-9])' },
        @{ Name = '.NET';                 Allowlistable = $true;  Family = '.NET';    Pattern = '(?i)(?<![A-Za-z0-9])\.NET\s*\d+(?:\.\d+)?(?![A-Za-z0-9])' },
        @{ Name = 'MSIX';                 Allowlistable = $true;  Family = 'MSIX';    Pattern = '(?i)(?<![A-Za-z0-9])MSIX(?![A-Za-z0-9])' },
        @{ Name = 'WPF';                  Allowlistable = $true;  Family = 'WPF';     Pattern = '(?i)(?<![A-Za-z0-9])WPF(?![A-Za-z0-9])' },
        @{ Name = 'WinForms';             Allowlistable = $true;  Family = 'WinForms'; Pattern = '(?i)(?<![A-Za-z0-9])WinForms(?![A-Za-z0-9])' },
        @{ Name = 'Electron';             Allowlistable = $true;  Family = 'Electron'; Pattern = '(?i)(?<![A-Za-z0-9])Electron(?![A-Za-z0-9])' },
        @{ Name = 'P/Invoke';             Allowlistable = $true;  Family = 'P/Invoke'; Pattern = '(?i)(?<![A-Za-z0-9])P/Invoke(?![A-Za-z0-9])' },
        @{ Name = 'CsWinRT';              Allowlistable = $true;  Family = 'CsWinRT'; Pattern = '(?i)(?<![A-Za-z0-9])CsWinRT(?![A-Za-z0-9])' },
        @{ Name = 'Mica';                 Allowlistable = $true;  Family = 'Mica';    Pattern = '(?i)(?<![A-Za-z0-9])Mica(?![A-Za-z0-9])' }
    )

    $hits = [System.Collections.Generic.List[string]]::new()
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($rule in $rules) {
        $matches = [regex]::Matches($Text, $rule.Pattern)
        foreach ($m in $matches) {
            $val = $m.Value.Trim()
            if ($rule.Allowlistable) {
                if ($allowedSet.Contains($val) -or $allowedSet.Contains($rule.Name) -or ($rule.Family -and $allowedSet.Contains($rule.Family))) {
                    continue
                }
            }
            if ($seen.Add($val)) {
                $hits.Add($val)
            }
        }
    }
    return @($hits)
}

function Invoke-StoreListingValidation {
    param(
        [Parameter(Mandatory = $true)][string] $Root,
        [Parameter(Mandatory = $true)][string] $ListingFile,
        [string] $ExpectedVersion,
        [string] $ExplicitReleaseNotesPath,
        [string[]] $DomainAllowedJargon = @(),
        [switch] $NoReleaseNotes,
        [switch] $SkipFfprobe
    )

    $errors = [System.Collections.Generic.List[string]]::new()
    $warnings = [System.Collections.Generic.List[string]]::new()

    function Add-Failure([string] $Msg) { $errors.Add($Msg) }
    function Add-Warn([string] $Msg) { $warnings.Add($Msg) }
    function Assert-NoImplementationJargon([string] $FieldLabel, [AllowEmptyString()][string] $Text) {
        $found = @(Find-ImplementationJargonMatches -Text $Text -AllowedTerms $DomainAllowedJargon)
        if ($found.Count -gt 0) {
            Add-Failure "$FieldLabel contains implementation jargon disallowed in shopper-facing Store copy: $($found -join ', ')."
        }
    }

    if (-not (Test-Path -LiteralPath $ListingFile -PathType Leaf)) {
        throw "Store listing file not found at '$ListingFile'."
    }

    $listing = [System.IO.File]::ReadAllText($ListingFile, [System.Text.Encoding]::UTF8) | ConvertFrom-Json

    if ($listing.schemaVersion -ne 1) {
        Add-Failure "listing.json schemaVersion must be 1 (got '$($listing.schemaVersion)')."
    }

    if ([string]$listing.product.storeProductId -notmatch '^[A-Z0-9]{12}$') {
        Add-Failure "product.storeProductId must be a 12-character Partner Center Store ID (got '$($listing.product.storeProductId)')."
    }

    if ($ExpectedVersion) {
        $ExpectedVersion = $ExpectedVersion.TrimStart('v', 'V')
    }

    # --- Read Directory.Build.props version & Package.appxmanifest -----------
    $propsPath = Join-Path $Root 'Directory.Build.props'
    $manifestPath = Join-Path $Root 'src\DevTunnelUi.App\Package.appxmanifest'
    if (-not (Test-Path -LiteralPath $propsPath -PathType Leaf)) {
        Add-Failure "Directory.Build.props not found: $propsPath"
    } else {
        $vNode = Select-Xml -Path $propsPath -XPath '//PropertyGroup/Version' | Select-Object -First 1
        if (-not $vNode -or [string]::IsNullOrWhiteSpace($vNode.Node.InnerText)) {
            Add-Failure "Could not read <Version> from $propsPath."
        } else {
            $propsVersion = $vNode.Node.InnerText.Trim()
            if (-not $ExpectedVersion) {
                $ExpectedVersion = $propsVersion
            } elseif ($ExpectedVersion -ne $propsVersion) {
                Add-Failure "Expected version '$ExpectedVersion' does not match Directory.Build.props <Version>$propsVersion</Version>."
            }
        }
    }

    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
        Add-Failure "Manifest not found: $manifestPath"
    } else {
        $ns = @{
            m       = 'http://schemas.microsoft.com/appx/manifest/foundation/windows10'
            uap     = 'http://schemas.microsoft.com/appx/manifest/uap/windows10'
            uap5    = 'http://schemas.microsoft.com/appx/manifest/uap/windows10/5'
            uap17   = 'http://schemas.microsoft.com/appx/manifest/uap/windows10/17'
            desktop = 'http://schemas.microsoft.com/appx/manifest/desktop/windows10'
            mp      = 'http://schemas.microsoft.com/appx/2014/phone/manifest'
        }
        $identityNode = Select-Xml -Path $manifestPath -Namespace $ns -XPath '/m:Package/m:Identity' | Select-Object -First 1
        $propsNode = Select-Xml -Path $manifestPath -Namespace $ns -XPath '/m:Package/m:Properties' | Select-Object -First 1
        $phoneNode = Select-Xml -Path $manifestPath -Namespace $ns -XPath '/m:Package/mp:PhoneIdentity' | Select-Object -First 1
        $tdfNode = Select-Xml -Path $manifestPath -Namespace $ns -XPath '/m:Package/m:Dependencies/m:TargetDeviceFamily' | Select-Object -First 1
        $updateWhileInUseNode = Select-Xml -Path $manifestPath -Namespace $ns -XPath '/m:Package/m:Properties/uap17:UpdateWhileInUse' | Select-Object -First 1
        $aliasNodes = @(Select-Xml -Path $manifestPath -Namespace $ns -XPath '//uap5:ExecutionAlias')

        if ($identityNode) {
            $mName = $identityNode.Node.GetAttribute('Name').Trim()
            $mPub = $identityNode.Node.GetAttribute('Publisher').Trim()
            $mVer = $identityNode.Node.GetAttribute('Version').Trim()
            if ($mName -cne $listing.product.packageIdentityName) {
                Add-Failure "Package.appxmanifest Identity Name '$mName' does not match listing.json '$($listing.product.packageIdentityName)'."
            }
            if ($mPub -cne $listing.product.publisher) {
                Add-Failure "Package.appxmanifest Publisher '$mPub' does not match listing.json '$($listing.product.publisher)'."
            }
            if ($ExpectedVersion -and $mVer -cne "$ExpectedVersion.0") {
                Add-Failure "Package.appxmanifest Identity Version '$mVer' does not match expected '$ExpectedVersion.0'."
            }
        } else {
            Add-Failure 'Package.appxmanifest is missing <Identity>.'
        }

        if ($propsNode) {
            $dnNode = Select-Xml -Path $manifestPath -Namespace $ns -XPath '/m:Package/m:Properties/m:DisplayName' | Select-Object -First 1
            $pdnNode = Select-Xml -Path $manifestPath -Namespace $ns -XPath '/m:Package/m:Properties/m:PublisherDisplayName' | Select-Object -First 1
            if ($dnNode -and $dnNode.Node.InnerText.Trim() -cne $listing.product.manifestDisplayName) {
                Add-Failure "Manifest DisplayName '$($dnNode.Node.InnerText.Trim())' does not match listing.json '$($listing.product.manifestDisplayName)'."
            }
            if ($pdnNode -and $pdnNode.Node.InnerText.Trim() -cne $listing.product.publisherDisplayName) {
                Add-Failure "Manifest PublisherDisplayName '$($pdnNode.Node.InnerText.Trim())' does not match listing.json '$($listing.product.publisherDisplayName)'."
            }
        }

        if (-not $updateWhileInUseNode -or $updateWhileInUseNode.Node.InnerText.Trim() -cne 'defer') {
            Add-Failure 'Package.appxmanifest must declare <uap17:UpdateWhileInUse>defer</uap17:UpdateWhileInUse> under <Properties>.'
        }

        if (-not $phoneNode) {
            Add-Failure 'Package.appxmanifest is missing <mp:PhoneIdentity>.'
        } else {
            $mPhoneProd = $phoneNode.Node.GetAttribute('PhoneProductId').Trim()
            $mPhonePub = $phoneNode.Node.GetAttribute('PhonePublisherId').Trim()
            if ($mPhoneProd -eq '00000000-0000-0000-0000-000000000000' -or $mPhoneProd -cne $listing.product.phoneProductId) {
                Add-Failure "Manifest PhoneProductId '$mPhoneProd' must be non-zero and match listing.json '$($listing.product.phoneProductId)'."
            }
            if ($mPhonePub -eq '00000000-0000-0000-0000-000000000000' -or $mPhonePub -cne $listing.product.phonePublisherId) {
                Add-Failure "Manifest PhonePublisherId '$mPhonePub' must be non-zero and match listing.json '$($listing.product.phonePublisherId)'."
            }
            if ($listing.product.publisher -match '^CN=(.+)$' -and -not $mPhonePub.Equals($Matches[1], [System.StringComparison]::OrdinalIgnoreCase)) {
                Add-Failure "Manifest PhonePublisherId '$mPhonePub' must match Identity Publisher GUID '$($Matches[1])'."
            }
        }

        if ($tdfNode) {
            if ($tdfNode.Node.GetAttribute('Name') -cne $listing.product.targetDeviceFamily) {
                Add-Failure "Manifest TargetDeviceFamily '$($tdfNode.Node.GetAttribute('Name'))' does not match listing.json '$($listing.product.targetDeviceFamily)'."
            }
            if ($tdfNode.Node.GetAttribute('MinVersion') -cne $listing.product.minOsVersion) {
                Add-Failure "Manifest MinVersion '$($tdfNode.Node.GetAttribute('MinVersion'))' does not match listing.json '$($listing.product.minOsVersion)'."
            }
        } else {
            Add-Failure 'Package.appxmanifest is missing <TargetDeviceFamily>.'
        }

        $manifestAliases = @($aliasNodes | ForEach-Object { $_.Node.GetAttribute('Alias').Trim().ToLowerInvariant() } | Sort-Object -Unique)
        $listingAliases = @($listing.properties.appExtensions | Where-Object { $_.category -eq 'windows.appExecutionAlias' } | ForEach-Object { ([string]$_.value).Trim().ToLowerInvariant() } | Sort-Object -Unique)
        if (($manifestAliases -join ',') -ne ($listingAliases -join ',')) {
            Add-Failure "Manifest execution aliases ($($manifestAliases -join ', ')) do not match listing.json appExtensions ($($listingAliases -join ', '))."
        }
    }

    # --- Validate MSIX package icons & SVG master ----------------------------
    $msixImagesDir = Join-Path $Root 'src\DevTunnelUi.App\Assets'
    $expectedMsixPngs = @(
        @{ File = 'StoreLogo.png';             W = 50;   H = 50 },
        @{ File = 'StoreLogo.scale-125.png';   W = 63;   H = 63 },
        @{ File = 'StoreLogo.scale-150.png';   W = 75;   H = 75 },
        @{ File = 'StoreLogo.scale-200.png';   W = 100;  H = 100 },
        @{ File = 'StoreLogo.scale-400.png';   W = 200;  H = 200 },
        @{ File = 'Square44x44Logo.png';           W = 44;  H = 44 },
        @{ File = 'Square44x44Logo.scale-125.png'; W = 55;  H = 55 },
        @{ File = 'Square44x44Logo.scale-150.png'; W = 66;  H = 66 },
        @{ File = 'Square44x44Logo.scale-200.png'; W = 88;  H = 88 },
        @{ File = 'Square44x44Logo.scale-400.png'; W = 176; H = 176 },
        @{ File = 'Square71x71Logo.png';           W = 71;  H = 71 },
        @{ File = 'AppLogo.png';                   W = 96;  H = 96 },
        @{ File = 'Square150x150Logo.png';           W = 150; H = 150 },
        @{ File = 'Square150x150Logo.scale-125.png'; W = 188; H = 188 },
        @{ File = 'Square150x150Logo.scale-150.png'; W = 225; H = 225 },
        @{ File = 'Square150x150Logo.scale-200.png'; W = 300; H = 300 },
        @{ File = 'Square150x150Logo.scale-400.png'; W = 600; H = 600 },
        @{ File = 'Square310x310Logo.png';         W = 310;  H = 310 },
        @{ File = 'Wide310x150Logo.png';           W = 310;  H = 150 },
        @{ File = 'Wide310x150Logo.scale-125.png'; W = 388;  H = 188 },
        @{ File = 'Wide310x150Logo.scale-150.png'; W = 465;  H = 225 },
        @{ File = 'Wide310x150Logo.scale-200.png'; W = 620;  H = 300 },
        @{ File = 'Wide310x150Logo.scale-400.png'; W = 1240; H = 600 },
        @{ File = 'SplashScreen.png';              W = 620;  H = 300 }
    )
    foreach ($ts in @(16, 24, 32, 48, 256)) {
        $expectedMsixPngs += @{ File = "Square44x44Logo.targetsize-$ts.png"; W = $ts; H = $ts }
        $expectedMsixPngs += @{ File = "Square44x44Logo.targetsize-${ts}_altform-unplated.png"; W = $ts; H = $ts }
        $expectedMsixPngs += @{ File = "Square44x44Logo.targetsize-${ts}_altform-lightunplated.png"; W = $ts; H = $ts }
    }
    foreach ($spec in $expectedMsixPngs) {
        $p = Join-Path $msixImagesDir $spec.File
        if (-not (Test-Path -LiteralPath $p -PathType Leaf)) {
            Add-Failure "Missing MSIX package image: src/DevTunnelUi.App/Assets/$($spec.File)"
            continue
        }
        try {
            $dim = Read-PngDimensions -Path $p
            if ($dim.Width -ne $spec.W -or $dim.Height -ne $spec.H) {
                Add-Failure "MSIX image '$($spec.File)' is $($dim.Width)x$($dim.Height); expected $($spec.W)x$($spec.H)."
            }
        } catch {
            Add-Failure $_.Exception.Message
        }
    }

    foreach ($icoFile in @('app.ico', 'tray-idle.ico', 'tray-active.ico', 'tray-warning.ico')) {
        $icoPath = Join-Path $msixImagesDir $icoFile
        if (-not (Test-Path -LiteralPath $icoPath -PathType Leaf)) {
            Add-Failure "Missing application/tray icon: src/DevTunnelUi.App/Assets/$icoFile"
        } else {
            try { [void](Test-IcoHeader -Path $icoPath) } catch { Add-Failure $_.Exception.Message }
        }
    }

    $svgPath = Resolve-RepoRelativePath -Root $Root -RelativePath 'assets/logo.svg'
    if (-not (Test-Path -LiteralPath $svgPath -PathType Leaf)) {
        Add-Failure 'Missing vector icon master: assets/logo.svg'
    }

    # --- Validate App Properties & Privacy Policy Parity ---------------------
    $props = $listing.properties
    if ([string]::IsNullOrWhiteSpace($props.applicationCategory)) {
        Add-Failure 'properties.applicationCategory is required.'
    }
    foreach ($urlField in @('websiteUrl', 'supportUrl', 'privacyPolicyUrl')) {
        $u = [string]$props.$urlField
        if ([string]::IsNullOrWhiteSpace($u) -or $u -notmatch '^https://') {
            Add-Failure "properties.$urlField must be a valid https:// URL (got '$u')."
        }
    }

    $ppText = $null
    if (-not [string]::IsNullOrWhiteSpace($props.privacyPolicyFile)) {
        try {
            $ppFull = Resolve-RepoRelativePath -Root $Root -RelativePath ([string]$props.privacyPolicyFile)
            if (-not (Test-Path -LiteralPath $ppFull -PathType Leaf)) {
                Add-Failure "Privacy policy file not found: $($props.privacyPolicyFile)"
            } else {
                $ppText = [System.IO.File]::ReadAllText($ppFull, [System.Text.Encoding]::UTF8)
                if ([string]::IsNullOrWhiteSpace($ppText)) {
                    Add-Failure "Privacy policy file '$($props.privacyPolicyFile)' is empty."
                }
            }
        } catch {
            Add-Failure $_.Exception.Message
        }
    } else {
        Add-Failure 'properties.privacyPolicyFile is required.'
    }

    $rootPrivacy = Join-Path $Root 'PRIVACY.md'
    if (-not (Test-Path -LiteralPath $rootPrivacy -PathType Leaf)) {
        Add-Failure 'Public privacy policy page PRIVACY.md is missing.'
    } else {
        $mdPrivacy = [System.IO.File]::ReadAllText($rootPrivacy, [System.Text.Encoding]::UTF8)
        if ([string]::IsNullOrWhiteSpace($mdPrivacy)) {
            Add-Failure 'Public privacy policy page PRIVACY.md is empty.'
        } elseif (-not [string]::IsNullOrWhiteSpace($ppText)) {
            if (-not (Test-PrivacyPolicyParity -MarkdownText $mdPrivacy -PlainText $ppText)) {
                Add-Failure "Privacy policy content drift detected between PRIVACY.md and $($props.privacyPolicyFile)."
            }
        }
    }

    # --- Validate Notes for Certification ------------------------------------
    if ([string]::IsNullOrWhiteSpace($listing.notesForCertification)) {
        Add-Failure 'notesForCertification is required.'
    } else {
        foreach ($cap in @($props.capabilities)) {
            if ($listing.notesForCertification -notmatch [regex]::Escape([string]$cap)) {
                Add-Failure "notesForCertification must justify declared capability '$cap'."
            }
        }
        if ($listing.notesForCertification -notmatch 'How to test') {
            Add-Failure 'notesForCertification must include concrete tester instructions (How to test).'
        }
    }

    # --- Validate Release Notes ("What's new") -------------------------------
    $releaseNotesText = $null
    if (-not $NoReleaseNotes) {
        $rnPath = if ($ExplicitReleaseNotesPath) {
            $ExplicitReleaseNotesPath
        } elseif ($ExpectedVersion) {
            Join-Path $Root "store\release-notes\v$ExpectedVersion.txt"
        } else {
            $null
        }
        if (-not $rnPath -or -not (Test-Path -LiteralPath $rnPath -PathType Leaf)) {
            Add-Failure "Store release notes file not found for version '$ExpectedVersion': $rnPath"
        } else {
            $releaseNotesText = ([System.IO.File]::ReadAllText($rnPath, [System.Text.Encoding]::UTF8)) -replace "`r", ''
            $trimmedRn = $releaseNotesText.Trim()
            if ([string]::IsNullOrWhiteSpace($trimmedRn)) {
                Add-Failure "Store release notes '$rnPath' are empty."
            } else {
                if ($trimmedRn.Length -gt 1500) {
                    Add-Failure "Store release notes '$rnPath' are $($trimmedRn.Length) chars (Partner Center limit: 1500)."
                }
                if ($trimmedRn -match '(?m)^#{1,6}\s' -or $trimmedRn -match '\*\*[^*]+\*\*') {
                    Add-Failure "Store release notes '$rnPath' must be plain text without Markdown headings or bold syntax."
                }
                if ($trimmedRn -match '(?i)(https?://|\bwww\.)') {
                    Add-Failure "Store release notes '$rnPath' must not contain raw URLs (Partner Center does not linkify release notes)."
                }
                Assert-NoImplementationJargon -FieldLabel "Store release notes '$rnPath'" -Text $trimmedRn
            }
        }
    }

    # --- Validate Localized Listings -----------------------------------------
    $localeProps = @($listing.listings.PSObject.Properties)
    if ($localeProps.Count -lt 1) {
        Add-Failure 'listings must contain at least one language entry (e.g. en-US).'
    }

    $maxImageBytes = 50 * 1024 * 1024
    $maxTrailerBytes = [long]2 * 1024 * 1024 * 1024
    $maxVttBytes = 50 * 1024 * 1024
    $ffprobeCmd = if (-not $SkipFfprobe) { Get-Command ffprobe -ErrorAction SilentlyContinue } else { $null }

    $exactDims = @{
        'Icon'                      = @('300x300')
        'StoreLogo9x16'             = @('720x1080', '1440x2160')
        'StoreLogoSquare'           = @('1080x1080', '2160x2160')
        'PromotionalArt16x9'        = @('1920x1080', '3840x2160')
        'SquareIcon358X358'         = @('358x358')
        'BackgroundImage1000X800'   = @('1000x800')
        'PromotionalArtwork414X180' = @('414x180')
    }

    foreach ($locProp in $localeProps) {
        $loc = $locProp.Name
        $entry = $locProp.Value

        if ([string]::IsNullOrWhiteSpace($entry.title) -or $entry.title.Length -gt 200) {
            Add-Failure "[$loc] title must be 1..200 characters."
        }
        if ($entry.shortTitle -and $entry.shortTitle.Length -gt 50) {
            Add-Failure "[$loc] shortTitle is $($entry.shortTitle.Length) chars (limit: 50)."
        }
        if ($entry.sortTitle -and $entry.sortTitle.Length -gt 255) {
            Add-Failure "[$loc] sortTitle is $($entry.sortTitle.Length) chars (limit: 255)."
        }
        if ($entry.PSObject.Properties['voiceTitle'] -and $entry.voiceTitle -and $entry.voiceTitle.Length -gt 255) {
            Add-Failure "[$loc] voiceTitle is $($entry.voiceTitle.Length) chars (limit: 255)."
        }

        if ($entry.shortDescription) {
            if ($entry.shortDescription.Length -gt 1000) {
                Add-Failure "[$loc] shortDescription is $($entry.shortDescription.Length) chars (limit: 1000)."
            } elseif ($entry.shortDescription.Length -gt 270) {
                Add-Warn "[$loc] shortDescription is $($entry.shortDescription.Length) chars (Partner Center recommends <= 270 to avoid truncation)."
            }
            Assert-NoImplementationJargon -FieldLabel "[$loc] shortDescription" -Text ([string]$entry.shortDescription)
        }

        if ([string]::IsNullOrWhiteSpace($entry.description)) {
            Add-Failure "[$loc] description is required."
        } else {
            if ($entry.description.Length -gt 10000) {
                Add-Failure "[$loc] description is $($entry.description.Length) chars (limit: 10000)."
            }
            if ($entry.description -match '<[a-zA-Z/][^>]*>') {
                Add-Failure "[$loc] description must be plain text without HTML tags."
            }
            if ($entry.description -match '(?i)(https?://|\bwww\.)') {
                Add-Failure "[$loc] description must not contain URLs (use Properties website/support/privacy URL fields instead)."
            }
            Assert-NoImplementationJargon -FieldLabel "[$loc] description" -Text ([string]$entry.description)
        }

        # Features: 1..20 items, <= 200 chars each, no leading bullet
        $features = @($entry.features)
        if ($features.Count -lt 1 -or $features.Count -gt 20) {
            Add-Failure "[$loc] features must have 1..20 items (got $($features.Count))."
        }
        for ($i = 0; $i -lt $features.Count; $i++) {
            $f = [string]$features[$i]
            if ([string]::IsNullOrWhiteSpace($f)) {
                Add-Failure "[$loc] features[$i] cannot be empty."
            } elseif ($f.Length -gt 200) {
                Add-Failure "[$loc] features[$i] is $($f.Length) chars (limit: 200)."
            }
            if ($f -match '^\s*[-*\u2022]\s+') {
                Add-Failure "[$loc] features[$i] must not include a leading bullet character (Partner Center adds bullets automatically)."
            }
            Assert-NoImplementationJargon -FieldLabel "[$loc] features[$i]" -Text $f
        }

        # Keywords: 1..7 unique items, <= 40 chars each, <= 21 total words
        $keywords = @($entry.keywords)
        if ($keywords.Count -lt 1 -or $keywords.Count -gt 7) {
            Add-Failure "[$loc] keywords must have 1..7 items (got $($keywords.Count))."
        }
        $totalKeywordWords = 0
        $seenKeywords = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
        for ($i = 0; $i -lt $keywords.Count; $i++) {
            $kw = ([string]$keywords[$i]).Trim()
            if ([string]::IsNullOrWhiteSpace($kw)) {
                Add-Failure "[$loc] keywords[$i] cannot be empty."
                continue
            }
            if ($kw.Length -gt 40) {
                Add-Failure "[$loc] keywords[$i] '$kw' is $($kw.Length) chars (limit: 40)."
            }
            if (-not $seenKeywords.Add($kw)) {
                Add-Failure "[$loc] Duplicate keyword '$kw'."
            }
            Assert-NoImplementationJargon -FieldLabel "[$loc] keywords[$i]" -Text $kw
            $words = @($kw -split '\s+' | Where-Object { $_ -ne '' })
            $totalKeywordWords += $words.Count
        }
        if ($totalKeywordWords -gt 21) {
            Add-Failure "[$loc] keywords use $totalKeywordWords separate words across all entries (Partner Center limit: 21)."
        }

        if ($entry.copyrightAndTrademarkInfo -and $entry.copyrightAndTrademarkInfo.Length -gt 200) {
            Add-Failure "[$loc] copyrightAndTrademarkInfo is $($entry.copyrightAndTrademarkInfo.Length) chars (limit: 200)."
        }
        if ($entry.licenseTerms -and $entry.licenseTerms.Length -gt 10000) {
            Add-Failure "[$loc] licenseTerms is $($entry.licenseTerms.Length) chars (limit: 10000)."
        }

        foreach ($hwField in @('minimumHardware', 'recommendedHardware')) {
            $hwItems = @($entry.$hwField)
            if ($hwItems.Count -gt 11) {
                Add-Failure "[$loc] $hwField has $($hwItems.Count) items (limit: 11)."
            }
            for ($i = 0; $i -lt $hwItems.Count; $i++) {
                $h = [string]$hwItems[$i]
                if ([string]::IsNullOrWhiteSpace($h)) {
                    Add-Failure "[$loc] ${hwField}[$i] cannot be empty."
                } elseif ($h.Length -gt 200) {
                    Add-Failure "[$loc] ${hwField}[$i] is $($h.Length) chars (limit: 200)."
                }
                if ($h -match '^\s*[-*\u2022]\s+') {
                    Add-Failure "[$loc] ${hwField}[$i] must not include a leading bullet."
                }
            }
        }

        # Images
        $images = @($entry.images)
        $screenshotCount = 0
        $hasSuperHero = $false
        $seenImageKeys = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)

        foreach ($img in $images) {
            $imgType = [string]$img.imageType
            $imgRel = [string]$img.file
            $imgKey = "${imgType}|${imgRel}"
            if (-not $seenImageKeys.Add($imgKey)) {
                Add-Failure "[$loc] Duplicate image entry for type '$imgType' and file '$imgRel'."
            }
            if ($img.description -and $img.description.Length -gt 200) {
                Add-Failure "[$loc] Image caption for '$imgRel' is $($img.description.Length) chars (limit: 200)."
            }
            if ($img.description) {
                Assert-NoImplementationJargon -FieldLabel "[$loc] image caption '$imgRel'" -Text ([string]$img.description)
            }
            try {
                $imgPath = Resolve-RepoRelativePath -Root $Root -RelativePath $imgRel
            } catch {
                Add-Failure "[$loc] $($_.Exception.Message)"
                continue
            }
            if (-not (Test-Path -LiteralPath $imgPath -PathType Leaf)) {
                Add-Failure "[$loc] Missing image asset '$imgRel' ($imgType)."
                continue
            }
            try {
                $dim = Read-PngDimensions -Path $imgPath
            } catch {
                Add-Failure "[$loc] $($_.Exception.Message)"
                continue
            }
            if ($dim.Bytes -gt $maxImageBytes) {
                Add-Failure "[$loc] Image '$imgRel' exceeds 50 MB Partner Center limit ($($dim.Bytes) bytes)."
            }

            if ($imgType -eq 'Screenshot') {
                $screenshotCount++
                $landscapeOk = ($dim.Width -ge 1366 -and $dim.Height -ge 768 -and $dim.Width -le 3840 -and $dim.Height -le 2160)
                $portraitOk = ($dim.Width -ge 768 -and $dim.Height -ge 1366 -and $dim.Width -le 2160 -and $dim.Height -le 3840)
                if (-not ($landscapeOk -or $portraitOk)) {
                    Add-Failure "[$loc] Desktop screenshot '$imgRel' is $($dim.Width)x$($dim.Height); must be >= 1366x768 and <= 3840x2160."
                }
            } elseif ($exactDims.ContainsKey($imgType)) {
                $actual = "$($dim.Width)x$($dim.Height)"
                if ($actual -notin $exactDims[$imgType]) {
                    Add-Failure "[$loc] Image '$imgRel' ($imgType) is $actual; expected one of: $($exactDims[$imgType] -join ', ')."
                }
                if ($imgType -eq 'PromotionalArt16x9') {
                    $hasSuperHero = $true
                }
            } else {
                Add-Failure "[$loc] Unsupported imageType '$imgType' for '$imgRel'."
            }
        }

        if ($screenshotCount -lt 1 -or $screenshotCount -gt 10) {
            Add-Failure "[$loc] Desktop screenshots count must be 1..10 (got $screenshotCount)."
        }

        # Trailers
        $trailers = @($entry.trailers)
        if ($trailers.Count -gt 15) {
            Add-Failure "[$loc] trailers count is $($trailers.Count) (limit: 15)."
        }
        if ($trailers.Count -gt 0 -and -not $hasSuperHero) {
            Add-Failure "[$loc] Trailers require a 16:9 Super Hero Art image (PromotionalArt16x9) to display at the top of the Store listing."
        }
        $seenThumbnails = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)

        foreach ($tr in $trailers) {
            if ([string]::IsNullOrWhiteSpace($tr.title) -or $tr.title.Length -gt 255) {
                Add-Failure "[$loc] Trailer title must be 1..255 characters."
            } else {
                Assert-NoImplementationJargon -FieldLabel "[$loc] trailer title '$($tr.videoFile)'" -Text ([string]$tr.title)
            }
            if ($tr.thumbnailDescription -and $tr.thumbnailDescription.Length -gt 200) {
                Add-Failure "[$loc] Trailer thumbnailDescription exceeds 200 characters."
            }
            if ($tr.thumbnailDescription) {
                Assert-NoImplementationJargon -FieldLabel "[$loc] trailer thumbnailDescription '$($tr.videoFile)'" -Text ([string]$tr.thumbnailDescription)
            }
            if (-not $seenThumbnails.Add([string]$tr.thumbnailFile)) {
                Add-Failure "[$loc] Each trailer must use a distinct thumbnail image ('$($tr.thumbnailFile)' reused)."
            }

            try {
                $thumbPath = Resolve-RepoRelativePath -Root $Root -RelativePath ([string]$tr.thumbnailFile)
                if (-not (Test-Path -LiteralPath $thumbPath -PathType Leaf)) {
                    Add-Failure "[$loc] Missing trailer thumbnail '$($tr.thumbnailFile)'."
                } else {
                    $tdim = Read-PngDimensions -Path $thumbPath
                    if ($tdim.Width -ne 1920 -or $tdim.Height -ne 1080) {
                        Add-Failure "[$loc] Trailer thumbnail '$($tr.thumbnailFile)' is $($tdim.Width)x$($tdim.Height); must be 1920x1080."
                    }
                    if ($tdim.Bytes -gt $maxImageBytes) {
                        Add-Failure "[$loc] Trailer thumbnail '$($tr.thumbnailFile)' exceeds 50 MB."
                    }
                }
            } catch {
                Add-Failure "[$loc] $($_.Exception.Message)"
            }

            try {
                $vidPath = Resolve-RepoRelativePath -Root $Root -RelativePath ([string]$tr.videoFile)
                if (-not (Test-Path -LiteralPath $vidPath -PathType Leaf)) {
                    Add-Failure "[$loc] Missing trailer video '$($tr.videoFile)'."
                } else {
                    $ext = [System.IO.Path]::GetExtension($vidPath).ToLowerInvariant()
                    if ($ext -notin @('.mp4', '.mov')) {
                        Add-Failure "[$loc] Trailer video '$($tr.videoFile)' must be .mp4 or .mov."
                    }
                    $mp4 = Read-Mp4TopLevelAtoms -Path $vidPath
                    if ($mp4.Bytes -gt $maxTrailerBytes) {
                        Add-Failure "[$loc] Trailer video '$($tr.videoFile)' exceeds 2 GB."
                    }
                    if ($ext -eq '.mp4') {
                        if ('ftyp' -notin $mp4.Atoms) {
                            Add-Failure "[$loc] Trailer MP4 '$($tr.videoFile)' is missing 'ftyp' container atom."
                        }
                        $moovIdx = [Array]::IndexOf($mp4.Atoms, 'moov')
                        $mdatIdx = [Array]::IndexOf($mp4.Atoms, 'mdat')
                        if ($moovIdx -lt 0) {
                            Add-Failure "[$loc] Trailer MP4 '$($tr.videoFile)' is missing 'moov' atom."
                        } elseif ($mdatIdx -ge 0 -and $moovIdx -gt $mdatIdx) {
                            Add-Failure "[$loc] Trailer MP4 '$($tr.videoFile)' is not Fast Start (moov atom must precede mdat)."
                        }
                    }

                    if ($ffprobeCmd) {
                        $probeJson = & $ffprobeCmd.Source -v error -show_entries stream=codec_type,codec_name,codec_tag_string,profile,width,height,pix_fmt,field_order,sample_rate,channels -of json $vidPath
                        if ($LASTEXITCODE -ne 0) {
                            Add-Failure "[$loc] ffprobe failed inspecting '$($tr.videoFile)'."
                        } else {
                            $probe = $probeJson | ConvertFrom-Json
                            $vStream = @($probe.streams | Where-Object { $_.codec_type -eq 'video' }) | Select-Object -First 1
                            $aStream = @($probe.streams | Where-Object { $_.codec_type -eq 'audio' }) | Select-Object -First 1
                            if (-not $vStream) {
                                Add-Failure "[$loc] Trailer '$($tr.videoFile)' has no video stream."
                            } else {
                                if ($vStream.width -ne 1920 -or $vStream.height -ne 1080) {
                                    Add-Failure "[$loc] Trailer '$($tr.videoFile)' video resolution is $($vStream.width)x$($vStream.height); must be 1920x1080."
                                }
                                if ($ext -eq '.mp4') {
                                    if ($vStream.codec_name -ne 'h264' -or $vStream.codec_tag_string -ne 'avc1') {
                                        Add-Failure "[$loc] Trailer '$($tr.videoFile)' must use H.264 (avc1); got $($vStream.codec_name)/$($vStream.codec_tag_string)."
                                    }
                                    if ($vStream.profile -ne 'High') {
                                        Add-Failure "[$loc] Trailer '$($tr.videoFile)' H.264 profile must be High; got '$($vStream.profile)'."
                                    }
                                    if ($vStream.pix_fmt -ne 'yuv420p') {
                                        Add-Failure "[$loc] Trailer '$($tr.videoFile)' pixel format must be yuv420p; got '$($vStream.pix_fmt)'."
                                    }
                                    if ($vStream.field_order -and $vStream.field_order -notin @('progressive', 'unknown')) {
                                        Add-Failure "[$loc] Trailer '$($tr.videoFile)' must be progressive scan; got '$($vStream.field_order)'."
                                    }
                                }
                            }
                            if (-not $aStream) {
                                Add-Failure "[$loc] Trailer '$($tr.videoFile)' is missing an audio stream (AAC-LC stereo 48kHz required for Partner Center MP4)."
                            } elseif ($ext -eq '.mp4') {
                                if ($aStream.codec_name -ne 'aac' -or $aStream.profile -ne 'LC') {
                                    Add-Failure "[$loc] Trailer '$($tr.videoFile)' audio must be AAC-LC; got $($aStream.codec_name)/$($aStream.profile)."
                                }
                                if ([int]$aStream.sample_rate -ne 48000) {
                                    Add-Failure "[$loc] Trailer '$($tr.videoFile)' audio sample rate must be 48000 Hz; got $($aStream.sample_rate)."
                                }
                                if ([int]$aStream.channels -lt 2) {
                                    Add-Failure "[$loc] Trailer '$($tr.videoFile)' audio must be stereo or surround (>= 2 channels); got $($aStream.channels)."
                                }
                            }
                        }
                    }
                }
            } catch {
                Add-Failure "[$loc] $($_.Exception.Message)"
            }

            if ($tr.PSObject.Properties['closedCaptionsFile'] -and -not [string]::IsNullOrWhiteSpace($tr.closedCaptionsFile)) {
                try {
                    $vttPath = Resolve-RepoRelativePath -Root $Root -RelativePath ([string]$tr.closedCaptionsFile)
                    if (-not (Test-Path -LiteralPath $vttPath -PathType Leaf)) {
                        Add-Failure "[$loc] Missing trailer closed captions file '$($tr.closedCaptionsFile)'."
                    } else {
                        $vttInfo = Get-Item -LiteralPath $vttPath
                        if ($vttInfo.Extension.ToLowerInvariant() -ne '.vtt') {
                            Add-Failure "[$loc] Trailer captions '$($tr.closedCaptionsFile)' must have .vtt extension."
                        }
                        if ($vttInfo.Length -gt $maxVttBytes) {
                            Add-Failure "[$loc] Trailer captions '$($tr.closedCaptionsFile)' exceed 50 MB."
                        }
                        $vttLines = [System.IO.File]::ReadAllLines($vttPath, [System.Text.Encoding]::UTF8)
                        $firstLine = if ($vttLines.Length -gt 0) { $vttLines[0] } else { '' }
                        if ($firstLine -notmatch '^WEBVTT(\s|$)') {
                            Add-Failure "[$loc] Trailer captions '$($tr.closedCaptionsFile)' must begin with WEBVTT header."
                        } else {
                            $cueText = Get-WebVttCaptionText -Lines $vttLines
                            Assert-NoImplementationJargon -FieldLabel "[$loc] trailer captions '$($tr.closedCaptionsFile)'" -Text $cueText
                        }
                    }
                } catch {
                    Add-Failure "[$loc] $($_.Exception.Message)"
                }
            }
        }
    }

    return [pscustomobject]@{
        Passed       = ($errors.Count -eq 0)
        Version      = $ExpectedVersion
        Errors       = @($errors)
        Warnings     = @($warnings)
        Listing      = $listing
        ReleaseNotes = $releaseNotesText
    }
}

# ==============================================================================
# Self-Test Suite (fast offline regression checks)
# ==============================================================================
function Invoke-StoreListingSelfTests {
    $scratch = Join-Path ([System.IO.Path]::GetTempPath()) ("dtui-store-selftest-" + [guid]::NewGuid().ToString('N'))
    [void][System.IO.Directory]::CreateDirectory($scratch)

    function Write-FakePng {
        param([string] $Path, [int] $Width, [int] $Height)
        [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path))
        $bytes = New-Object byte[] 24
        $sig = @(137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82)
        for ($i = 0; $i -lt 16; $i++) { $bytes[$i] = [byte]$sig[$i] }
        $bytes[16] = [byte](($Width -shr 24) -band 0xFF)
        $bytes[17] = [byte](($Width -shr 16) -band 0xFF)
        $bytes[18] = [byte](($Width -shr 8) -band 0xFF)
        $bytes[19] = [byte]($Width -band 0xFF)
        $bytes[20] = [byte](($Height -shr 24) -band 0xFF)
        $bytes[21] = [byte](($Height -shr 16) -band 0xFF)
        $bytes[22] = [byte](($Height -shr 8) -band 0xFF)
        $bytes[23] = [byte]($Height -band 0xFF)
        [System.IO.File]::WriteAllBytes($Path, $bytes)
    }

    function Write-FakeIco {
        param([string] $Path)
        [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path))
        $bytes = New-Object byte[] 22
        $bytes[2] = 1; $bytes[4] = 1
        [System.IO.File]::WriteAllBytes($Path, $bytes)
    }

    function Write-FakeMp4 {
        param([string] $Path, [string[]] $AtomOrder = @('ftyp', 'moov', 'mdat'))
        [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path))
        $ms = New-Object System.IO.MemoryStream
        try {
            foreach ($atom in $AtomOrder) {
                $ms.Write(@([byte]0, [byte]0, [byte]0, [byte]8), 0, 4)
                $tb = [System.Text.Encoding]::ASCII.GetBytes($atom)
                $ms.Write($tb, 0, 4)
            }
            [System.IO.File]::WriteAllBytes($Path, $ms.ToArray())
        } finally { $ms.Dispose() }
    }

    function New-ValidFixture {
        param([string] $Name)
        $dir = Join-Path $scratch $Name
        [void][System.IO.Directory]::CreateDirectory($dir)

        $propsXml = '<Project><PropertyGroup><Version>1.2.3</Version></PropertyGroup></Project>'
        $manifest = @'
<?xml version="1.0" encoding="utf-8"?>
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:mp="http://schemas.microsoft.com/appx/2014/phone/manifest"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:uap5="http://schemas.microsoft.com/appx/manifest/uap/windows10/5"
  xmlns:uap17="http://schemas.microsoft.com/appx/manifest/uap/windows10/17">
  <Identity Name="TestPub.DevTunnelUI" Publisher="CN=22222222-2222-2222-2222-222222222222" Version="1.2.3.0" />
  <mp:PhoneIdentity PhoneProductId="11111111-1111-1111-1111-111111111111" PhonePublisherId="22222222-2222-2222-2222-222222222222" />
  <Properties>
    <DisplayName>DevTunnel UI</DisplayName>
    <PublisherDisplayName>TestPub</PublisherDisplayName>
    <uap17:UpdateWhileInUse>defer</uap17:UpdateWhileInUse>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Applications>
    <Application Id="App">
      <Extensions>
        <uap5:Extension Category="windows.appExecutionAlias">
          <uap5:AppExecutionAlias>
            <uap5:ExecutionAlias Alias="devtunnelui-ssh.exe" />
            <uap5:ExecutionAlias Alias="devtunnelui-dsc.exe" />
          </uap5:AppExecutionAlias>
        </uap5:Extension>
      </Extensions>
    </Application>
  </Applications>
</Package>
'@
        $utf8 = New-Object System.Text.UTF8Encoding($false)
        foreach ($pair in @(
            @('Directory.Build.props', $propsXml),
            @('src\DevTunnelUi.App\Package.appxmanifest', $manifest),
            @('assets\logo.svg', '<svg/>'),
            @('PRIVACY.md', "# Privacy Policy`n`nDevTunnel UI collects zero telemetry and stores tokens locally using Windows DPAPI."),
            @('store\privacy-policy.txt', "Privacy Policy`nDevTunnel UI collects zero telemetry and stores tokens locally using Windows DPAPI."),
            @('store\release-notes\v1.2.3.txt', "DevTunnel UI 1.2.3`n`n- Initial release`n"),
            @('store\trailers\demo.vtt', "WEBVTT`n`n00:00:00.000 --> 00:00:02.000`nHello`n")
        )) {
            $fp = Join-Path $dir $pair[0]
            [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($fp))
            [System.IO.File]::WriteAllText($fp, $pair[1], $utf8)
        }

        $imgDir = Join-Path $dir 'src\DevTunnelUi.App\Assets'
        foreach ($ico in @('app.ico', 'tray-idle.ico', 'tray-active.ico', 'tray-warning.ico')) {
            Write-FakeIco -Path (Join-Path $imgDir $ico)
        }
        foreach ($s in @(
            @('StoreLogo.png',50,50),@('StoreLogo.scale-125.png',63,63),@('StoreLogo.scale-150.png',75,75),@('StoreLogo.scale-200.png',100,100),@('StoreLogo.scale-400.png',200,200),
            @('Square44x44Logo.png',44,44),@('Square44x44Logo.scale-125.png',55,55),@('Square44x44Logo.scale-150.png',66,66),@('Square44x44Logo.scale-200.png',88,88),@('Square44x44Logo.scale-400.png',176,176),
            @('Square71x71Logo.png',71,71),@('AppLogo.png',96,96),
            @('Square150x150Logo.png',150,150),@('Square150x150Logo.scale-125.png',188,188),@('Square150x150Logo.scale-150.png',225,225),@('Square150x150Logo.scale-200.png',300,300),@('Square150x150Logo.scale-400.png',600,600),
            @('Square310x310Logo.png',310,310),
            @('Wide310x150Logo.png',310,150),@('Wide310x150Logo.scale-125.png',388,188),@('Wide310x150Logo.scale-150.png',465,225),@('Wide310x150Logo.scale-200.png',620,300),@('Wide310x150Logo.scale-400.png',1240,600),
            @('SplashScreen.png',620,300)
        )) { Write-FakePng -Path (Join-Path $imgDir $s[0]) -Width $s[1] -Height $s[2] }
        foreach ($ts in @(16, 24, 32, 48, 256)) {
            Write-FakePng -Path (Join-Path $imgDir "Square44x44Logo.targetsize-$ts.png") -Width $ts -Height $ts
            Write-FakePng -Path (Join-Path $imgDir "Square44x44Logo.targetsize-${ts}_altform-unplated.png") -Width $ts -Height $ts
            Write-FakePng -Path (Join-Path $imgDir "Square44x44Logo.targetsize-${ts}_altform-lightunplated.png") -Width $ts -Height $ts
        }

        Write-FakePng -Path (Join-Path $dir 'store\assets\icon.png') -Width 300 -Height 300
        Write-FakePng -Path (Join-Path $dir 'store\assets\hero.png') -Width 1920 -Height 1080
        Write-FakePng -Path (Join-Path $dir 'store\screenshots\01.png') -Width 1920 -Height 1080
        Write-FakePng -Path (Join-Path $dir 'store\trailers\thumb.png') -Width 1920 -Height 1080
        Write-FakeMp4 -Path (Join-Path $dir 'store\trailers\demo.mp4')

        $obj = [ordered]@{
            schemaVersion = 1
            product = [ordered]@{
                storeProductId = '9NHFN4LMWL5M'
                packageIdentityName = 'TestPub.DevTunnelUI'
                publisher = 'CN=22222222-2222-2222-2222-222222222222'
                publisherDisplayName = 'TestPub'
                phoneProductId = '11111111-1111-1111-1111-111111111111'
                phonePublisherId = '22222222-2222-2222-2222-222222222222'
                manifestDisplayName = 'DevTunnel UI'
                targetDeviceFamily = 'Windows.Desktop'
                minOsVersion = '10.0.19041.0'
                architectures = @('x64', 'ARM64')
            }
            properties = [ordered]@{
                applicationCategory = 'DeveloperTools_Networking'
                primaryCategory = 'Developer tools'
                subcategory = 'Networking'
                pricing = [ordered]@{ tier = 'Free'; freeTrial = $false }
                websiteUrl = 'https://example.com/'
                supportUrl = 'https://example.com/support'
                privacyPolicyUrl = 'https://example.com/privacy'
                privacyPolicyFile = 'store/privacy-policy.txt'
                collectsPersonalInformation = $false
                capabilities = @('runFullTrust', 'internetClient', 'privateNetworkClientServer')
                appExtensions = @(
                    [ordered]@{ category = 'windows.appExecutionAlias'; value = 'devtunnelui-ssh.exe' },
                    [ordered]@{ category = 'windows.appExecutionAlias'; value = 'devtunnelui-dsc.exe' }
                )
            }
            notesForCertification = "Native WinUI 3 Native AOT app on .NET SDK. Justifications: runFullTrust, internetClient, privateNetworkClientServer.`n`nHow to test:`n1. Launch DevTunnel UI."
            listings = [ordered]@{
                'en-US' = [ordered]@{
                    title = 'DevTunnel UI'
                    shortTitle = 'DevTunnel UI'
                    sortTitle = 'DevTunnel UI'
                    shortDescription = 'Concise description.'
                    description = 'Clean plain text description of DevTunnel UI.'
                    features = @('Windows dashboard', 'System tray companion')
                    keywords = @('Dev Tunnels', 'port forwarding')
                    copyrightAndTrademarkInfo = 'Copyright (c) Test.'
                    licenseTerms = ''
                    minimumHardware = @('Windows 10 build 19041+ on x64 or ARM64')
                    recommendedHardware = @('Windows 11 on x64 or ARM64 with Mica backdrop')
                    images = @(
                        [ordered]@{ file = 'store/assets/icon.png'; imageType = 'Icon'; description = 'Icon' },
                        [ordered]@{ file = 'store/assets/hero.png'; imageType = 'PromotionalArt16x9'; description = 'Hero' },
                        [ordered]@{ file = 'store/screenshots/01.png'; imageType = 'Screenshot'; description = 'Main view' }
                    )
                    trailers = @(
                        [ordered]@{
                            title = 'Demo trailer'
                            videoFile = 'store/trailers/demo.mp4'
                            thumbnailFile = 'store/trailers/thumb.png'
                            thumbnailDescription = 'Demo thumbnail'
                            closedCaptionsFile = 'store/trailers/demo.vtt'
                        }
                    )
                }
            }
        }
        $listingPath = Join-Path $dir 'store\listing.json'
        [System.IO.File]::WriteAllText($listingPath, ($obj | ConvertTo-Json -Depth 12), $utf8)
        return [pscustomobject]@{ Dir = $dir; ListingPath = $listingPath; Data = $obj }
    }

    function Run-Case {
        param([string] $Name, [scriptblock] $Body)
        try {
            & $Body
            $script:passed++
            Write-Host "  [PASS] $Name"
        } catch {
            $script:failed++
            Write-Host "  [FAIL] ${Name}: $($_.Exception.Message)" -ForegroundColor Red
        }
    }

    $script:passed = 0
    $script:failed = 0

    try {
        Run-Case 'Valid fixture passes cleanly' {
            $f = New-ValidFixture 'valid'
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if (-not $res.Passed) { throw "Unexpected failures: $($res.Errors -join '; ')" }
        }

        Run-Case 'Rejects HTML tags in description' {
            $f = New-ValidFixture 'html-desc'
            $f.Data.listings['en-US'].description = '<b>Bold</b> text'
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'HTML') { throw 'Expected HTML rejection.' }
        }

        Run-Case 'Rejects URLs in description' {
            $f = New-ValidFixture 'url-desc'
            $f.Data.listings['en-US'].description = 'Visit https://example.com for details.'
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'URL') { throw 'Expected URL rejection.' }
        }

        Run-Case 'Rejects bullet prefix in features' {
            $f = New-ValidFixture 'bullet-feature'
            $f.Data.listings['en-US'].features = @('- Leading bullet')
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'bullet') { throw 'Expected bullet rejection.' }
        }

        Run-Case 'Rejects more than 20 features' {
            $f = New-ValidFixture 'too-many-features'
            $f.Data.listings['en-US'].features = @(1..21 | ForEach-Object { "Feature $_" })
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch '1\.\.20') { throw 'Expected feature count rejection.' }
        }

        Run-Case 'Rejects more than 7 keywords' {
            $f = New-ValidFixture 'too-many-keywords'
            $f.Data.listings['en-US'].keywords = @('a','b','c','d','e','f','g','h')
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch '1\.\.7') { throw 'Expected keyword count rejection.' }
        }

        Run-Case 'Rejects more than 21 total keyword words' {
            $f = New-ValidFixture 'too-many-kw-words'
            $f.Data.listings['en-US'].keywords = @(
                'one two three four',
                'five six seven eight',
                'nine ten eleven twelve',
                'thirteen fourteen fifteen sixteen',
                'seventeen eighteen nineteen twenty',
                'twentyone twentytwo'
            )
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch '21') { throw 'Expected 21-word keyword limit rejection.' }
        }

        Run-Case 'Rejects release notes exceeding 1500 characters' {
            $f = New-ValidFixture 'long-notes'
            [System.IO.File]::WriteAllText((Join-Path $f.Dir 'store\release-notes\v1.2.3.txt'), ('A' * 1501))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch '1500') { throw 'Expected 1500-char release notes rejection.' }
        }

        Run-Case 'Rejects wrong Store Icon dimensions' {
            $f = New-ValidFixture 'bad-icon'
            Write-FakePng -Path (Join-Path $f.Dir 'store\assets\icon.png') -Width 256 -Height 256
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch '300x300') { throw 'Expected 300x300 Icon rejection.' }
        }

        Run-Case 'Rejects desktop screenshot smaller than 1366x768' {
            $f = New-ValidFixture 'small-shot'
            Write-FakePng -Path (Join-Path $f.Dir 'store\screenshots\01.png') -Width 1280 -Height 720
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch '1366x768') { throw 'Expected screenshot dimension rejection.' }
        }

        Run-Case 'Rejects more than 10 desktop screenshots' {
            $f = New-ValidFixture 'too-many-shots'
            $imgs = [System.Collections.Generic.List[object]]::new()
            $imgs.Add($f.Data.listings['en-US'].images[0])
            $imgs.Add($f.Data.listings['en-US'].images[1])
            for ($i = 1; $i -le 11; $i++) {
                $rel = "store/screenshots/s$i.png"
                Write-FakePng -Path (Join-Path $f.Dir ($rel -replace '/', '\')) -Width 1920 -Height 1080
                $imgs.Add([ordered]@{ file = $rel; imageType = 'Screenshot'; description = "Shot $i" })
            }
            $f.Data.listings['en-US'].images = @($imgs)
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch '1\.\.10') { throw 'Expected 10-screenshot cap rejection.' }
        }

        Run-Case 'Rejects MP4 trailer without Fast Start (moov after mdat)' {
            $f = New-ValidFixture 'bad-faststart'
            Write-FakeMp4 -Path (Join-Path $f.Dir 'store\trailers\demo.mp4') -AtomOrder @('ftyp', 'mdat', 'moov')
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'Fast Start') { throw 'Expected Fast Start rejection.' }
        }

        Run-Case 'Rejects WebVTT file missing WEBVTT header' {
            $f = New-ValidFixture 'bad-vtt'
            [System.IO.File]::WriteAllText((Join-Path $f.Dir 'store\trailers\demo.vtt'), "00:00:00.000 --> 00:00:02.000`nHello`n")
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'WEBVTT') { throw 'Expected WEBVTT rejection.' }
        }

        Run-Case 'Rejects trailer when 16:9 Super Hero Art is omitted' {
            $f = New-ValidFixture 'missing-hero-for-trailer'
            $f.Data.listings['en-US'].images = @($f.Data.listings['en-US'].images | Where-Object { $_.imageType -ne 'PromotionalArt16x9' })
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'PromotionalArt16x9') { throw 'Expected Super Hero Art requirement rejection.' }
        }

        Run-Case 'Rejects reused trailer thumbnail' {
            $f = New-ValidFixture 'reused-thumb'
            $t1 = $f.Data.listings['en-US'].trailers[0]
            $f.Data.listings['en-US'].trailers = @($t1, $t1)
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'distinct thumbnail') { throw 'Expected distinct thumbnail rejection.' }
        }

        Run-Case 'Rejects Package.appxmanifest Identity mismatch' {
            $f = New-ValidFixture 'manifest-mismatch'
            $f.Data.product.packageIdentityName = 'Wrong.Identity'
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'Identity Name') { throw 'Expected manifest identity rejection.' }
        }

        Run-Case 'Rejects privacy policy drift between PRIVACY.md and store/privacy-policy.txt' {
            $f = New-ValidFixture 'privacy-drift'
            [System.IO.File]::WriteAllText((Join-Path $f.Dir 'store\privacy-policy.txt'), 'Completely unrelated placeholder text about bananas and rockets.')
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'drift') { throw 'Expected privacy policy drift rejection.' }
        }

        Run-Case 'Rejects raw URLs in release notes' {
            $f = New-ValidFixture 'url-notes'
            [System.IO.File]::WriteAllText((Join-Path $f.Dir 'store\release-notes\v1.2.3.txt'), "DevTunnel UI 1.2.3`n`nSee https://example.com/releases for more.`n")
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'raw URLs') { throw 'Expected raw URL rejection in release notes.' }
        }

        Run-Case 'Rejects implementation jargon across shopper-facing listing fields' {
            $f = New-ValidFixture 'jargon-listing'
            $f.Data.listings['en-US'].shortDescription = 'Built with WinUI 3 and Native AOT.'
            $f.Data.listings['en-US'].description = 'Powered by the official .NET SDK with self-contained MSIX packaging.'
            $f.Data.listings['en-US'].features = @('NAOT compiled dashboard')
            $f.Data.listings['en-US'].keywords = @('Dev Tunnels', 'WinUI')
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            $errText = $res.Errors -join '; '
            if ($res.Passed -or $errText -notmatch 'shortDescription' -or $errText -notmatch 'description' -or $errText -notmatch 'features\[0\]' -or $errText -notmatch 'keywords\[1\]') {
                throw "Expected jargon errors across shortDescription, description, features, and keywords; got: $errText"
            }
        }

        Run-Case 'Rejects implementation jargon in screenshot captions, trailer metadata, and VTT captions' {
            $f = New-ValidFixture 'jargon-media'
            $f.Data.listings['en-US'].images[2].description = 'Main WinUI 3 view'
            $f.Data.listings['en-US'].trailers[0].title = 'DevTunnel UI - Native AOT Overview'
            $f.Data.listings['en-US'].trailers[0].thumbnailDescription = 'Built on the .NET SDK'
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            [System.IO.File]::WriteAllText((Join-Path $f.Dir 'store\trailers\demo.vtt'), "WEBVTT`n`n00:00:00.000 --> 00:00:02.000`nSelf-contained Native AOT build.`n")
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            $errText = $res.Errors -join '; '
            if ($res.Passed -or $errText -notmatch 'image caption' -or $errText -notmatch 'trailer title' -or $errText -notmatch 'trailer thumbnailDescription' -or $errText -notmatch 'trailer captions') {
                throw "Expected jargon errors across screenshot caption, trailer title/thumbnailDescription, and VTT captions; got: $errText"
            }
        }

        Run-Case 'Rejects implementation jargon in release notes' {
            $f = New-ValidFixture 'jargon-notes'
            [System.IO.File]::WriteAllText((Join-Path $f.Dir 'store\release-notes\v1.2.3.txt'), "DevTunnel UI 1.2.3`n`n- Ships as a self-contained Native AOT WinUI 3 app.`n")
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if ($res.Passed -or ($res.Errors -join '; ') -notmatch 'implementation jargon') {
                throw 'Expected implementation jargon rejection in release notes.'
            }
        }

        Run-Case 'Exempts notesForCertification, minimumHardware, and recommendedHardware from jargon checks' {
            $f = New-ValidFixture 'jargon-exempt'
            $f.Data.notesForCertification = "Self-contained Native AOT WinUI 3 MSIX on .NET 10 SDK. Justifications: runFullTrust, internetClient, privateNetworkClientServer.`n`nHow to test:`n1. Launch."
            $f.Data.listings['en-US'].minimumHardware = @('Windows 10 build 19041+ (MSIX x64 or ARM64)')
            $f.Data.listings['en-US'].recommendedHardware = @('Windows 11 with WinUI 3 Mica support')
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $res = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -SkipFfprobe
            if (-not $res.Passed) {
                throw "Expected exempted fields to pass; got: $($res.Errors -join '; ')"
            }
        }

        Run-Case 'Honors per-app domain allowlist while keeping build internals disallowed' {
            $f = New-ValidFixture 'jargon-allowlist'
            $f.Data.listings['en-US'].description = 'Inspect .NET 10 assemblies and MSIX manifests.'
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $resAllowed = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -DomainAllowedJargon @('.NET', 'MSIX') -SkipFfprobe
            if (-not $resAllowed.Passed) {
                throw "Expected allowlisted domain terms to pass; got: $($resAllowed.Errors -join '; ')"
            }
            $f.Data.listings['en-US'].description = 'Inspect .NET 10 assemblies compiled with Native AOT and NAOT.'
            [System.IO.File]::WriteAllText($f.ListingPath, ($f.Data | ConvertTo-Json -Depth 12))
            $resBlocked = Invoke-StoreListingValidation -Root $f.Dir -ListingFile $f.ListingPath -DomainAllowedJargon @('.NET', 'Native AOT', 'NAOT') -SkipFfprobe
            if ($resBlocked.Passed -or ($resBlocked.Errors -join '; ') -notmatch 'Native AOT') {
                throw 'Expected build internals (Native AOT / NAOT) to remain disallowed even when passed in allowlist.'
            }
        }
    } finally {
        Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host "Store listing self-tests: $($script:passed) passed, $($script:failed) failed."
    if ($script:failed -gt 0) {
        throw "Store listing self-tests failed ($($script:failed) failure(s))."
    }
}

if ($SelfTest) {
    Invoke-StoreListingSelfTests
    return
}

if (-not $ListingPath) {
    $ListingPath = Join-Path $RepoRoot 'store\listing.json'
}

$result = Invoke-StoreListingValidation `
    -Root $RepoRoot `
    -ListingFile $ListingPath `
    -ExpectedVersion $Version `
    -ExplicitReleaseNotesPath $ReleaseNotesPath `
    -DomainAllowedJargon $AllowedJargonTerms `
    -NoReleaseNotes:$SkipReleaseNotes

foreach ($w in $result.Warnings) {
    Write-Warning $w
}

if (-not $result.Passed) {
    foreach ($e in $result.Errors) {
        Write-Host "[ERROR] $e" -ForegroundColor Red
    }
    throw "Microsoft Store listing validation failed with $($result.Errors.Count) error(s)."
}

$enListing = $result.Listing.listings.'en-US'
$shotCount = @($enListing.images | Where-Object { $_.imageType -eq 'Screenshot' }).Count
$artCount = @($enListing.images | Where-Object { $_.imageType -ne 'Screenshot' }).Count
$trailerCount = @($enListing.trailers).Count
Write-Host "Microsoft Store listing verified for version $($result.Version): $shotCount desktop screenshots, $artCount logos/art assets, $trailerCount trailer(s), $(@($enListing.features).Count) features, $(@($enListing.keywords).Count) keywords." -ForegroundColor Green
