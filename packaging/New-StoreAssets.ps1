<#
.SYNOPSIS
    Deterministically generate Microsoft Partner Center Store listing artwork PNGs from assets/logo.svg.
.DESCRIPTION
    Reads the canonical vector brand mark (assets/logo.svg) and generates all 7 Partner Center
    Store listing artwork PNGs under store/assets/:
      - Icon-300x300.png                  (300x300  - Square Store app icon)
      - StoreLogoSquare-1080x1080.png     (1080x1080 - 1:1 Store box art)
      - StoreLogo9x16-1440x2160.png       (1440x2160 - 2:3 Store poster art)
      - PromotionalArt16x9-1920x1080.png  (1920x1080 - Text-free 16:9 hero promotional art)
      - BoxArt-358x358.png                (358x358  - Medium promotional square)
      - FeatureBanner-1000x800.png        (1000x800 - Feature showcase banner)
      - CompactBanner-414x180.png         (414x180  - Compact wide Store banner)
    All generated promotional artwork is text-free for clean locale-neutral Store presentation.
.PARAMETER SourceSvg
    Optional path to the master SVG file. Defaults to assets/logo.svg.
.PARAMETER OutputDirectory
    Destination directory for generated Store artwork. Defaults to store/assets.
.PARAMETER Renderer
    SVG rasterizer backend: auto (default), edge, inkscape, or magick.
#>
[CmdletBinding()]
param(
    [string]$SourceSvg,

    [string]$OutputDirectory,

    [ValidateSet('auto', 'edge', 'inkscape', 'magick')]
    [string]$Renderer = 'auto'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path $PSScriptRoot -Parent
if (-not $SourceSvg) {
    $SourceSvg = Join-Path $repoRoot 'assets\logo.svg'
}
if (-not (Test-Path -LiteralPath $SourceSvg -PathType Leaf)) {
    throw "Source SVG not found: '$SourceSvg'."
}

if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot 'store\assets'
}
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null

function Resolve-Renderer {
    param([string]$Requested)

    $edgePaths = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Microsoft\Edge\Application\msedge.exe'),
        (Join-Path $env:ProgramFiles 'Microsoft\Edge\Application\msedge.exe')
    )
    $edgeExe = $edgePaths | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    $inkscapeCmd = Get-Command inkscape -ErrorAction SilentlyContinue
    $magickCmd = Get-Command magick -ErrorAction SilentlyContinue

    switch ($Requested) {
        'inkscape' {
            if (-not $inkscapeCmd) { throw 'Inkscape CLI not found on PATH.' }
            return [pscustomobject]@{ Kind = 'inkscape'; Path = $inkscapeCmd.Source }
        }
        'magick' {
            if (-not $magickCmd) { throw 'ImageMagick (magick) not found on PATH.' }
            return [pscustomobject]@{ Kind = 'magick'; Path = $magickCmd.Source }
        }
        'edge' {
            if (-not $edgeExe) { throw 'Microsoft Edge (msedge.exe) not found.' }
            return [pscustomobject]@{ Kind = 'edge'; Path = $edgeExe }
        }
        default {
            if ($inkscapeCmd) { return [pscustomobject]@{ Kind = 'inkscape'; Path = $inkscapeCmd.Source } }
            if ($magickCmd) { return [pscustomobject]@{ Kind = 'magick'; Path = $magickCmd.Source } }
            if ($edgeExe) { return [pscustomobject]@{ Kind = 'edge'; Path = $edgeExe } }
            throw 'No supported SVG rasterizer found (install Inkscape, ImageMagick, or Microsoft Edge).'
        }
    }
}

$backend = Resolve-Renderer -Requested $Renderer
Write-Host "Using SVG renderer: $($backend.Kind) ($($backend.Path))" -ForegroundColor Cyan

$tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) ("dtui-store-art-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null

function Render-SvgToPng {
    param(
        [Parameter(Mandatory)][string]$SvgContent,
        [Parameter(Mandatory)][int]$Width,
        [Parameter(Mandatory)][int]$Height,
        [Parameter(Mandatory)][string]$DestinationPng,
        [bool]$TransparentBackground = $false
    )

    $id = [guid]::NewGuid().ToString('N')
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)

    if ($backend.Kind -eq 'inkscape') {
        $svgFile = Join-Path $tmpDir "art-$Width-$Height-$id.svg"
        [System.IO.File]::WriteAllText($svgFile, $SvgContent, $utf8NoBom)
        & $backend.Path $svgFile --export-type=png --export-width=$Width --export-height=$Height --export-filename=$DestinationPng | Out-Null
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $DestinationPng)) {
            throw "Inkscape failed to render '$DestinationPng'."
        }
        return
    }

    if ($backend.Kind -eq 'magick') {
        $svgFile = Join-Path $tmpDir "art-$Width-$Height-$id.svg"
        [System.IO.File]::WriteAllText($svgFile, $SvgContent, $utf8NoBom)
        & $backend.Path -background none -density 384 $svgFile -resize "${Width}x${Height}!" $DestinationPng | Out-Null
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $DestinationPng)) {
            throw "ImageMagick failed to render '$DestinationPng'."
        }
        return
    }

    $htmlFile = Join-Path $tmpDir "art-$Width-$Height-$id.html"
    $profileDir = Join-Path $tmpDir "edge-$id"
    $bgStyle = if ($TransparentBackground) { 'transparent' } else { '#0B1628' }
    $bgArg = if ($TransparentBackground) { '--default-background-color=00000000' } else { '--default-background-color=0B1628FF' }
    $html = @"
