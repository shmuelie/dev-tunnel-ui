<#
.SYNOPSIS
    Draft or validate plain-text Microsoft Store release notes from CHANGELOG.md.
.DESCRIPTION
    Extracts the requested semantic version section from CHANGELOG.md, converts Markdown formatting
    into clean plain text suitable for Microsoft Partner Center "What's new in this version",
    enforces the 1,500-character Partner Center limit, and writes store/release-notes/vX.Y.Z.txt
    (or validates an existing file with -ValidateOnly).
.PARAMETER Version
    Semantic version (e.g., 0.2.0 or v0.2.0). Defaults to <Version> in Directory.Build.props.
.PARAMETER ChangelogPath
    Path to CHANGELOG.md. Defaults to <repo>/CHANGELOG.md.
.PARAMETER OutputPath
    Destination path for the release notes file. Defaults to store/release-notes/v<Version>.txt.
.PARAMETER MaxLength
    Maximum allowed character count (default: 1500, Partner Center limit).
.PARAMETER ValidateOnly
    Validate the existing release-notes file without overwriting it.
.PARAMETER Truncate
    If the converted changelog text exceeds MaxLength, trim trailing bullet items cleanly to fit
    and append a pointer to the full GitHub release notes.
#>
[CmdletBinding()]
param(
    [string]$Version,

    [string]$ChangelogPath,

    [string]$OutputPath,

    [ValidateRange(100, 1500)]
    [int]$MaxLength = 1500,

    [switch]$ValidateOnly,

    [switch]$Truncate
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
if (-not $ChangelogPath) {
    $ChangelogPath = Join-Path $repoRoot 'CHANGELOG.md'
}

if (-not $Version) {
    $propsPath = Join-Path $repoRoot 'Directory.Build.props'
    [xml]$propsXml = Get-Content -LiteralPath $propsPath -Raw
    $verNode = $propsXml.SelectSingleNode('//PropertyGroup/Version')
    if (-not $verNode -or [string]::IsNullOrWhiteSpace($verNode.InnerText)) {
        throw "Could not read <Version> from '$propsPath'."
    }
    $Version = $verNode.InnerText.Trim()
}

$cleanVersion = $Version.TrimStart('v', 'V')
if ($cleanVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version '$Version' must be a 3-part SemVer value (e.g., 0.2.0 or v0.2.0)."
}

if (-not $OutputPath) {
    $OutputPath = Join-Path $repoRoot "store\release-notes\v$cleanVersion.txt"
}

function Test-ReleaseNotesText {
    param(
        [Parameter(Mandatory)][string]$Text,
        [Parameter(Mandatory)][string]$PathLabel,
        [Parameter(Mandatory)][int]$Limit
    )

    $trimmed = $Text.Trim()
    if ([string]::IsNullOrWhiteSpace($trimmed)) {
        throw "Release notes '$PathLabel' is empty."
    }

    if ($trimmed.Length -gt $Limit) {
        throw "Release notes '$PathLabel' is $($trimmed.Length) characters, exceeding the $Limit-character Partner Center limit."
    }

    if ($trimmed -match '(?m)^#{1,6}\s' -or $trimmed -match '\[[^\]]+\]\(https?://[^\)]+\)' -or $trimmed -match '\*\*[^*]+\*\*') {
        throw "Release notes '$PathLabel' appears to contain Markdown syntax; Microsoft Store requires plain text."
    }

    Write-Host "[OK] $PathLabel ($($trimmed.Length) / $Limit characters)" -ForegroundColor Green
}

if ($ValidateOnly) {
    if (-not (Test-Path -LiteralPath $OutputPath -PathType Leaf)) {
        throw "Store release notes file not found: '$OutputPath'."
    }
    $existing = Get-Content -LiteralPath $OutputPath -Raw
    Test-ReleaseNotesText -Text $existing -PathLabel $OutputPath -Limit $MaxLength
    return
}

if (-not (Test-Path -LiteralPath $ChangelogPath -PathType Leaf)) {
    throw "Changelog not found at '$ChangelogPath'."
}

$lines = Get-Content -LiteralPath $ChangelogPath
$escapedVersion = [regex]::Escape($cleanVersion)
$inSection = $false
$sectionLines = [System.Collections.Generic.List[string]]::new()

foreach ($line in $lines) {
    if ($line -match "^##\s+\[$escapedVersion\]") {
        $inSection = $true
        continue
    }
    if ($inSection -and $line -match '^##\s+\[') {
        break
    }
    if ($inSection) {
        $sectionLines.Add($line)
    }
}

if (-not $inSection -or $sectionLines.Count -eq 0) {
    throw "Version section '## [$cleanVersion]' not found in '$ChangelogPath'."
}

function Convert-MarkdownLineToPlainText {
    param([string]$InputLine)

    $s = $InputLine
    # Strip markdown links [text](url) -> text
    $s = [regex]::Replace($s, '\[([^\]]+)\]\([^\)]+\)', '$1')
    # Strip bold/italic markers and backticks
    $s = $s -replace '\*\*([^*]+)\*\*', '$1'
    $s = $s -replace '\*([^*]+)\*', '$1'
    $s = $s -replace '`([^`]+)`', '$1'
    # Strip trailing PR/issue numbers like " (#42)"
    $s = [regex]::Replace($s, '\s*\(#\d+\)', '')
    # Normalize unicode dashes to ASCII hyphen
    $s = $s -replace "[\u2013\u2014]", '-'
    return $s.Trim()
}

$outLines = [System.Collections.Generic.List[string]]::new()
$outLines.Add("What's new in DevTunnel UI $cleanVersion")
$outLines.Add('')

foreach ($raw in $sectionLines) {
    $t = $raw.Trim()
    if ([string]::IsNullOrWhiteSpace($t)) {
        continue
    }
    if ($t -match '^###\s+(.+)$') {
        if ($outLines.Count -gt 2) {
            $outLines.Add('')
        }
        $outLines.Add("$($Matches[1].Trim()):")
        continue
    }
    if ($t -match '^-\s+(.+)$') {
        $cleanBullet = Convert-MarkdownLineToPlainText -InputLine $Matches[1]
        $outLines.Add("- $cleanBullet")
    }
}

$result = ($outLines -join "`n").Trim()

if ($result.Length -gt $MaxLength) {
    if (-not $Truncate) {
        throw "Converted release notes for v$cleanVersion are $($result.Length) characters (limit: $MaxLength). Re-run with -Truncate or manually summarize '$OutputPath'."
    }

    $footer = "`n`nFull release notes: https://github.com/shmuelie/dev-tunnel-ui/releases/tag/v$cleanVersion"
    $budget = $MaxLength - $footer.Length
    $kept = [System.Collections.Generic.List[string]]::new()
    $len = 0
    foreach ($line in $outLines) {
        $addLen = $line.Length + $(if ($kept.Count -gt 0) { 1 } else { 0 })
        if (($len + $addLen) -gt $budget) {
            break
        }
        $kept.Add($line)
        $len += $addLen
    }
    while ($kept.Count -gt 0 -and ($kept[$kept.Count - 1] -eq '' -or $kept[$kept.Count - 1].EndsWith(':'))) {
        $kept.RemoveAt($kept.Count - 1)
    }
    $result = (($kept -join "`n").TrimEnd() + $footer).Trim()
}

$outDir = Split-Path $OutputPath -Parent
if (-not (Test-Path -LiteralPath $outDir -PathType Container)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($OutputPath, ($result + "`n"), $utf8NoBom)

Test-ReleaseNotesText -Text $result -PathLabel $OutputPath -Limit $MaxLength
