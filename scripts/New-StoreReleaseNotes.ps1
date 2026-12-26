<#
.SYNOPSIS
    Drafts or validates a Partner Center "What's new" release note from a
    version's CHANGELOG.md section.

.DESCRIPTION
    Extracts a version's section from CHANGELOG.md and converts it to the plain
    text the Microsoft Store expects: no markdown, hyphen bullets, and short
    section labels.

    Supports multi-paragraph Markdown list items where the first line is a
    concise synopsis and indented follow-up paragraphs carry implementation or
    usage details:
      - By default, emits only the synopsis line of each user-facing item so
        drafts stay concise and within the 1500-character Partner Center limit.
      - Pass -IncludeDetails to append each item's indented follow-up detail
        paragraphs as well.
      - Internal-only items (tagged <!-- internal --> on the synopsis line or
        any follow-up detail paragraph) are dropped completely, including all
        follow-up detail paragraphs.
      - Empty sections are suppressed automatically.

    The Store's "What's new in this version" field is plain text and capped at
    1500 characters. The generated note is reused verbatim as BOTH the GitHub
    Release body and the Partner Center text.

.PARAMETER Version
    The version to extract (e.g. '1.0.0' or 'v1.0.0'). Defaults to <Version> in
    Directory.Build.props.

.PARAMETER ChangelogPath
    Path to CHANGELOG.md. Defaults to the repository's CHANGELOG.md.

.PARAMETER OutFile
    Where to write or validate the release note. Defaults to
    store/release-notes/v<version>.txt. Pass '-' to write to stdout only.

.PARAMETER IncludeDetails
    Include indented follow-up detail paragraphs in addition to each list item's
    synopsis line.

.PARAMETER ValidateOnly
    Validate an existing release-notes file without regenerating it.

.PARAMETER AsError
    Exit non-zero if the result exceeds the 1500-character Store limit
    (used by CI). Without it, an overflow only warns during drafting.

.PARAMETER SelfTest
    Run offline self-tests for multi-paragraph parsing, internal-entry removal,
    validation, and Store limit enforcement, then exit.

.EXAMPLE
    pwsh .\scripts\New-StoreReleaseNotes.ps1

.EXAMPLE
    pwsh .\scripts\New-StoreReleaseNotes.ps1 -Version 1.0.0 -ValidateOnly

.EXAMPLE
    pwsh .\scripts\New-StoreReleaseNotes.ps1 -SelfTest
