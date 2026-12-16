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
$forbiddenNeedles = [System.Collections.Generic.List[string]]::new()
$forbiddenNeedles.Add($normalizedRoot)
$forbiddenNeedles.Add(($normalizedRoot -replace '\\', '/'))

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

    $ascii = [System.Text.Encoding]::ASCII.GetString($Bytes)
    $utf16 = [System.Text.Encoding]::Unicode.GetString($Bytes)
    $hits = [System.Collections.Generic.List[string]]::new()

    foreach ($needle in $Needles) {
        if ([string]::IsNullOrWhiteSpace($needle)) {
            continue
        }

        if ($ascii.IndexOf($needle, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $hits.Add("ASCII:$needle")
        }
        if ($utf16.IndexOf($needle, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $hits.Add("UTF16:$needle")
        }
    }

    return $hits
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
        return $ms.ToArray()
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

    $appBinaries = $zip.Entries | Where-Object {
        $_.FullName -imatch '^DevTunnelUi\.(App|Core|ViewModels)\.(exe|dll)$'
    }
    if (-not $appBinaries) {
        throw "No DevTunnelUi app binaries found inside '$resolvedMsix'."
    }

    foreach ($entry in $appBinaries) {
        $bytes = Read-ZipEntryBytes -Entry $entry
        $leaks = Find-LeakedPathsInBytes -Bytes $bytes -Needles $forbiddenNeedles.ToArray()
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
        $pdbEntries = $symZip.Entries | Where-Object { $_.FullName -ilike '*.pdb' }
        if (-not $pdbEntries) {
            throw "No .pdb file found inside '$resolvedSym'."
        }

        foreach ($pdb in $pdbEntries) {
            $bytes = Read-ZipEntryBytes -Entry $pdb
            $leaks = Find-LeakedPathsInBytes -Bytes $bytes -Needles $forbiddenNeedles.ToArray()
            if ($leaks.Count -gt 0) {
                $message = "Local workspace/profile paths found in symbol file '$($pdb.FullName)': $($leaks -join ', ')"
                if ($StrictSymbols) {
                    throw $message
                }
                Write-Warning $message
            }
            else {
                Write-Host "  [OK] $($pdb.FullName): no leaked workspace/profile paths" -ForegroundColor Green
            }
        }
    }
    finally {
        $symZip.Dispose()
    }
}