<!DOCTYPE html>
<html>
<head><meta charset="utf-8"><style>
html, body { margin: 0; padding: 0; width: ${Width}px; height: ${Height}px; overflow: hidden; background: $bgStyle; }
svg { display: block; width: ${Width}px; height: ${Height}px; }
</style></head>
<body>$SvgContent</body>
</html>
"@
    [System.IO.File]::WriteAllText($htmlFile, $html, $utf8NoBom)
    $uri = [System.Uri]::new($htmlFile).AbsoluteUri
    $edgeArgs = @(
        '--headless=new',
        '--disable-gpu',
        '--no-sandbox',
        '--disable-extensions',
        '--disable-sync',
        '--disable-background-networking',
        '--no-first-run',
        '--hide-scrollbars',
        '--force-device-scale-factor=1',
        $bgArg,
        "--user-data-dir=`"$profileDir`"",
        "--window-size=$Width,$Height",
        "--screenshot=`"$DestinationPng`"",
        "`"$uri`""
    )

    $proc = Start-Process -FilePath $backend.Path -ArgumentList $edgeArgs -NoNewWindow -PassThru
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    $lastSize = -1
    $stableTicks = 0
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($proc.HasExited) { break }
        if (Test-Path -LiteralPath $DestinationPng -PathType Leaf) {
            $len = (Get-Item -LiteralPath $DestinationPng).Length
            if ($len -gt 0 -and $len -eq $lastSize) {
                $stableTicks++
                if ($stableTicks -ge 4) { break }
            }
            else {
                $lastSize = $len
                $stableTicks = 0
            }
        }
        Start-Sleep -Milliseconds 250
    }
    if (-not $proc.HasExited) {
        $null = $proc.WaitForExit(2000)
        if (-not $proc.HasExited) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        }
    }
    if (-not (Test-Path -LiteralPath $DestinationPng -PathType Leaf)) {
        throw "Microsoft Edge failed to render '$DestinationPng'."
    }
}

function Build-PromotionalArtSvg {
    param(
        [Parameter(Mandatory)][int]$Width,
        [Parameter(Mandatory)][int]$Height,
        [Parameter(Mandatory)][double]$EmblemFraction,
        [bool]$IncludeTopBar = $true,
        [bool]$IncludeTunnelArcs = $true
    )

    $minDim = [Math]::Min($Width, $Height)
    $emblemSize = [Math]::Round($minDim * $EmblemFraction, 2)
    $scale = [Math]::Round($emblemSize / 128.0, 6)
    $tx = [Math]::Round(($Width - $emblemSize) / 2.0, 2)
    $ty = [Math]::Round(($Height - $emblemSize) / 2.0, 2)

    $glow1X = [Math]::Round($Width * 0.84, 1)
    $glow1Y = [Math]::Round($Height * 0.22, 1)
    $glow1R = [Math]::Round($minDim * 0.44, 1)
    $glow2X = [Math]::Round($Width * 0.12, 1)
    $glow2Y = [Math]::Round($Height * 0.86, 1)
    $glow2R = [Math]::Round($minDim * 0.36, 1)

    $cx = [Math]::Round($Width / 2.0, 1)
    $cy = [Math]::Round($Height / 2.0, 1)
    $arc1R = [Math]::Round($emblemSize * 0.88, 1)
    $arc2R = [Math]::Round($emblemSize * 1.18, 1)
    $arc3R = [Math]::Round($emblemSize * 1.48, 1)
    $barH = [Math]::Max(4, [int][Math]::Round($minDim * 0.01))

    $topBarSvg = if ($IncludeTopBar) {
        "  <rect x=`"0`" y=`"0`" width=`"$Width`" height=`"$barH`" fill=`"url(#top-bar)`" />"
    } else { '' }

    $arcsSvg = if ($IncludeTunnelArcs) {
        @"
  <circle cx="$cx" cy="$cy" r="$arc1R" fill="none" stroke="#62D0FF" stroke-opacity="0.16" stroke-width="2" />
  <circle cx="$cx" cy="$cy" r="$arc2R" fill="none" stroke="#62D0FF" stroke-opacity="0.10" stroke-width="2" />
  <circle cx="$cx" cy="$cy" r="$arc3R" fill="none" stroke="#1982DC" stroke-opacity="0.12" stroke-width="2" />
"@
    } else { '' }

    return @"
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 $Width $Height" width="$Width" height="$Height" role="img" aria-label="DevTunnel UI Store Artwork">
  <defs>
    <linearGradient id="canvas-bg" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="#0B1628" />
      <stop offset="100%" stop-color="#0D315C" />
    </linearGradient>
    <linearGradient id="top-bar" x1="0" y1="0" x2="1" y2="0">
      <stop offset="0%" stop-color="#1982DC" />
      <stop offset="100%" stop-color="#62D0FF" />
    </linearGradient>
    <linearGradient id="icon-bg" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="#1982DC" />
      <stop offset="100%" stop-color="#0B5EA8" />
    </linearGradient>
    <radialGradient id="center-glow" cx="50%" cy="50%" r="50%">
      <stop offset="0%" stop-color="#62D0FF" stop-opacity="0.22" />
      <stop offset="100%" stop-color="#62D0FF" stop-opacity="0" />
    </radialGradient>
  </defs>
  <rect width="$Width" height="$Height" fill="url(#canvas-bg)" />
  <circle cx="$glow1X" cy="$glow1Y" r="$glow1R" fill="#62D0FF" fill-opacity="0.08" />
  <circle cx="$glow2X" cy="$glow2Y" r="$glow2R" fill="#62D0FF" fill-opacity="0.07" />
  <circle cx="$cx" cy="$cy" r="$arc2R" fill="url(#center-glow)" />
