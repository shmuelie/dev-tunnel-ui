<#
.SYNOPSIS
    Validate Microsoft Store listing metadata, capability justifications, screenshots, and release notes.
.DESCRIPTION
    Checks store/listing.json against Partner Center field limits, verifies all required capability
    justifications and privacy policy files exist, checks every screenshot exists with exact
    1920x1080 dimensions, and validates plain-text store/release-notes/v*.txt files (<= 1,500 chars).
.PARAMETER Version
    Optional SemVer version (e.g., 0.2.0 or v0.2.0) to require a matching store/release-notes/vX.Y.Z.txt file.
.PARAMETER StoreRoot
    Optional path to the store/ directory. Defaults to <repo>/store.
#>
[CmdletBinding()]
param(
    [string]$Version,

    [string]$StoreRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path $PSScriptRoot -Parent
if (-not $StoreRoot) {
    $StoreRoot = Join-Path $repoRoot 'store'
}

$listingPath = Join-Path $StoreRoot 'listing.json'
$schemaPath = Join-Path $StoreRoot 'listing.schema.json'
$justificationsPath = Join-Path $StoreRoot 'capability-justifications.md'
$privacyTextPath = Join-Path $StoreRoot 'privacy-policy.txt'
$releaseNotesDir = Join-Path $StoreRoot 'release-notes'

foreach ($required in @($listingPath, $schemaPath, $justificationsPath, $privacyTextPath)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Required Store asset missing: '$required'."
    }
}

$listing = Get-Content -LiteralPath $listingPath -Raw | ConvertFrom-Json
# Confirm schema parses cleanly as JSON
$null = Get-Content -LiteralPath $schemaPath -Raw | ConvertFrom-Json

function Assert-StringRange {
    param([string]$Field, [string]$Value, [int]$Min, [int]$Max)
    if ([string]::IsNullOrWhiteSpace($Value)) {
        throw "listing.json field '$Field' must not be empty."
    }
    if ($Value.Length -lt $Min -or $Value.Length -gt $Max) {
        throw "listing.json field '$Field' length $($Value.Length) is outside [$Min, $Max]."
    }
}

Assert-StringRange -Field 'appName' -Value $listing.appName -Min 1 -Max 200
Assert-StringRange -Field 'publisherDisplayName' -Value $listing.publisherDisplayName -Min 1 -Max 200
Assert-StringRange -Field 'shortDescription' -Value $listing.shortDescription -Min 10 -Max 300
Assert-StringRange -Field 'description' -Value $listing.description -Min 50 -Max 10000
Assert-StringRange -Field 'copyrightAndTrademark' -Value $listing.copyrightAndTrademark -Min 1 -Max 200

foreach ($urlField in @('privacyPolicyUrl', 'supportUrl', 'websiteUrl')) {
    $urlVal = [string]$listing.$urlField
    if ($urlVal -notmatch '^https://') {
        throw "listing.json field '$urlField' must be an HTTPS URL (got '$urlVal')."
    }
}

$features = @($listing.features)
if ($features.Count -lt 1 -or $features.Count -gt 20) {
    throw "listing.json 'features' must have 1-20 entries (found $($features.Count))."
}
for ($i = 0; $i -lt $features.Count; $i++) {
    Assert-StringRange -Field "features[$i]" -Value $features[$i] -Min 1 -Max 200
}

$searchTerms = @($listing.searchTerms)
if ($searchTerms.Count -lt 1 -or $searchTerms.Count -gt 7) {
    throw "listing.json 'searchTerms' must have 1-7 entries (found $($searchTerms.Count))."
}
for ($i = 0; $i -lt $searchTerms.Count; $i++) {
    Assert-StringRange -Field "searchTerms[$i]" -Value $searchTerms[$i] -Min 1 -Max 30
}

foreach ($cap in @('runFullTrust', 'privateNetworkClientServer', 'internetClient')) {
    Assert-StringRange -Field "capabilityJustifications.$cap" -Value ([string]$listing.capabilityJustifications.$cap) -Min 20 -Max 4000
}

$justificationsDoc = Get-Content -LiteralPath $justificationsPath -Raw
foreach ($cap in @('runFullTrust', 'privateNetworkClientServer', 'internetClient')) {
    if ($justificationsDoc -notmatch [regex]::Escape($cap)) {
        throw "capability-justifications.md must document capability '$cap'."
    }
}

$screenshots = @($listing.screenshots)
if ($screenshots.Count -lt 1 -or $screenshots.Count -gt 10) {
    throw "listing.json 'screenshots' must have 1-10 entries (found $($screenshots.Count))."
}

foreach ($shot in $screenshots) {
    Assert-StringRange -Field "screenshots($($shot.path)).caption" -Value $shot.caption -Min 5 -Max 200
    $absShot = Join-Path $repoRoot ($shot.path -replace '/', '\')
    if (-not (Test-Path -LiteralPath $absShot -PathType Leaf)) {
        throw "Screenshot file listed in listing.json not found: '$absShot'."
    }
    $img = [System.Drawing.Image]::FromFile($absShot)
    try {
        if ($img.Width -ne 1920 -or $img.Height -ne 1080) {
            throw "Screenshot '$($shot.path)' must be 1920x1080 (found $($img.Width)x$($img.Height))."
        }
    }
    finally { $img.Dispose() }
}
Write-Host "[OK] store/listing.json and $($screenshots.Count) desktop screenshot(s) validated" -ForegroundColor Green

$notesHelper = Join-Path $PSScriptRoot 'New-StoreReleaseNotes.ps1'
if ($Version) {
    $cleanVersion = $Version.TrimStart('v', 'V')
    & $notesHelper -Version $cleanVersion -ValidateOnly
}
else {
    $noteFiles = @(Get-ChildItem -LiteralPath $releaseNotesDir -Filter 'v*.txt' -File -ErrorAction SilentlyContinue)
    if ($noteFiles.Count -eq 0) {
        throw "No release note files (v*.txt) found in '$releaseNotesDir'."
    }
    foreach ($nf in $noteFiles) {
        $ver = [System.IO.Path]::GetFileNameWithoutExtension($nf.Name)
        & $notesHelper -Version $ver -OutputPath $nf.FullName -ValidateOnly
    }
}

Write-Host '[OK] All Microsoft Store listing checks passed.' -ForegroundColor Green