#>
[CmdletBinding()]
param(
    [string] $Version,
    [string] $ChangelogPath,
    [Alias('OutputPath')]
    [string] $OutFile,
    [switch] $IncludeDetails,
    [switch] $ValidateOnly,
    [switch] $AsError,
    [switch] $SelfTest
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$StoreLimit = 1500

function Convert-StoreInlineMarkdown {
    param([string] $Text)
    $t = $Text
    $t = [regex]::Replace($t, '<!--.*?-->', '')
    $t = [regex]::Replace($t, '\[([^\]]+)\]\([^)]+\)', '$1')
    $t = $t -replace '`', ''
    $t = $t -replace '\*\*', ''
    $t = $t -replace '(?<!\w)_([^_]+)_(?!\w)', '$1'
    $t = [regex]::Replace($t, '\s*\(#\d+\)', '')
    return $t.Trim()
}

function Test-StoreReleaseNotesText {
    param(
        [Parameter(Mandatory = $true)][string] $Text,
        [Parameter(Mandatory = $true)][string] $PathLabel,
        [int] $Limit = 1500
    )
    $normalized = ($Text -replace "`r", '').Trim()
    if ([string]::IsNullOrWhiteSpace($normalized)) {
        throw "Store release notes '$PathLabel' are empty."
    }
    if ($normalized.Length -gt $Limit) {
        throw "Store release notes '$PathLabel' are $($normalized.Length) characters (Partner Center limit: $Limit)."
    }
    if ($normalized -match '(?m)^#{1,6}\s' -or
        $normalized -match '\[[^\]]+\]\(https?://[^)]+\)' -or
        $normalized -match '\*\*[^*]+\*\*') {
        throw "Store release notes '$PathLabel' appear to contain Markdown syntax; Microsoft Store requires plain text."
    }
    if ($normalized -match '(?i)(https?://|\bwww\.)') {
        throw "Store release notes '$PathLabel' must not contain raw URLs (Partner Center does not linkify release notes)."
    }
    return $normalized.Length
}

function ConvertFrom-ChangelogSectionToStoreNotes {
    param(
        [Parameter(Mandatory = $true)][string] $TargetVersion,
        [Parameter(Mandatory = $true)][AllowEmptyString()][string[]] $ChangelogLines,
        [switch] $IncludeDetailParagraphs
    )

    $cleanVer = $TargetVersion.TrimStart('v', 'V')
    $escaped = [regex]::Escape($cleanVer)
    $startIndex = -1
    for ($i = 0; $i -lt $ChangelogLines.Count; $i++) {
        if ($ChangelogLines[$i] -match "^##\s+\[$escaped\]") {
            $startIndex = $i
            break
        }
    }
    if ($startIndex -lt 0) {
        throw "No '## [$cleanVer]' section found in changelog."
    }

    $sectionLines = [System.Collections.Generic.List[string]]::new()
    for ($i = $startIndex + 1; $i -lt $ChangelogLines.Count; $i++) {
        if ($ChangelogLines[$i] -match '^##\s+\[') { break }
        $sectionLines.Add($ChangelogLines[$i])
    }

    $sectionMap = @{
        'Added'      = 'New features:'
        'Changed'    = 'Changes:'
        'Fixed'      = 'Fixes:'
        'Removed'    = 'Removed:'
        'Deprecated' = 'Deprecated:'
        'Security'   = 'Security:'
    }

    $out = [System.Collections.Generic.List[string]]::new()
    $out.Add("DevTunnel UI $cleanVer - What's new")
    $out.Add('')

    $pendingLabel = $null
    $i = 0
    while ($i -lt $sectionLines.Count) {
        $line = $sectionLines[$i]

        # Drop reference-link definitions like "[1.0.0]: https://github.com/...".
        if ($line -match '^\[[^\]]+\]:\s+https?://') { $i++; continue }

        if ($line -match '^###\s+(.+?)\s*$') {
            $label = $sectionMap[$Matches[1].Trim()]
            if (-not $label) { $label = $Matches[1].Trim() + ':' }
            $pendingLabel = $label
            $i++
            continue
        }

        if ($line -match '^-\s+(.*)$') {
            $synopsisRaw = $Matches[1]
            $itemLines = [System.Collections.Generic.List[string]]::new()
            $itemLines.Add($line)
            $detailParagraphs = [System.Collections.Generic.List[string]]::new()
            $currentParagraph = [System.Collections.Generic.List[string]]::new()
            $i++

            while ($i -lt $sectionLines.Count) {
                $next = $sectionLines[$i]
                if ($next -match '^[ \t]+(\S.*)$') {
                    $itemLines.Add($next)
                    $currentParagraph.Add($Matches[1].Trim())
                    $i++
                    continue
                }
                if ([string]::IsNullOrWhiteSpace($next)) {
                    $lookahead = $i
                    while ($lookahead -lt $sectionLines.Count -and [string]::IsNullOrWhiteSpace($sectionLines[$lookahead])) {
                        $lookahead++
                    }
                    if ($lookahead -lt $sectionLines.Count -and $sectionLines[$lookahead] -match '^[ \t]+\S') {
                        if ($currentParagraph.Count -gt 0) {
                            $detailParagraphs.Add(($currentParagraph -join ' '))
                            $currentParagraph.Clear()
                        }
                        $i = $lookahead
                        continue
                    }
                }
                break
            }
            if ($currentParagraph.Count -gt 0) {
                $detailParagraphs.Add(($currentParagraph -join ' '))
            }

            $isInternal = $false
            foreach ($itemLine in $itemLines) {
                if ($itemLine -match '<!--\s*internal\s*-->') {
                    $isInternal = $true
                    break
                }
            }
            if ($isInternal) { continue }

            $synopsis = Convert-StoreInlineMarkdown $synopsisRaw
            if ([string]::IsNullOrWhiteSpace($synopsis)) { continue }

            if ($pendingLabel) {
                if ($out.Count -gt 2) { $out.Add('') }
                $out.Add($pendingLabel)
                $pendingLabel = $null
            }

            $out.Add("- $synopsis")
            if ($IncludeDetailParagraphs -and $detailParagraphs.Count -gt 0) {
                foreach ($paragraph in $detailParagraphs) {
                    $plain = Convert-StoreInlineMarkdown $paragraph
                    if (-not [string]::IsNullOrWhiteSpace($plain)) {
                        $out.Add("  $plain")
                    }
                }
            }
            continue
        }

        $i++
    }

    while ($out.Count -gt 0 -and [string]::IsNullOrWhiteSpace($out[$out.Count - 1])) {
        $out.RemoveAt($out.Count - 1)
    }

    return ($out -join "`n") + "`n"
}

if ($SelfTest) {
    $script:passed = 0
    $script:failed = 0
    function Invoke-NoteCase {
        param([string] $Name, [scriptblock] $Action)
        try {
            & $Action
            $script:passed++
            Write-Host "  [PASS] $Name"
        } catch {
            $script:failed++
            Write-Host "  [FAIL] ${Name}: $($_.Exception.Message)" -ForegroundColor Red
        }
    }

    $fixture = @(
        '# Changelog'
        ''
        '## [1.2.3] - 2026-12-24'
        ''
        '### Added'
        '- Support **user-mode** OpenSSH hosting (`devtunnelui-ssh.exe`) (#42).'
        ''
        '  Binds exclusively to _127.0.0.1_ with [docs](https://example.com).'
        ''
        '  Second detail paragraph explaining setup.'
        ''
        '- Internal CI pipeline refactor. <!-- internal -->'
        ''
        '  Follow-up detail mentioning internal scripts that must never appear.'
        ''
        '### Changed'
        '- Internal section with marker on detail line.'
        ''
        '  Marked internal here. <!-- internal -->'
        ''
        '### Fixed'
        '- Prevent reconnect loop on non-transient auth errors.'
        ''
        '[1.2.3]: https://github.com/shmuelie/dev-tunnel-ui/compare/v1.2.2...v1.2.3'
    )

    Invoke-NoteCase 'Extracts synopsis lines only by default and strips inline markdown' {
        $actual = ConvertFrom-ChangelogSectionToStoreNotes -TargetVersion '1.2.3' -ChangelogLines $fixture
        $expected = @(
            "DevTunnel UI 1.2.3 - What's new"
            ''
            'New features:'
            '- Support user-mode OpenSSH hosting (devtunnelui-ssh.exe).'
            ''
            'Fixes:'
            '- Prevent reconnect loop on non-transient auth errors.'
        ) -join "`n"
        $expected += "`n"
        if ($actual -cne $expected) {
            throw "Unexpected synopsis-only output:`n$actual"
        }
    }

    Invoke-NoteCase 'Drops multi-paragraph internal items and suppresses empty section headers' {
        $actual = ConvertFrom-ChangelogSectionToStoreNotes -TargetVersion '1.2.3' -ChangelogLines $fixture -IncludeDetailParagraphs
        if ($actual -match 'Internal CI|internal scripts|Internal section|Marked internal|Changes:') {
            throw "Internal content or empty section label survived:`n$actual"
        }
    }

    Invoke-NoteCase 'IncludeDetails appends plain-text follow-up detail paragraphs' {
        $actual = ConvertFrom-ChangelogSectionToStoreNotes -TargetVersion '1.2.3' -ChangelogLines $fixture -IncludeDetailParagraphs
        if (-not $actual.Contains("  Binds exclusively to 127.0.0.1 with docs.`n  Second detail paragraph explaining setup.")) {
            throw "Expected follow-up detail paragraphs in output:`n$actual"
        }
    }

    Invoke-NoteCase 'Rejects Markdown headings and bold text during validation' {
        $threw = $false
        try {
            [void](Test-StoreReleaseNotesText -Text "## Heading`n- **Bold** item" -PathLabel 'fixture.txt')
        } catch {
            $threw = $true
        }
        if (-not $threw) { throw 'Expected Markdown validation rejection.' }
    }

    Invoke-NoteCase 'Rejects raw URLs during validation' {
        $threw = $false
        try {
            [void](Test-StoreReleaseNotesText -Text "DevTunnel UI 1.2.3`n`nSee https://example.com/releases" -PathLabel 'fixture.txt')
        } catch {
            $threw = $true
        }
        if (-not $threw) { throw 'Expected raw URL validation rejection.' }
    }

    Invoke-NoteCase 'Rejects release notes exceeding 1500 characters' {
        $threw = $false
        try {
            [void](Test-StoreReleaseNotesText -Text ('A' * 1501) -PathLabel 'fixture.txt')
        } catch {
            $threw = $true
        }
        if (-not $threw) { throw 'Expected 1500-character limit rejection.' }
    }

    Write-Host "New-StoreReleaseNotes self-tests: $($script:passed) passed, $($script:failed) failed."
    if ($script:failed -gt 0) {
        throw "New-StoreReleaseNotes self-tests failed ($($script:failed) failure(s))."
    }
    return
}

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $ChangelogPath) {
    $ChangelogPath = Join-Path $repoRoot 'CHANGELOG.md'
}

