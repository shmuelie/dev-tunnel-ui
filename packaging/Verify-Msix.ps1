<#
.SYNOPSIS
    Verify packaged MSIX contents and check binaries/symbols for leaked local workspace paths.
.DESCRIPTION
    Inspects a built .msix package (and optional .appxsym symbol archive) to confirm:
    1. THIRD-PARTY-NOTICES.txt is included in the MSIX payload and is non-empty.
    2. The shipped DevTunnelUi.App.exe binary does not embed the local repository workspace path
       or user profile directory.
    3. Optionally inspects the .appxsym PDB for leaked workspace paths under the repo root.
.PARAMETER MsixPath
    Path to the built .msix file.
.PARAMETER AppxSymPath
    Optional path to the built .appxsym file.
.PARAMETER WorkspaceRoot
    Local repository root path that must not appear in release binaries. Defaults to the repo root.
.PARAMETER StrictSymbols
    Fail if the native PDB inside .appxsym contains the local workspace root path.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$MsixPath,

    [string]$AppxSymPath,

    [string]$WorkspaceRoot,

    [switch]$StrictSymbols
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression.FileSystem

if (-not $WorkspaceRoot) {
    $WorkspaceRoot = Split-Path $PSScriptRoot -Parent
}

$resolvedMsix = (Resolve-Path -LiteralPath $MsixPath).Path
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

function Find-LeakedPathsInBytes {
    param(
        [Parameter(Mandatory)][byte[]]$Bytes,
        [Parameter(Mandatory)][string[]]$Needles
    )

    $latin1 = [System.Text.Encoding]::Latin1.GetString($Bytes)
    $hits = [System.Collections.Generic.List[string]]::new()

    foreach ($needle in $Needles) {
        if ([string]::IsNullOrWhiteSpace($needle)) {
            continue
        }

        if ($latin1.IndexOf($needle, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $hits.Add("ASCII:$needle")
        }

        $utf16Needle = [System.Text.Encoding]::Latin1.GetString([System.Text.Encoding]::Unicode.GetBytes($needle))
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

    $latin1 = [System.Text.Encoding]::Latin1.GetString($Bytes)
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

Write-Host "== Verifying MSIX package: $resolvedMsix ==" -ForegroundColor Cyan

$zip = [System.IO.Compression.ZipFile]::OpenRead($resolvedMsix)
try {
    $noticesEntry = $zip.Entries | Where-Object { $_.FullName -ieq 'THIRD-PARTY-NOTICES.txt' } | Select-Object -First 1
    if (-not $noticesEntry) {
        throw "THIRD-PARTY-NOTICES.txt is missing from MSIX package '$resolvedMsix'."
    }
    if ($noticesEntry.Length -lt 100) {
        throw "THIRD-PARTY-NOTICES.txt inside '$resolvedMsix' appears unexpectedly small ($($noticesEntry.Length) bytes)."
    }
    Write-Host "  [OK] THIRD-PARTY-NOTICES.txt present ($($noticesEntry.Length) bytes)" -ForegroundColor Green

    $appBinaries = @($zip.Entries | Where-Object {
        $_.FullName -imatch '^DevTunnelUi\.(App|Core|ViewModels|Proxy|Dsc)\.(exe|dll)$'
    })
    if ($appBinaries.Count -eq 0) {
        throw "No DevTunnelUi app binaries found inside '$resolvedMsix'."
    }

    $proxyEntry = $zip.Entries | Where-Object { $_.FullName -ieq 'DevTunnelUi.Proxy.exe' } | Select-Object -First 1
    if (-not $proxyEntry) {
        throw "Bundled ProxyCommand helper 'DevTunnelUi.Proxy.exe' is missing from MSIX package '$resolvedMsix'."
    }
    Write-Host "  [OK] DevTunnelUi.Proxy.exe present ($($proxyEntry.Length) bytes)" -ForegroundColor Green

    $dscEntry = $zip.Entries | Where-Object { $_.FullName -ieq 'DevTunnelUi.Dsc.exe' } | Select-Object -First 1
    if (-not $dscEntry) {
        throw "Bundled DSC v3 host 'DevTunnelUi.Dsc.exe' is missing from MSIX package '$resolvedMsix'."
    }
    Write-Host "  [OK] DevTunnelUi.Dsc.exe present ($($dscEntry.Length) bytes)" -ForegroundColor Green

    $dscManifests = @($zip.Entries | Where-Object { $_.FullName -imatch '^[^/\\]+\.dsc\.resource\.json$' })
    if ($dscManifests.Count -lt 3) {
        throw "Expected at least 3 root *.dsc.resource.json manifests inside '$resolvedMsix', found $($dscManifests.Count)."
    }
    Write-Host "  [OK] $($dscManifests.Count) root DSC v3 resource manifest(s) present" -ForegroundColor Green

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

if ($AppxSymPath -and (Test-Path -LiteralPath $AppxSymPath -PathType Leaf)) {
    $resolvedSym = (Resolve-Path -LiteralPath $AppxSymPath).Path
    Write-Host "== Verifying symbols archive: $resolvedSym ==" -ForegroundColor Cyan
    $symZip = [System.IO.Compression.ZipFile]::OpenRead($resolvedSym)
    try {
        $pdbEntries = @($symZip.Entries | Where-Object { $_.FullName -ilike '*.pdb' })
        if ($pdbEntries.Count -eq 0) {
            throw "No .pdb file found inside '$resolvedSym'."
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
