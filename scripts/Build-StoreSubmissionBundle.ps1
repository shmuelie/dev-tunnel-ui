<#
.SYNOPSIS
    Builds a validated Microsoft Store Partner Center submission bundle
    containing only the assets and metadata that changed since the last run.

.DESCRIPTION
    Validates store/listing.json via scripts/Test-StoreListing.ps1, computes a
    canonical cross-PowerShell SHA-256 state snapshot (listing-state.json) of
    every listing field and referenced asset, and compares it against the
    previous run's baseline state:
    - When a baseline is supplied via -PreviousStatePath (either a
      listing-state.json file or a previous *_store-listing.zip archive) or
      found at <OutputDirectory>\last-listing-state.json, the script emits a
      delta bundle containing ONLY the fields, release notes, privacy policy,
      logos/promotional art, screenshots, and trailer files (.mp4/.png/.vtt)
      whose content or metadata changed since that baseline (plus
      PendingDelete entries for removed assets).
    - When no baseline exists (or -Full is specified), the script emits a full
      initial baseline bundle containing every asset and field.

    Every bundle includes:
    - listing-state.json: Complete canonical SHA-256 snapshot for the next run.
    - changes.json: Machine-readable diff summary (added, updated, removed,
      unchanged counts, hasChanges).
    - partner-center-guide.md: Copy-paste worksheet covering only the changed
      sections/assets (or everything in full mode).
    - bundle-manifest.json: SHA-256 inventory of every file inside the ZIP.
    - Conditionally included (only when changed / full): submission-api.json,
      properties.json, release-notes.txt, privacy-policy.txt, assets/*,
      screenshots/*, trailers/*.

    Compatible with both Windows PowerShell 5.1 and PowerShell 7.

.PARAMETER RepoRoot
    Repository root path. Defaults to the parent of scripts/.

.PARAMETER Version
    Release version (e.g. '1.0.0' or 'v1.0.0'). Defaults to <Version> in
    Directory.Build.props.

.PARAMETER OutputDirectory
    Directory where the staged bundle folder, .zip, and last-listing-state.json
    are written. Defaults to <RepoRoot>\out\store-listing.

.PARAMETER ReleaseNotesPath
    Optional explicit path to the Store release notes file (useful for
    prerelease tags such as v1.1.0-rc1). Defaults to
    <RepoRoot>\store\release-notes\v<Version>.txt.

.PARAMETER PreviousStatePath
    Optional path to a prior listing-state.json file OR a prior
    DevTunnelUi_*_store-listing.zip bundle. Overrides automatic lookup of
    <OutputDirectory>\last-listing-state.json.

.PARAMETER Full
    Ignore any previous state and emit a full bundle containing all assets and
    metadata.

.PARAMETER SkipReleaseNotes
    Build the bundle without requiring store/release-notes/v<Version>.txt.

.PARAMETER NoSaveState
    Do not update <OutputDirectory>\last-listing-state.json after building.

.PARAMETER SelfTest
    Run offline regression tests covering full bundles, no-change deltas,
    release-notes-only deltas, image binary/caption/delete deltas, trailer
    sub-file deltas, ZIP baseline loading, and -Full override.

.EXAMPLE
    pwsh .\scripts\Build-StoreSubmissionBundle.ps1

.EXAMPLE
    pwsh .\scripts\Build-StoreSubmissionBundle.ps1 -PreviousStatePath .\DevTunnelUi_1.0.0.0_store-listing.zip

.EXAMPLE
    pwsh .\scripts\Build-StoreSubmissionBundle.ps1 -SelfTest
#>
[CmdletBinding()]
param(
    [string] $RepoRoot,
    [string] $Version,
    [string] $OutputDirectory,
    [string] $ReleaseNotesPath,
    [string] $PreviousStatePath,
    [switch] $Full,
    [switch] $SkipReleaseNotes,
    [switch] $NoSaveState,
    [switch] $SelfTest
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $RepoRoot) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
$RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$script:Utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Get-Utf8Sha256 {
    param([AllowEmptyString()][string] $Text)
    if ($null -eq $Text) { $Text = '' }
    $bytes = $script:Utf8NoBom.GetBytes($Text)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return ([System.BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
    } finally {
        $sha.Dispose()
    }
}

function Get-FileSha256 {
    param([Parameter(Mandatory = $true)][string] $Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function ConvertTo-CanonicalValueString {
    param($Value)
    # Deterministic, PS 5.1 + PS 7 identical canonical serialization so hashes
    # never drift due to ConvertTo-Json character-escaping or formatting differences.
    if ($null -eq $Value) { return 'null' }
    if ($Value -is [bool]) { return $(if ($Value) { 'bool:true' } else { 'bool:false' }) }
    if ($Value -is [string]) { return "str:$($Value.Length):$Value" }
    if ($Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [decimal]) {
        return "num:$([System.Convert]::ToString($Value, [System.Globalization.CultureInfo]::InvariantCulture))"
    }
    if ($Value -is [System.Collections.IDictionary]) {
        $keys = @($Value.Keys | ForEach-Object { [string]$_ } | Sort-Object)
        $parts = foreach ($k in $keys) { "k:$($k.Length):$k=$(ConvertTo-CanonicalValueString $Value[$k])" }
        return "obj:[$($parts -join ';')]"
    }
    if ($Value -is [System.Collections.IEnumerable]) {
        $items = foreach ($item in $Value) { ConvertTo-CanonicalValueString $item }
        return "arr:[$($items -join ',')]"
    }
    if ($Value -is [psobject] -and $Value.PSObject.Properties) {
        $props = @($Value.PSObject.Properties | Sort-Object Name)
        $parts = foreach ($p in $props) { "k:$($p.Name.Length):$($p.Name)=$(ConvertTo-CanonicalValueString $p.Value)" }
        return "obj:[$($parts -join ';')]"
    }
    $s = [string]$Value
    return "str:$($s.Length):$s"
}

function Get-CanonicalSha256 {
    param($Value)
    return Get-Utf8Sha256 (ConvertTo-CanonicalValueString $Value)
}

function ConvertTo-JsonEscapedString {
    param([AllowEmptyString()][string] $Text)
    if ($null -eq $Text) { return '""' }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    foreach ($ch in $Text.ToCharArray()) {
        $code = [int]$ch
        switch ($code) {
            0x22 { [void]$sb.Append('\"') }
            0x5C { [void]$sb.Append('\\') }
            0x08 { [void]$sb.Append('\b') }
            0x0C { [void]$sb.Append('\f') }
            0x0A { [void]$sb.Append('\n') }
            0x0D { [void]$sb.Append('\r') }
            0x09 { [void]$sb.Append('\t') }
            default {
                if ($code -lt 0x20) {
                    [void]$sb.AppendFormat([System.Globalization.CultureInfo]::InvariantCulture, '\u{0:x4}', $code)
                } else {
                    [void]$sb.Append($ch)
                }
            }
        }
    }
    [void]$sb.Append('"')
    return $sb.ToString()
}

function ConvertTo-DeterministicJson {
    param(
        $Value,
        [int] $Indent = 0
    )
    $pad = ' ' * $Indent
    $childPad = ' ' * ($Indent + 2)

    if ($null -eq $Value) { return 'null' }
    if ($Value -is [bool]) { return $(if ($Value) { 'true' } else { 'false' }) }
    if ($Value -is [string]) { return (ConvertTo-JsonEscapedString $Value) }
    if ($Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [decimal]) {
        return [System.Convert]::ToString($Value, [System.Globalization.CultureInfo]::InvariantCulture)
    }
    if ($Value -is [System.Collections.IDictionary]) {
        $keys = @($Value.Keys | ForEach-Object { [string]$_ })
        if ($keys.Count -eq 0) { return '{}' }
        $lines = [System.Collections.Generic.List[string]]::new()
        foreach ($k in $keys) {
            $vJson = ConvertTo-DeterministicJson -Value $Value[$k] -Indent ($Indent + 2)
            $lines.Add("$childPad$(ConvertTo-JsonEscapedString $k): $vJson")
        }
        return "{`n$($lines -join ",`n")`n$pad}"
    }
    if ($Value -is [System.Collections.IEnumerable]) {
        $items = @($Value)
        if ($items.Count -eq 0) { return '[]' }
        $lines = [System.Collections.Generic.List[string]]::new()
        foreach ($item in $items) {
            $vJson = ConvertTo-DeterministicJson -Value $item -Indent ($Indent + 2)
            $lines.Add("$childPad$vJson")
        }
        return "[`n$($lines -join ",`n")`n$pad]"
    }
    if ($Value -is [psobject] -and $Value.PSObject.Properties) {
        $props = @($Value.PSObject.Properties)
        if ($props.Count -eq 0) { return '{}' }
        $lines = [System.Collections.Generic.List[string]]::new()
        foreach ($p in $props) {
            $vJson = ConvertTo-DeterministicJson -Value $p.Value -Indent ($Indent + 2)
            $lines.Add("$childPad$(ConvertTo-JsonEscapedString $p.Name): $vJson")
        }
        return "{`n$($lines -join ",`n")`n$pad}"
    }
    return (ConvertTo-JsonEscapedString ([string]$Value))
}

function Write-DeterministicZip {
    param(
        [Parameter(Mandatory = $true)][string] $SourceDirectory,
        [Parameter(Mandatory = $true)][string] $DestinationZipPath
    )
    $resolvedSource = if ([System.IO.Path]::IsPathRooted($SourceDirectory)) {
        [System.IO.Path]::GetFullPath($SourceDirectory)
    } else {
        [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $SourceDirectory))
    }
    $resolvedDest = if ([System.IO.Path]::IsPathRooted($DestinationZipPath)) {
        [System.IO.Path]::GetFullPath($DestinationZipPath)
    } else {
        [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $DestinationZipPath))
    }
    $fixedTimestamp = New-Object System.DateTimeOffset(2026, 1, 1, 0, 0, 0, [System.TimeSpan]::Zero)
    $prefix = $resolvedSource.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    $files = @(Get-ChildItem -LiteralPath $resolvedSource -Recurse -File | Sort-Object { ($_.FullName.Substring($prefix.Length) -replace '\\', '/') })

    $zip = [System.IO.Compression.ZipFile]::Open($resolvedDest, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($f in $files) {
            $rel = ($f.FullName.Substring($prefix.Length)) -replace '\\', '/'
            $entry = $zip.CreateEntry($rel, [System.IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = $fixedTimestamp
            $inStream = [System.IO.File]::OpenRead($f.FullName)
            try {
                $outStream = $entry.Open()
                try {
                    $inStream.CopyTo($outStream)
                } finally {
                    $outStream.Dispose()
                }
            } finally {
                $inStream.Dispose()
            }
        }
    } finally {
        $zip.Dispose()
    }
}

function Read-BaselineState {
    param([Parameter(Mandatory = $true)][string] $Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Previous Store listing baseline not found at '$Path'."
    }
    $ext = [System.IO.Path]::GetExtension($Path).ToLowerInvariant()
    if ($ext -eq '.zip') {
        $zip = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
        try {
            $entry = $zip.Entries | Where-Object { ($_.FullName -replace '\\', '/') -ceq 'listing-state.json' } | Select-Object -First 1
            if (-not $entry) {
                throw "Baseline archive '$Path' does not contain 'listing-state.json'."
            }
            $sr = New-Object System.IO.StreamReader($entry.Open(), $script:Utf8NoBom)
            try { $raw = $sr.ReadToEnd() } finally { $sr.Dispose() }
        } finally {
            $zip.Dispose()
        }
    } else {
        $raw = [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
    }

    $state = $raw | ConvertFrom-Json
    if ($state.schemaVersion -ne 1) {
        throw "Unsupported listing-state.json schemaVersion '$($state.schemaVersion)' in '$Path'."
    }
    return $state
}

function Get-ObjectPropertyValue {
    param($Obj, [string] $Name)
    if ($null -eq $Obj) { return $null }
    if ($Obj -is [System.Collections.IDictionary]) {
        if ($Obj.Contains($Name)) { return $Obj[$Name] }
        return $null
    }
    $prop = $Obj.PSObject.Properties[$Name]
    if ($null -eq $prop) { return $null }
    return $prop.Value
}

function Invoke-BuildStoreBundle {
    param(
        [Parameter(Mandatory = $true)][string] $Root,
        [string] $TargetVersion,
        [string] $OutDir,
        [string] $ExplicitReleaseNotesPath,
        [string] $BaselinePath,
        [switch] $ForceFull,
        [switch] $NoReleaseNotes,
        [switch] $DoNotSaveState,
        [switch] $SkipValidation
    )

    if ($TargetVersion) {
        $TargetVersion = $TargetVersion.TrimStart('v', 'V')
    }

    if (-not $SkipValidation) {
        $validator = Join-Path $PSScriptRoot 'Test-StoreListing.ps1'
        if (-not (Test-Path -LiteralPath $validator -PathType Leaf)) {
            throw "Validator script not found: $validator"
        }
        $valParams = @{ RepoRoot = $Root }
        if ($TargetVersion) { $valParams.Version = $TargetVersion }
        if ($ExplicitReleaseNotesPath) { $valParams.ReleaseNotesPath = $ExplicitReleaseNotesPath }
        if ($NoReleaseNotes) { $valParams.SkipReleaseNotes = $true }
        & $validator @valParams
    }

    $propsPath = Join-Path $Root 'Directory.Build.props'
    if (-not $TargetVersion) {
        $vNode = Select-Xml -Path $propsPath -XPath '//PropertyGroup/Version' | Select-Object -First 1
        if (-not $vNode -or [string]::IsNullOrWhiteSpace($vNode.Node.InnerText)) {
            throw "Could not read <Version> from $propsPath."
        }
        $TargetVersion = $vNode.Node.InnerText.Trim()
    }
    $packageVersion = "$TargetVersion.0"

    $listingPath = Join-Path $Root 'store\listing.json'
    $listing = [System.IO.File]::ReadAllText($listingPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json

    $releaseNotes = ''
    $rnSource = if ($ExplicitReleaseNotesPath) { $ExplicitReleaseNotesPath } else { Join-Path $Root "store\release-notes\v$TargetVersion.txt" }
    if (Test-Path -LiteralPath $rnSource -PathType Leaf) {
        $releaseNotes = (([System.IO.File]::ReadAllText($rnSource, [System.Text.Encoding]::UTF8)) -replace "`r", '').TrimEnd("`n")
    }

    if (-not $OutDir) {
        $OutDir = Join-Path $Root 'out\store-listing'
    }
    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

    # --- Resolve output directory & baseline state ("last run") ---------------
    $OutDir = if ([System.IO.Path]::IsPathRooted($OutDir)) {
        [System.IO.Path]::GetFullPath($OutDir)
    } else {
        [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $OutDir))
    }
    $savedStatePath = Join-Path $OutDir 'last-listing-state.json'
    $baseline = $null
    if (-not $ForceFull) {
        if ($BaselinePath) {
            $baseline = Read-BaselineState -Path $BaselinePath
        } elseif (Test-Path -LiteralPath $savedStatePath -PathType Leaf) {
            $baseline = Read-BaselineState -Path $savedStatePath
        }
    }

    $mode = if ($null -ne $baseline) { 'delta' } else { 'full' }
    $baselineVersion = if ($null -ne $baseline) { [string]$baseline.version } else { $null }

    # --- Compute full canonical state snapshot for the current run ------------
    $privacyRel = [string]$listing.properties.privacyPolicyFile
    $privacyFull = Join-Path $Root ($privacyRel -replace '/', '\')
    $privacySha = Get-FileSha256 -Path $privacyFull
    $productSha = Get-CanonicalSha256 $listing.product
    $propertiesSha = Get-CanonicalSha256 $listing.properties
    $appCategorySha = Get-Utf8Sha256 ([string]$listing.properties.applicationCategory)
    $notesCertSha = Get-Utf8Sha256 ([string]$listing.notesForCertification)

    $scalarTextFields = @('title', 'shortTitle', 'sortTitle', 'voiceTitle', 'shortDescription', 'description', 'copyrightAndTrademarkInfo', 'licenseTerms')
    $arrayFields = @('features', 'keywords', 'minimumHardware', 'recommendedHardware')

    $currentListingsState = [ordered]@{}
    foreach ($locProp in ($listing.listings.PSObject.Properties | Sort-Object Name)) {
        $loc = $locProp.Name
        $entry = $locProp.Value

        $fieldHashes = [ordered]@{}
        foreach ($f in $scalarTextFields) {
            $val = Get-ObjectPropertyValue $entry $f
            if ($null -ne $val) {
                $fieldHashes[$f] = Get-Utf8Sha256 ([string]$val)
            }
        }
        $fieldHashes['releaseNotes'] = Get-Utf8Sha256 $releaseNotes
        foreach ($af in $arrayFields) {
            $val = Get-ObjectPropertyValue $entry $af
            $fieldHashes[$af] = Get-CanonicalSha256 @($val)
        }

        $imagesState = [ordered]@{}
        $imgIdx = 0
        foreach ($img in @($entry.images)) {
            $subDir = if ($img.imageType -eq 'Screenshot') { 'screenshots' } else { 'assets' }
            $leaf = [System.IO.Path]::GetFileName(($img.file -replace '/', '\'))
            $stagedRel = "$subDir/$leaf"
            $srcPath = Join-Path $Root ($img.file -replace '/', '\')
            $imgKey = "$($img.imageType)|$stagedRel"
            $imagesState[$imgKey] = [ordered]@{
                imageType         = [string]$img.imageType
                fileName          = $stagedRel
                sourceFile        = [string]$img.file
                fileSha256        = Get-FileSha256 -Path $srcPath
                descriptionSha256 = Get-Utf8Sha256 ([string]$img.description)
                order             = $imgIdx
            }
            $imgIdx++
        }

        $trailersState = [ordered]@{}
        foreach ($tr in @($entry.trailers)) {
            $vidLeaf = [System.IO.Path]::GetFileName(($tr.videoFile -replace '/', '\'))
            $thumbLeaf = [System.IO.Path]::GetFileName(($tr.thumbnailFile -replace '/', '\'))
            $stagedVid = "trailers/$vidLeaf"
            $stagedThumb = "trailers/$thumbLeaf"
            $vidSrc = Join-Path $Root ($tr.videoFile -replace '/', '\')
            $thumbSrc = Join-Path $Root ($tr.thumbnailFile -replace '/', '\')

            $vttFile = Get-ObjectPropertyValue $tr 'closedCaptionsFile'
            $stagedVtt = $null
            $vttSha = $null
            if (-not [string]::IsNullOrWhiteSpace([string]$vttFile)) {
                $vttLeaf = [System.IO.Path]::GetFileName(([string]$vttFile -replace '/', '\'))
                $stagedVtt = "trailers/$vttLeaf"
                $vttSha = Get-FileSha256 -Path (Join-Path $Root ([string]$vttFile -replace '/', '\'))
            }

            $trailersState[$stagedVid] = [ordered]@{
                videoFileName              = $stagedVid
                videoSha256                = Get-FileSha256 -Path $vidSrc
                thumbnailFileName          = $stagedThumb
                thumbnailSha256            = Get-FileSha256 -Path $thumbSrc
                thumbnailDescriptionSha256 = Get-Utf8Sha256 ([string]$tr.thumbnailDescription)
                titleSha256                = Get-Utf8Sha256 ([string]$tr.title)
                closedCaptionsFileName     = $stagedVtt
                closedCaptionsSha256       = $vttSha
            }
        }

        $currentListingsState[$loc] = [ordered]@{
            fields   = $fieldHashes
            images   = $imagesState
            trailers = $trailersState
        }
    }

    $currentState = [ordered]@{
        schemaVersion               = 1
        version                     = $TargetVersion
        packageVersion              = $packageVersion
        productSha256               = $productSha
        propertiesSha256            = $propertiesSha
        applicationCategorySha256   = $appCategorySha
        privacyPolicySha256         = $privacySha
        notesForCertificationSha256 = $notesCertSha
        listings                    = $currentListingsState
    }

    # --- Prepare staging directory --------------------------------------------
    $bundleName = "DevTunnelUi_${packageVersion}_store-listing"
    $stageDir = Join-Path $OutDir $bundleName
    $zipPath = Join-Path $OutDir "$bundleName.zip"

    Remove-Item -LiteralPath $stageDir -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $zipPath -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

    $copiedFiles = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    function Copy-StagedFile {
        param([string] $SourceRepoRelative, [string] $DestRelative)
        $normDest = ($DestRelative -replace '\\', '/')
        if ($copiedFiles.Add($normDest)) {
            $src = Join-Path $Root ($SourceRepoRelative -replace '/', '\')
            $dst = Join-Path $stageDir ($DestRelative -replace '/', '\')
            [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($dst))
            Copy-Item -LiteralPath $src -Destination $dst -Force
        }
        return $normDest
    }

    # --- Compute deltas against baseline --------------------------------------
    $prevProductSha = Get-ObjectPropertyValue $baseline 'productSha256'
    $prevPropsSha = Get-ObjectPropertyValue $baseline 'propertiesSha256'
    $prevAppCatSha = Get-ObjectPropertyValue $baseline 'applicationCategorySha256'
    $prevPrivacySha = Get-ObjectPropertyValue $baseline 'privacyPolicySha256'
    $prevNotesCertSha = Get-ObjectPropertyValue $baseline 'notesForCertificationSha256'
    $prevListings = Get-ObjectPropertyValue $baseline 'listings'

    $privacyChanged = ($mode -eq 'full') -or ($privacySha -cne $prevPrivacySha)
    $propertiesChanged = ($mode -eq 'full') -or ($productSha -cne $prevProductSha) -or ($propertiesSha -cne $prevPropsSha) -or $privacyChanged
    $appCategoryChanged = ($mode -eq 'full') -or ($appCategorySha -cne $prevAppCatSha)
    $notesCertChanged = ($mode -eq 'full') -or ($notesCertSha -cne $prevNotesCertSha)

    $anyReleaseNotesChanged = $false
    $apiListings = [ordered]@{}
    $apiTrailersByVideo = [ordered]@{}
    $localeChangesSummary = [ordered]@{}
    $unchangedFieldsCount = 0
    $unchangedImagesCount = 0
    $unchangedTrailersCount = 0
    $hasAnyChange = $propertiesChanged -or $privacyChanged -or $appCategoryChanged -or $notesCertChanged

    $guideLines = [System.Collections.Generic.List[string]]::new()
    $guideLines.Add("# Partner Center Store Listing Guide - DevTunnel UI $TargetVersion ($packageVersion)")
    $guideLines.Add('')
    if ($mode -eq 'delta') {
        $guideLines.Add("- **Bundle mode:** ``delta`` (only items changed since baseline ``$baselineVersion``)")
    } else {
        $guideLines.Add("- **Bundle mode:** ``full`` (initial complete baseline)")
    }
    $guideLines.Add('')

    if ($privacyChanged) {
        [void](Copy-StagedFile -SourceRepoRelative $privacyRel -DestRelative 'privacy-policy.txt')
    }

    if ($propertiesChanged) {
        $propertiesPayload = [ordered]@{
            schemaVersion       = 1
            version             = $TargetVersion
            packageVersion      = $packageVersion
            product             = $listing.product
            properties          = $listing.properties
            stagedPrivacyPolicy = $(if ($privacyChanged) { 'privacy-policy.txt' } else { $null })
        }
        [System.IO.File]::WriteAllText((Join-Path $stageDir 'properties.json'), ((ConvertTo-DeterministicJson $propertiesPayload) + "`n"), $script:Utf8NoBom)

        $guideLines.Add('## Properties')
        $guideLines.Add('')
        $guideLines.Add("- **Store Product ID:** ``$($listing.product.storeProductId)``")
        $guideLines.Add("- **Package Identity Name:** ``$($listing.product.packageIdentityName)``")
        $guideLines.Add("- **Publisher:** ``$($listing.product.publisher)`` ($($listing.product.publisherDisplayName))")
        $guideLines.Add("- **Package Version:** ``$packageVersion``")
        $guideLines.Add("- **Primary Category:** $($listing.properties.primaryCategory) > $($listing.properties.subcategory) (API: ``$($listing.properties.applicationCategory)``)")
        if ($listing.properties.PSObject.Properties['secondaryCategory'] -and $listing.properties.secondaryCategory) {
            $guideLines.Add("- **Secondary Category:** $($listing.properties.secondaryCategory)")
        }
        $guideLines.Add("- **Pricing:** $($listing.properties.pricing.tier)")
        $guideLines.Add("- **Website URL:** $($listing.properties.websiteUrl)")
        $guideLines.Add("- **Support URL:** $($listing.properties.supportUrl)")
        $guideLines.Add("- **Privacy Policy URL:** $($listing.properties.privacyPolicyUrl)")
        $guideLines.Add("- **Collects personal information:** $($listing.properties.collectsPersonalInformation)")
        $guideLines.Add('')
    }

    if ($notesCertChanged) {
        $guideLines.Add('## Notes for Certification')
        $guideLines.Add('')
        $guideLines.Add('```text')
        $guideLines.Add($listing.notesForCertification)
        $guideLines.Add('```')
        $guideLines.Add('')
    }

    foreach ($locProp in ($listing.listings.PSObject.Properties | Sort-Object Name)) {
        $loc = $locProp.Name
        $entry = $locProp.Value
        $curLocState = $currentListingsState[$loc]
        $prevLocState = Get-ObjectPropertyValue $prevListings $loc
        $prevLocFields = Get-ObjectPropertyValue $prevLocState 'fields'
        $prevLocImages = Get-ObjectPropertyValue $prevLocState 'images'
        $prevLocTrailers = Get-ObjectPropertyValue $prevLocState 'trailers'

        $deltaBaseListing = [ordered]@{}
        $changedFields = [System.Collections.Generic.List[string]]::new()

        foreach ($f in $scalarTextFields) {
            if (-not $curLocState.fields.Contains($f)) { continue }
            $curH = $curLocState.fields[$f]
            $prevH = Get-ObjectPropertyValue $prevLocFields $f
            if ($mode -eq 'full' -or $curH -cne $prevH) {
                $deltaBaseListing[$f] = [string](Get-ObjectPropertyValue $entry $f)
                $changedFields.Add($f)
            } else {
                $unchangedFieldsCount++
            }
        }

        $rnCurH = $curLocState.fields['releaseNotes']
        $rnPrevH = Get-ObjectPropertyValue $prevLocFields 'releaseNotes'
        $rnChanged = ($mode -eq 'full') -or ($rnCurH -cne $rnPrevH)
        if ($rnChanged) {
            $deltaBaseListing['releaseNotes'] = $releaseNotes
            $changedFields.Add('releaseNotes')
            $anyReleaseNotesChanged = $true
        } else {
            $unchangedFieldsCount++
        }

        foreach ($af in $arrayFields) {
            $curH = $curLocState.fields[$af]
            $prevH = Get-ObjectPropertyValue $prevLocFields $af
            if ($mode -eq 'full' -or $curH -cne $prevH) {
                $deltaBaseListing[$af] = @(Get-ObjectPropertyValue $entry $af)
                $changedFields.Add($af)
            } else {
                $unchangedFieldsCount++
            }
        }

        # --- Diff images ------------------------------------------------------
        $deltaApiImages = [System.Collections.Generic.List[object]]::new()
        $addedImages = [System.Collections.Generic.List[string]]::new()
        $updatedImageFiles = [System.Collections.Generic.List[string]]::new()
        $updatedImageCaptions = [System.Collections.Generic.List[string]]::new()
        $removedImages = [System.Collections.Generic.List[string]]::new()
        $guideImages = [System.Collections.Generic.List[object]]::new()

        foreach ($img in @($entry.images)) {
            $subDir = if ($img.imageType -eq 'Screenshot') { 'screenshots' } else { 'assets' }
            $leaf = [System.IO.Path]::GetFileName(($img.file -replace '/', '\'))
            $stagedRel = "$subDir/$leaf"
            $imgKey = "$($img.imageType)|$stagedRel"
            $curImg = $curLocState.images[$imgKey]
            $prevImg = Get-ObjectPropertyValue $prevLocImages $imgKey

            if ($mode -eq 'full' -or $null -eq $prevImg) {
                $staged = Copy-StagedFile -SourceRepoRelative ([string]$img.file) -DestRelative $stagedRel
                $deltaApiImages.Add([ordered]@{
                    fileName    = $staged
                    fileStatus  = 'PendingUpload'
                    imageType   = [string]$img.imageType
                    description = [string]$img.description
                })
                $addedImages.Add($staged)
                $guideImages.Add([pscustomobject]@{ Action = 'Added'; Type = [string]$img.imageType; File = $staged; Description = [string]$img.description })
            } else {
                $fileChanged = ($curImg.fileSha256 -cne (Get-ObjectPropertyValue $prevImg 'fileSha256'))
                $descChanged = ($curImg.descriptionSha256 -cne (Get-ObjectPropertyValue $prevImg 'descriptionSha256'))
                if ($fileChanged) {
                    $staged = Copy-StagedFile -SourceRepoRelative ([string]$img.file) -DestRelative $stagedRel
                    $deltaApiImages.Add([ordered]@{
                        fileName    = $staged
                        fileStatus  = 'PendingUpload'
                        imageType   = [string]$img.imageType
                        description = [string]$img.description
                    })
                    $updatedImageFiles.Add($staged)
                    $guideImages.Add([pscustomobject]@{ Action = 'Updated file'; Type = [string]$img.imageType; File = $staged; Description = [string]$img.description })
                } elseif ($descChanged) {
                    $deltaApiImages.Add([ordered]@{
                        fileName    = $stagedRel
                        fileStatus  = 'Uploaded'
                        imageType   = [string]$img.imageType
                        description = [string]$img.description
                    })
                    $updatedImageCaptions.Add($stagedRel)
                    $guideImages.Add([pscustomobject]@{ Action = 'Updated caption only'; Type = [string]$img.imageType; File = $stagedRel; Description = [string]$img.description })
                } else {
                    $unchangedImagesCount++
                }
            }
        }

        if ($null -ne $prevLocImages) {
            foreach ($prevImgProp in $prevLocImages.PSObject.Properties) {
                $prevKey = $prevImgProp.Name
                if (-not $curLocState.images.Contains($prevKey)) {
                    $pImg = $prevImgProp.Value
                    $removedFile = [string](Get-ObjectPropertyValue $pImg 'fileName')
                    $removedType = [string](Get-ObjectPropertyValue $pImg 'imageType')
                    $deltaApiImages.Add([ordered]@{
                        fileName   = $removedFile
                        fileStatus = 'PendingDelete'
                        imageType  = $removedType
                    })
                    $removedImages.Add($removedFile)
                    $guideImages.Add([pscustomobject]@{ Action = 'Removed'; Type = $removedType; File = $removedFile; Description = '(remove in Partner Center)' })
                }
            }
        }

        if ($deltaApiImages.Count -gt 0) {
            $deltaBaseListing['images'] = @($deltaApiImages)
        }

        # --- Diff trailers (individually per .mp4, thumbnail .png, .vtt) ------
        $addedTrailers = [System.Collections.Generic.List[string]]::new()
        $updatedTrailers = [System.Collections.Generic.List[string]]::new()
        $removedTrailers = [System.Collections.Generic.List[string]]::new()
        $guideTrailers = [System.Collections.Generic.List[object]]::new()

        foreach ($tr in @($entry.trailers)) {
            $vidLeaf = [System.IO.Path]::GetFileName(($tr.videoFile -replace '/', '\'))
            $thumbLeaf = [System.IO.Path]::GetFileName(($tr.thumbnailFile -replace '/', '\'))
            $stagedVid = "trailers/$vidLeaf"
            $stagedThumb = "trailers/$thumbLeaf"
            $vttFile = Get-ObjectPropertyValue $tr 'closedCaptionsFile'
            $stagedVtt = if (-not [string]::IsNullOrWhiteSpace([string]$vttFile)) { "trailers/$([System.IO.Path]::GetFileName(([string]$vttFile -replace '/', '\')))" } else { $null }

            $curTr = $curLocState.trailers[$stagedVid]
            $prevTr = Get-ObjectPropertyValue $prevLocTrailers $stagedVid

            $isNewTrailer = ($mode -eq 'full') -or ($null -eq $prevTr)
            $vidChanged = $isNewTrailer -or ($curTr.videoSha256 -cne (Get-ObjectPropertyValue $prevTr 'videoSha256'))
            $thumbChanged = $isNewTrailer -or ($curTr.thumbnailSha256 -cne (Get-ObjectPropertyValue $prevTr 'thumbnailSha256'))
            $vttChanged = ($null -ne $stagedVtt) -and ($isNewTrailer -or ($curTr.closedCaptionsSha256 -cne (Get-ObjectPropertyValue $prevTr 'closedCaptionsSha256')))
            $vttRemoved = (-not $isNewTrailer) -and ($null -eq $stagedVtt) -and (-not [string]::IsNullOrWhiteSpace([string](Get-ObjectPropertyValue $prevTr 'closedCaptionsFileName')))
            $titleChanged = $isNewTrailer -or ($curTr.titleSha256 -cne (Get-ObjectPropertyValue $prevTr 'titleSha256'))
            $thumbDescChanged = $isNewTrailer -or ($curTr.thumbnailDescriptionSha256 -cne (Get-ObjectPropertyValue $prevTr 'thumbnailDescriptionSha256'))

            $anyTrChange = $vidChanged -or $thumbChanged -or $vttChanged -or $vttRemoved -or $titleChanged -or $thumbDescChanged
            if (-not $anyTrChange) {
                $unchangedTrailersCount++
                continue
            }

            $partsChanged = [System.Collections.Generic.List[string]]::new()
            if ($vidChanged) {
                [void](Copy-StagedFile -SourceRepoRelative ([string]$tr.videoFile) -DestRelative $stagedVid)
                $partsChanged.Add('video')
            }
            if ($thumbChanged) {
                [void](Copy-StagedFile -SourceRepoRelative ([string]$tr.thumbnailFile) -DestRelative $stagedThumb)
                $partsChanged.Add('thumbnail')
            }
            if ($vttChanged) {
                [void](Copy-StagedFile -SourceRepoRelative ([string]$vttFile) -DestRelative $stagedVtt)
                $partsChanged.Add('captions')
            } elseif ($vttRemoved) {
                $partsChanged.Add('captions-removed')
            }
            if ($titleChanged -and -not $isNewTrailer) { $partsChanged.Add('title') }
            if ($thumbDescChanged -and -not $isNewTrailer) { $partsChanged.Add('thumbnail-description') }

            if (-not $apiTrailersByVideo.Contains($stagedVid)) {
                $apiTrailersByVideo[$stagedVid] = [ordered]@{
                    videoFileName = $stagedVid
                    videoStatus   = $(if ($vidChanged) { 'PendingUpload' } else { 'Uploaded' })
                    trailerAssets = [ordered]@{}
                }
            }
            $trObj = $apiTrailersByVideo[$stagedVid]
            $trObj.trailerAssets[$loc] = [ordered]@{
                title     = [string]$tr.title
                imageList = @(
                    [ordered]@{
                        fileName    = $stagedThumb
                        fileStatus  = $(if ($thumbChanged) { 'PendingUpload' } else { 'Uploaded' })
                        description = [string]$tr.thumbnailDescription
                    }
                )
            }
            if ($stagedVtt) {
                if (-not $trObj.Contains('closedCaptions')) {
                    $trObj['closedCaptions'] = [ordered]@{}
                }
                $trObj['closedCaptions'][$loc] = [ordered]@{
                    fileName   = $stagedVtt
                    fileStatus = $(if ($vttChanged) { 'PendingUpload' } else { 'Uploaded' })
                }
            }

            if ($isNewTrailer) {
                $addedTrailers.Add($stagedVid)
                $actionLabel = 'Added'
            } else {
                $updatedTrailers.Add("$stagedVid ($($partsChanged -join ', '))")
                $actionLabel = "Updated ($($partsChanged -join ', '))"
            }
            $guideTrailers.Add([pscustomobject]@{
                Action    = $actionLabel
                Title     = [string]$tr.title
                Video     = $(if ($vidChanged) { $stagedVid } else { "$stagedVid (unchanged)" })
                Thumbnail = $(if ($thumbChanged) { $stagedThumb } else { "$stagedThumb (unchanged)" })
                Captions  = $(if ($vttChanged) { $stagedVtt } elseif ($stagedVtt) { "$stagedVtt (unchanged)" } elseif ($vttRemoved) { '(removed)' } else { '(none)' })
            })
        }

        if ($null -ne $prevLocTrailers) {
            foreach ($prevTrProp in $prevLocTrailers.PSObject.Properties) {
                $prevVid = $prevTrProp.Name
                if (-not $curLocState.trailers.Contains($prevVid)) {
                    $removedTrailers.Add($prevVid)
                    $guideTrailers.Add([pscustomobject]@{
                        Action    = 'Removed'
                        Title     = '(remove in Partner Center)'
                        Video     = $prevVid
                        Thumbnail = ''
                        Captions  = ''
                    })
                }
            }
        }

        $localeChanged = ($changedFields.Count -gt 0) -or ($guideImages.Count -gt 0) -or ($guideTrailers.Count -gt 0)
        if ($localeChanged) {
            $hasAnyChange = $true
            if ($deltaBaseListing.Count -gt 0) {
                $apiListings[$loc] = [ordered]@{ baseListing = $deltaBaseListing }
            }
            $localeChangesSummary[$loc] = [ordered]@{
                changedFields        = @($changedFields)
                addedImages          = @($addedImages)
                updatedImageFiles    = @($updatedImageFiles)
                updatedImageCaptions = @($updatedImageCaptions)
                removedImages        = @($removedImages)
                addedTrailers        = @($addedTrailers)
                updatedTrailers      = @($updatedTrailers)
                removedTrailers      = @($removedTrailers)
            }

            $guideLines.Add("## Store Listing ($loc)")
            $guideLines.Add('')
            foreach ($f in @('title', 'shortTitle', 'sortTitle', 'voiceTitle', 'copyrightAndTrademarkInfo')) {
                if ($deltaBaseListing.Contains($f)) {
                    $guideLines.Add("- **${f}:** $($deltaBaseListing[$f])")
                }
            }
            if ($deltaBaseListing.Contains('keywords')) {
                $guideLines.Add("- **Keywords ($((@($deltaBaseListing['keywords'])).Count)/7):** $(@($deltaBaseListing['keywords']) -join ', ')")
            }
            if ($deltaBaseListing.Contains('shortDescription')) {
                $guideLines.Add('')
                $guideLines.Add("### Short Description ($($deltaBaseListing['shortDescription'].Length) chars)")
                $guideLines.Add('')
                $guideLines.Add($deltaBaseListing['shortDescription'])
            }
            if ($deltaBaseListing.Contains('description')) {
                $guideLines.Add('')
                $guideLines.Add("### Description ($($deltaBaseListing['description'].Length) / 10000 chars)")
                $guideLines.Add('')
                $guideLines.Add($deltaBaseListing['description'])
            }
            if ($deltaBaseListing.Contains('releaseNotes')) {
                $guideLines.Add('')
                $guideLines.Add("### What's New in This Version ($($releaseNotes.Length) / 1500 chars)")
                $guideLines.Add('')
                $guideLines.Add('```text')
                $guideLines.Add($releaseNotes)
                $guideLines.Add('```')
            }
            if ($deltaBaseListing.Contains('features')) {
                $guideLines.Add('')
                $guideLines.Add("### Product Features ($((@($deltaBaseListing['features'])).Count) / 20)")
                $guideLines.Add('')
                foreach ($f in @($deltaBaseListing['features'])) { $guideLines.Add("- $f") }
            }
            if ($deltaBaseListing.Contains('minimumHardware') -or $deltaBaseListing.Contains('recommendedHardware')) {
                $guideLines.Add('')
                $guideLines.Add('### Additional System Requirements')
                if ($deltaBaseListing.Contains('minimumHardware')) {
                    $guideLines.Add('')
                    $guideLines.Add('**Minimum:**')
                    foreach ($h in @($deltaBaseListing['minimumHardware'])) { $guideLines.Add("- $h") }
                }
                if ($deltaBaseListing.Contains('recommendedHardware')) {
                    $guideLines.Add('')
                    $guideLines.Add('**Recommended:**')
                    foreach ($h in @($deltaBaseListing['recommendedHardware'])) { $guideLines.Add("- $h") }
                }
            }
            if ($guideImages.Count -gt 0) {
                $guideLines.Add('')
                $guideLines.Add('### Visual Assets & Screenshots')
                $guideLines.Add('')
                $guideLines.Add('| Action | Type | File | Caption / Description |')
                $guideLines.Add('|--------|------|------|-----------------------|')
                foreach ($gi in $guideImages) {
                    $guideLines.Add("| $($gi.Action) | ``$($gi.Type)`` | ``$($gi.File)`` | $($gi.Description) |")
                }
            }
            if ($guideTrailers.Count -gt 0) {
                $guideLines.Add('')
                $guideLines.Add('### Trailers')
                $guideLines.Add('')
                $guideLines.Add('| Action | Title | Video | Thumbnail | Closed Captions |')
                $guideLines.Add('|--------|-------|-------|-----------|-----------------|')
                foreach ($gt in $guideTrailers) {
                    $guideLines.Add("| $($gt.Action) | $($gt.Title) | ``$($gt.Video)`` | ``$($gt.Thumbnail)`` | $($gt.Captions) |")
                }
            }
            $guideLines.Add('')
        }
    }

    # Detect removed locales
    $removedLocales = [System.Collections.Generic.List[string]]::new()
    if ($null -ne $prevListings) {
        foreach ($prevLocProp in $prevListings.PSObject.Properties) {
            if (-not $currentListingsState.Contains($prevLocProp.Name)) {
                $removedLocales.Add($prevLocProp.Name)
                $hasAnyChange = $true
            }
        }
    }
    if ($removedLocales.Count -gt 0) {
        $guideLines.Add('## Removed Locales')
        $guideLines.Add('')
        foreach ($rl in $removedLocales) { $guideLines.Add("- ``$rl``") }
        $guideLines.Add('')
    }

    if ($anyReleaseNotesChanged -and -not [string]::IsNullOrWhiteSpace($releaseNotes)) {
        [System.IO.File]::WriteAllText((Join-Path $stageDir 'release-notes.txt'), ($releaseNotes + "`n"), $script:Utf8NoBom)
    }

    if (-not $hasAnyChange) {
        $guideLines.Add("No Store listing fields or visual assets changed since baseline ``$baselineVersion``.")
        $guideLines.Add('')
    } elseif ($mode -eq 'delta') {
        $guideLines.Add('---')
        $guideLines.Add('')
        $guideLines.Add("Unchanged items omitted from this bundle: $unchangedFieldsCount field(s), $unchangedImagesCount image(s)/screenshot(s), $unchangedTrailersCount trailer(s).")
        $guideLines.Add('')
    }

    # Emit submission-api.json only when API-submittable changes exist
    $submissionApi = [ordered]@{}
    if ($appCategoryChanged) {
        $submissionApi['applicationCategory'] = [string]$listing.properties.applicationCategory
    }
    if ($notesCertChanged) {
        $submissionApi['notesForCertification'] = [string]$listing.notesForCertification
    }
    if ($apiListings.Count -gt 0) {
        $submissionApi['listings'] = $apiListings
    }
    if ($apiTrailersByVideo.Count -gt 0) {
        $submissionApi['trailers'] = @($apiTrailersByVideo.Values)
    }
    if ($submissionApi.Count -gt 0) {
        [System.IO.File]::WriteAllText((Join-Path $stageDir 'submission-api.json'), ((ConvertTo-DeterministicJson $submissionApi) + "`n"), $script:Utf8NoBom)
    }

    $changesObj = [ordered]@{
        schemaVersion                = 1
        mode                         = $mode
        version                      = $TargetVersion
        packageVersion               = $packageVersion
        baselineVersion              = $baselineVersion
        hasChanges                   = $hasAnyChange
        propertiesChanged            = $propertiesChanged
        privacyPolicyChanged         = $privacyChanged
        notesForCertificationChanged = $notesCertChanged
        removedLocales               = @($removedLocales)
        locales                      = $localeChangesSummary
        unchangedCounts              = [ordered]@{
            fields   = $unchangedFieldsCount
            images   = $unchangedImagesCount
            trailers = $unchangedTrailersCount
        }
    }

    $stateJson = (ConvertTo-DeterministicJson $currentState) + "`n"
    [System.IO.File]::WriteAllText((Join-Path $stageDir 'listing-state.json'), $stateJson, $script:Utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $stageDir 'changes.json'), ((ConvertTo-DeterministicJson $changesObj) + "`n"), $script:Utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $stageDir 'partner-center-guide.md'), (($guideLines -join "`n") + "`n"), $script:Utf8NoBom)

    # Deterministic SHA-256 manifest of all files actually included in this ZIP
    $stagePrefix = $stageDir.TrimEnd('\') + '\'
    $stagedFiles = @(Get-ChildItem -LiteralPath $stageDir -Recurse -File | Sort-Object { ($_.FullName.Substring($stagePrefix.Length) -replace '\\', '/') })
    $fileEntries = [System.Collections.Generic.List[object]]::new()
    foreach ($sf in $stagedFiles) {
        $rel = ($sf.FullName.Substring($stagePrefix.Length)) -replace '\\', '/'
        $fileEntries.Add([ordered]@{
            path   = $rel
            bytes  = [long]$sf.Length
            sha256 = Get-FileSha256 -Path $sf.FullName
        })
    }

    $manifestObj = [ordered]@{
        schemaVersion   = 1
        mode            = $mode
        baselineVersion = $baselineVersion
        hasChanges      = $hasAnyChange
        productId       = [string]$listing.product.storeProductId
        version         = $TargetVersion
        packageVersion  = $packageVersion
        fileCount       = $fileEntries.Count
        files           = @($fileEntries)
    }
    [System.IO.File]::WriteAllText((Join-Path $stageDir 'bundle-manifest.json'), ((ConvertTo-DeterministicJson $manifestObj) + "`n"), $script:Utf8NoBom)

    Write-DeterministicZip -SourceDirectory $stageDir -DestinationZipPath $zipPath

    $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $entryNames = @($zip.Entries | ForEach-Object { $_.FullName -replace '\\', '/' })
    } finally {
        $zip.Dispose()
    }

    foreach ($requiredEntry in @('listing-state.json', 'changes.json', 'partner-center-guide.md', 'bundle-manifest.json')) {
        if ($requiredEntry -notin $entryNames) {
            throw "Generated submission bundle '$zipPath' is missing required entry '$requiredEntry'."
        }
    }

    if (-not $DoNotSaveState) {
        [System.IO.File]::WriteAllText($savedStatePath, $stateJson, $script:Utf8NoBom)
    }

    $zipSize = (Get-Item -LiteralPath $zipPath).Length
    $modeLabel = if ($mode -eq 'delta') { "delta vs $baselineVersion" } else { 'full' }
    Write-Host "Built Partner Center submission bundle [$modeLabel] ($($entryNames.Count) files, $([Math]::Round($zipSize / 1MB, 2)) MB, hasChanges=$hasAnyChange): $zipPath" -ForegroundColor Green

    return [pscustomobject]@{
        ZipPath    = $zipPath
        StageDir   = $stageDir
        StatePath  = $savedStatePath
        Mode       = $mode
        HasChanges = $hasAnyChange
        Entries    = $entryNames
        Changes    = $changesObj
    }
}

# ==============================================================================
# Self-Test Suite (verifies full + incremental delta bundle behavior offline)
# ==============================================================================
function Invoke-StoreBundleSelfTests {
    $scratch = Join-Path ([System.IO.Path]::GetTempPath()) ("dtui-bundle-selftest-" + [guid]::NewGuid().ToString('N'))
    [void][System.IO.Directory]::CreateDirectory($scratch)

    function Write-Bytes {
        param([string] $Path, [byte[]] $Bytes)
        [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path))
        [System.IO.File]::WriteAllBytes($Path, $Bytes)
    }

    function Write-Text {
        param([string] $Path, [string] $Text)
        [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path))
        [System.IO.File]::WriteAllText($Path, $Text, $script:Utf8NoBom)
    }

    function Get-ZipEntryText {
        param([string] $ZipFile, [string] $EntryName)
        $z = [System.IO.Compression.ZipFile]::OpenRead($ZipFile)
        try {
            $e = $z.Entries | Where-Object { ($_.FullName -replace '\\', '/') -ceq $EntryName } | Select-Object -First 1
            if (-not $e) { return $null }
            $sr = New-Object System.IO.StreamReader($e.Open(), $script:Utf8NoBom)
            try { return $sr.ReadToEnd() } finally { $sr.Dispose() }
        } finally { $z.Dispose() }
    }

    function New-BundleFixture {
        param([string] $Name)
        $repo = Join-Path $scratch $Name
        $out = Join-Path $scratch "$Name-out"
        [void][System.IO.Directory]::CreateDirectory($repo)
        [void][System.IO.Directory]::CreateDirectory($out)

        Write-Text (Join-Path $repo 'Directory.Build.props') '<Project><PropertyGroup><Version>1.0.0</Version></PropertyGroup></Project>'
        Write-Text (Join-Path $repo 'store\privacy-policy.txt') 'No telemetry collected.'
        Write-Text (Join-Path $repo 'store\release-notes\v1.0.0.txt') "DevTunnel UI 1.0.0`n`n- Initial release`n"
        Write-Bytes (Join-Path $repo 'store\assets\icon.png') ([byte[]](1,2,3,4))
        Write-Bytes (Join-Path $repo 'store\screenshots\01.png') ([byte[]](10,11,12,13))
        Write-Bytes (Join-Path $repo 'store\screenshots\02.png') ([byte[]](20,21,22,23))
        Write-Bytes (Join-Path $repo 'store\screenshots\03.png') ([byte[]](30,31,32,33))
        Write-Bytes (Join-Path $repo 'store\trailers\demo.mp4') ([byte[]](40,41,42,43))
        Write-Bytes (Join-Path $repo 'store\trailers\thumb.png') ([byte[]](50,51,52,53))
        Write-Text (Join-Path $repo 'store\trailers\demo.vtt') "WEBVTT`n`n00:00:00.000 --> 00:00:01.000`nV1`n"

        $listing = [ordered]@{
            schemaVersion = 1
            product = [ordered]@{ storeProductId = '9NHFN4LMWL5M'; packageIdentityName = 'Pub.DevTunnelUI'; publisher = 'CN=PUB'; publisherDisplayName = 'Pub' }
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
            }
            notesForCertification = 'Uses runFullTrust for Dev Tunnels.'
            listings = [ordered]@{
                'en-US' = [ordered]@{
                    title = 'DevTunnel UI'
                    shortTitle = 'DevTunnel UI'
                    sortTitle = 'DevTunnel UI'
                    shortDescription = 'Short desc.'
                    description = 'Full description.'
                    features = @('Feature A', 'Feature B')
                    keywords = @('Dev Tunnels', 'SSH')
                    copyrightAndTrademarkInfo = 'Copyright Test'
                    licenseTerms = ''
                    minimumHardware = @('Windows 10')
                    recommendedHardware = @('Windows 11')
                    images = @(
                        [ordered]@{ file = 'store/assets/icon.png'; imageType = 'Icon'; description = 'App icon' },
                        [ordered]@{ file = 'store/screenshots/01.png'; imageType = 'Screenshot'; description = 'Shot 1' },
                        [ordered]@{ file = 'store/screenshots/02.png'; imageType = 'Screenshot'; description = 'Shot 2' },
                        [ordered]@{ file = 'store/screenshots/03.png'; imageType = 'Screenshot'; description = 'Shot 3' }
                    )
                    trailers = @(
                        [ordered]@{
                            title = 'Demo Trailer'
                            videoFile = 'store/trailers/demo.mp4'
                            thumbnailFile = 'store/trailers/thumb.png'
                            thumbnailDescription = 'Demo thumb'
                            closedCaptionsFile = 'store/trailers/demo.vtt'
                        }
                    )
                }
            }
        }
        Write-Text (Join-Path $repo 'store\listing.json') (ConvertTo-DeterministicJson $listing)
        return [pscustomobject]@{ Repo = $repo; Out = $out; Listing = $listing }
    }

    $script:bPassed = 0
    $script:bFailed = 0
    function Run-BundleCase {
        param([string] $Name, [scriptblock] $Body)
        try {
            & $Body
            $script:bPassed++
            Write-Host "  [PASS] $Name"
        } catch {
            $script:bFailed++
            Write-Host "  [FAIL] ${Name}: $($_.Exception.Message)" -ForegroundColor Red
        }
    }

    try {
        Run-BundleCase 'Initial run without baseline produces full bundle with all assets' {
            $f = New-BundleFixture 'case-full'
            $r = Invoke-BuildStoreBundle -Root $f.Repo -OutDir $f.Out -SkipValidation
            if ($r.Mode -ne 'full' -or -not $r.HasChanges) { throw 'Expected full mode with changes.' }
            foreach ($expected in @('assets/icon.png', 'screenshots/01.png', 'screenshots/02.png', 'screenshots/03.png', 'trailers/demo.mp4', 'trailers/thumb.png', 'trailers/demo.vtt', 'release-notes.txt', 'privacy-policy.txt', 'properties.json', 'submission-api.json')) {
                if ($expected -notin $r.Entries) { throw "Missing expected entry '$expected'." }
            }
        }

        Run-BundleCase 'Second run with no edits omits all media, notes, and properties' {
            $f = New-BundleFixture 'case-nochange'
            [void](Invoke-BuildStoreBundle -Root $f.Repo -OutDir $f.Out -SkipValidation)
            $r2 = Invoke-BuildStoreBundle -Root $f.Repo -OutDir $f.Out -SkipValidation
            if ($r2.Mode -ne 'delta' -or $r2.HasChanges) { throw 'Expected delta with hasChanges=false.' }
            if ($r2.Entries.Count -ne 4) { throw "Expected only 4 manifest/state/guide files, got: $($r2.Entries -join ', ')" }
        }

        Run-BundleCase 'Release-notes-only bump includes only release-notes.txt + delta metadata (no media)' {
            $f = New-BundleFixture 'case-rn-only'
            $r1 = Invoke-BuildStoreBundle -Root $f.Repo -OutDir $f.Out -SkipValidation
            Write-Text (Join-Path $f.Repo 'Directory.Build.props') '<Project><PropertyGroup><Version>1.1.0</Version></PropertyGroup></Project>'
            Write-Text (Join-Path $f.Repo 'store\release-notes\v1.1.0.txt') "DevTunnel UI 1.1.0`n`n- Bug fixes`n"
            $out2 = Join-Path $scratch 'case-rn-only-out2'
            $r2 = Invoke-BuildStoreBundle -Root $f.Repo -OutDir $out2 -BaselinePath $r1.ZipPath -SkipValidation
            if ($r2.Mode -ne 'delta' -or -not $r2.HasChanges) { throw 'Expected delta with hasChanges=true.' }
            if ('release-notes.txt' -notin $r2.Entries -or 'submission-api.json' -notin $r2.Entries) { throw 'Missing release-notes.txt or submission-api.json.' }
            foreach ($unwanted in @('assets/icon.png', 'screenshots/01.png', 'trailers/demo.mp4', 'privacy-policy.txt', 'properties.json')) {
                if ($unwanted -in $r2.Entries) { throw "Unchanged file '$unwanted' should not be in delta bundle." }
            }
            $api = (Get-ZipEntryText -ZipFile $r2.ZipPath -EntryName 'submission-api.json') | ConvertFrom-Json
            $blProps = @($api.listings.'en-US'.baseListing.PSObject.Properties.Name)
            if (($blProps -join ',') -cne 'releaseNotes') { throw "Expected only releaseNotes in baseListing delta, got: $($blProps -join ', ')" }
        }

        Run-BundleCase 'Image binary change, caption-only change, and image removal emit exact delta' {
            $f = New-BundleFixture 'case-images'
            [void](Invoke-BuildStoreBundle -Root $f.Repo -OutDir $f.Out -SkipValidation)
            Write-Bytes (Join-Path $f.Repo 'store\screenshots\01.png') ([byte[]](99,98,97,96))
            $f.Listing.listings['en-US'].images = @(
                [ordered]@{ file = 'store/assets/icon.png'; imageType = 'Icon'; description = 'App icon' },
                [ordered]@{ file = 'store/screenshots/01.png'; imageType = 'Screenshot'; description = 'Shot 1' },
                [ordered]@{ file = 'store/screenshots/02.png'; imageType = 'Screenshot'; description = 'Shot 2 updated caption' }
            )
            Write-Text (Join-Path $f.Repo 'store\listing.json') (ConvertTo-DeterministicJson $f.Listing)
            $r2 = Invoke-BuildStoreBundle -Root $f.Repo -OutDir $f.Out -SkipValidation
            if ('screenshots/01.png' -notin $r2.Entries) { throw 'Modified screenshot 01.png must be included.' }
            if ('screenshots/02.png' -in $r2.Entries) { throw 'Caption-only screenshot 02.png binary should not be re-included.' }
            if ('assets/icon.png' -in $r2.Entries) { throw 'Unchanged icon.png should not be included.' }
            $api = (Get-ZipEntryText -ZipFile $r2.ZipPath -EntryName 'submission-api.json') | ConvertFrom-Json
            $imgs = @($api.listings.'en-US'.baseListing.images)
            $s1 = $imgs | Where-Object { $_.fileName -eq 'screenshots/01.png' }
            $s2 = $imgs | Where-Object { $_.fileName -eq 'screenshots/02.png' }
            $s3 = $imgs | Where-Object { $_.fileName -eq 'screenshots/03.png' }
            if ($s1.fileStatus -ne 'PendingUpload') { throw '01.png should be PendingUpload.' }
            if ($s2.fileStatus -ne 'Uploaded' -or $s2.description -ne 'Shot 2 updated caption') { throw '02.png should be Uploaded with updated description.' }
            if ($s3.fileStatus -ne 'PendingDelete') { throw '03.png should be PendingDelete.' }
        }

        Run-BundleCase 'Trailer captions-only change includes only .vtt and skips .mp4 and thumbnail' {
            $f = New-BundleFixture 'case-trailer-vtt'
            [void](Invoke-BuildStoreBundle -Root $f.Repo -OutDir $f.Out -SkipValidation)
            Write-Text (Join-Path $f.Repo 'store\trailers\demo.vtt') "WEBVTT`n`n00:00:00.000 --> 00:00:01.000`nV2 updated`n"
            $r2 = Invoke-BuildStoreBundle -Root $f.Repo -OutDir $f.Out -SkipValidation
            if ('trailers/demo.vtt' -notin $r2.Entries) { throw 'Modified demo.vtt must be included.' }
            if ('trailers/demo.mp4' -in $r2.Entries) { throw 'Unchanged demo.mp4 should not be included.' }
            if ('trailers/thumb.png' -in $r2.Entries) { throw 'Unchanged thumb.png should not be included.' }
        }

        Run-BundleCase '-Full ignores existing baseline and includes all assets' {
            $f = New-BundleFixture 'case-force-full'
            [void](Invoke-BuildStoreBundle -Root $f.Repo -OutDir $f.Out -SkipValidation)
            $r2 = Invoke-BuildStoreBundle -Root $f.Repo -OutDir $f.Out -ForceFull -SkipValidation
            if ($r2.Mode -ne 'full') { throw 'Expected full mode when -Full is passed.' }
            if ('trailers/demo.mp4' -notin $r2.Entries -or 'assets/icon.png' -notin $r2.Entries) { throw 'Full bundle missing expected assets.' }
        }
    } finally {
        Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host "Store bundle self-tests: $($script:bPassed) passed, $($script:bFailed) failed."
    if ($script:bFailed -gt 0) {
        throw "Store bundle self-tests failed ($($script:bFailed) failure(s))."
    }
}

if ($SelfTest) {
    Invoke-StoreBundleSelfTests
    return
}

$res = Invoke-BuildStoreBundle `
    -Root $RepoRoot `
    -TargetVersion $Version `
    -OutDir $OutputDirectory `
    -ExplicitReleaseNotesPath $ReleaseNotesPath `
    -BaselinePath $PreviousStatePath `
    -ForceFull:$Full `
    -NoReleaseNotes:$SkipReleaseNotes `
    -DoNotSaveState:$NoSaveState

Write-Output $res.ZipPath