if (-not $Version) {
    $propsPath = Join-Path $repoRoot 'Directory.Build.props'
    $node = Select-Xml -Path $propsPath -XPath '//PropertyGroup/Version' | Select-Object -First 1
    if (-not $node -or [string]::IsNullOrWhiteSpace($node.Node.InnerText)) {
        throw "Could not read <Version> from '$propsPath'."
    }
    $Version = $node.Node.InnerText.Trim()
}

$cleanVersion = $Version.TrimStart('v', 'V')
if ($cleanVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version '$Version' must be a 3-part SemVer value (e.g. 1.0.0 or v1.0.0)."
}

if ($ValidateOnly) {
    $targetPath = if ($OutFile) { $OutFile } else { Join-Path $repoRoot "store\release-notes\v$cleanVersion.txt" }
    if (-not (Test-Path -LiteralPath $targetPath -PathType Leaf)) {
        throw "Store release notes file not found: '$targetPath'."
    }
    $existing = [System.IO.File]::ReadAllText($targetPath, [System.Text.Encoding]::UTF8)
    $len = Test-StoreReleaseNotesText -Text $existing -PathLabel $targetPath -Limit $StoreLimit
    Write-Host "[OK] $targetPath ($len / $StoreLimit characters)" -ForegroundColor Green
    return
}