$arcsSvg
$topBarSvg
  <g transform="translate($tx, $ty) scale($scale)">
    <rect x="4" y="4" width="120" height="120" rx="28" fill="url(#icon-bg)" />
    <path d="M 28 96 V 64 A 36 36 0 0 1 100 64 V 96" fill="none" stroke="#FFFFFF" stroke-width="10" stroke-linecap="butt" />
    <path d="M 43 96 V 64 A 21 21 0 0 1 85 64 V 96" fill="none" stroke="#62D0FF" stroke-width="8.5" stroke-linecap="butt" />
    <circle cx="64" cy="70" r="10.5" fill="#FFFFFF" />
  </g>
</svg>
"@
}

try {
    $masterSvg = Get-Content -LiteralPath $SourceSvg -Raw

    # 1. Square Store app icon (300x300, transparent background from master SVG)
    $iconDest = Join-Path $OutputDirectory 'Icon-300x300.png'
    Render-SvgToPng -SvgContent $masterSvg -Width 300 -Height 300 -DestinationPng $iconDest -TransparentBackground $true
    Write-Host '  [OK] Icon-300x300.png (300x300)' -ForegroundColor Green

    # 2-7. Text-free Partner Center Store listing artwork variants
    $specs = @(
        @{ Name = 'StoreLogoSquare-1080x1080.png';    Width = 1080; Height = 1080; Fraction = 0.48; TopBar = $false; Arcs = $true },
        @{ Name = 'StoreLogo9x16-1440x2160.png';      Width = 1440; Height = 2160; Fraction = 0.46; TopBar = $false; Arcs = $true },
        @{ Name = 'PromotionalArt16x9-1920x1080.png'; Width = 1920; Height = 1080; Fraction = 0.46; TopBar = $true;  Arcs = $true },
        @{ Name = 'BoxArt-358x358.png';               Width = 358;  Height = 358;  Fraction = 0.54; TopBar = $false; Arcs = $true },
        @{ Name = 'FeatureBanner-1000x800.png';       Width = 1000; Height = 800;  Fraction = 0.46; TopBar = $true;  Arcs = $true },
        @{ Name = 'CompactBanner-414x180.png';        Width = 414;  Height = 180;  Fraction = 0.62; TopBar = $true;  Arcs = $false }
    )

    foreach ($spec in $specs) {
        $svg = Build-PromotionalArtSvg `
            -Width $spec.Width `
            -Height $spec.Height `
            -EmblemFraction $spec.Fraction `
            -IncludeTopBar $spec.TopBar `
            -IncludeTunnelArcs $spec.Arcs
        $dest = Join-Path $OutputDirectory $spec.Name
        Render-SvgToPng -SvgContent $svg -Width $spec.Width -Height $spec.Height -DestinationPng $dest -TransparentBackground $false

        $img = [System.Drawing.Image]::FromFile($dest)
        try {
            if ($img.Width -ne $spec.Width -or $img.Height -ne $spec.Height) {
                throw "Generated '$($spec.Name)' has dimensions $($img.Width)x$($img.Height), expected $($spec.Width)x$($spec.Height)."
            }
        }
        finally { $img.Dispose() }

        Write-Host "  [OK] $($spec.Name) ($($spec.Width)x$($spec.Height))" -ForegroundColor Green
    }
}
finally {
    Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
}