if (-not (Test-Path -LiteralPath $ChangelogPath -PathType Leaf)) {
    throw "CHANGELOG.md not found at '$ChangelogPath'."
}

$lines = [System.IO.File]::ReadAllLines($ChangelogPath, [System.Text.Encoding]::UTF8)
$text = ConvertFrom-ChangelogSectionToStoreNotes `
    -TargetVersion $cleanVersion `
    -ChangelogLines $lines `
    -IncludeDetailParagraphs:$IncludeDetails
$charCount = ($text -replace "`r", '').Length

if ($OutFile -eq '-') {
    Write-Output $text
} else {
    if (-not $OutFile) {
        $dir = Join-Path $repoRoot 'store\release-notes'
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $OutFile = Join-Path $dir "v$cleanVersion.txt"
    }
    $outParent = Split-Path -Parent $OutFile
    if ($outParent -and -not (Test-Path -LiteralPath $outParent -PathType Container)) {
        New-Item -ItemType Directory -Force -Path $outParent | Out-Null
    }
    [System.IO.File]::WriteAllText($OutFile, ($text -replace "`r", ''), (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Wrote $OutFile"
}

$message = "Store note for $cleanVersion is $charCount / $StoreLimit characters."
if ($charCount -gt $StoreLimit) {
    $over = "$message Trim it to fit the Microsoft Store limit before committing."
    if ($AsError) { throw $over }
    Write-Warning $over
} else {
    Write-Host $message -ForegroundColor Green
}
