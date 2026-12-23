<#
.SYNOPSIS
    Deterministically regenerate all MSIX PNG and ICO icon assets from the vector SVG master.
.DESCRIPTION
    Reads the canonical SVG master (assets/logo.svg, falling back to assets/icon.svg) and
    generates all MSIX visual assets under src/DevTunnelUi.App/Assets/:
      - Square44x44Logo (+ targetsize 16/24/32/48/256 with unplated & lightunplated variants)
      - Square71x71Logo, Square150x150Logo, Square310x310Logo, Wide310x150Logo, SplashScreen
      - StoreLogo (50x50), AppLogo (96x96)
      - Multi-size ICOs (16, 24, 32, 48, 64, 256): app.ico, tray-idle.ico, tray-active.ico, tray-warning.ico
.PARAMETER SourceSvg
    Optional path to the master SVG file. Defaults to assets/logo.svg (or assets/icon.svg if absent).
.PARAMETER OutputDirectory
    Destination directory for generated MSIX assets. Defaults to src/DevTunnelUi.App/Assets.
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
    $logoCandidate = Join-Path $repoRoot 'assets\logo.svg'
    $iconCandidate = Join-Path $repoRoot 'assets\icon.svg'
    if (Test-Path -LiteralPath $logoCandidate -PathType Leaf) {
        $SourceSvg = $logoCandidate
    }
    elseif (Test-Path -LiteralPath $iconCandidate -PathType Leaf) {
        $SourceSvg = $iconCandidate
    }
    else {
        throw "Could not find master SVG at '$logoCandidate' or '$iconCandidate'."
    }
}

if (-not (Test-Path -LiteralPath $SourceSvg -PathType Leaf)) {
    throw "Source SVG not found: '$SourceSvg'."
}

if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot 'src\DevTunnelUi.App\Assets'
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

$tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) ("dtui-icons-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null

function Resize-PngFromBitmap {
    param(
        [Parameter(Mandatory)][System.Drawing.Bitmap]$SourceBitmap,
        [Parameter(Mandatory)][int]$Width,
        [Parameter(Mandatory)][int]$Height,
        [Parameter(Mandatory)][string]$DestinationPng
    )

    $dstBmp = [System.Drawing.Bitmap]::new($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $g = [System.Drawing.Graphics]::FromImage($dstBmp)
        try {
            $g.Clear([System.Drawing.Color]::Transparent)
            $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $g.DrawImage($SourceBitmap, (New-Object System.Drawing.Rectangle(0, 0, $Width, $Height)))
        }
        finally { $g.Dispose() }
        $dstBmp.Save($DestinationPng, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $dstBmp.Dispose() }
}

function Render-EdgeMasterStrip {
    param(
        [Parameter(Mandatory)][string[]]$SvgContents,
        [Parameter(Mandatory)][int]$TileSize
    )

    $count = $SvgContents.Count
    $stripW = $TileSize * $count
    $stripH = $TileSize
    $id = [guid]::NewGuid().ToString('N')
    $htmlFile = Join-Path $tmpDir "strip-$id.html"
    $rawPng = Join-Path $tmpDir "strip-$id.png"
    $profileDir = Join-Path $tmpDir "edge-$id"
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)

    $tilesHtml = ($SvgContents | ForEach-Object { "<div class='tile'>$_</div>" }) -join ''
    $html = @"
<!DOCTYPE html>
<html>
<head><meta charset="utf-8"><style>
html, body { margin: 0; padding: 0; width: ${stripW}px; height: ${stripH}px; overflow: hidden; background: transparent; }
#strip { display: flex; width: ${stripW}px; height: ${stripH}px; }
.tile { width: ${TileSize}px; height: ${TileSize}px; flex: 0 0 ${TileSize}px; overflow: hidden; }
.tile > svg { display: block; width: ${TileSize}px; height: ${TileSize}px; }
</style></head>
<body><div id="strip">$tilesHtml</div></body>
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
        '--default-background-color=00000000',
        "--user-data-dir=`"$profileDir`"",
        "--window-size=$stripW,$stripH",
        "--screenshot=`"$rawPng`"",
        "`"$uri`""
    )
    $proc = Start-Process -FilePath $backend.Path -ArgumentList $edgeArgs -NoNewWindow -PassThru
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    $lastSize = -1
    $stableTicks = 0
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($proc.HasExited) { break }
        if (Test-Path -LiteralPath $rawPng -PathType Leaf) {
            $len = (Get-Item -LiteralPath $rawPng).Length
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
    if (-not (Test-Path -LiteralPath $rawPng -PathType Leaf)) {
        throw "Microsoft Edge failed to render master strip '$rawPng'."
    }

    $stripBmp = [System.Drawing.Bitmap]::new($rawPng)
    try {
        $result = @()
        for ($i = 0; $i -lt $count; $i++) {
            $tile = [System.Drawing.Bitmap]::new($TileSize, $TileSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
            $g = [System.Drawing.Graphics]::FromImage($tile)
            try {
                $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
                $srcRect = New-Object System.Drawing.Rectangle(($i * $TileSize), 0, $TileSize, $TileSize)
                $dstRect = New-Object System.Drawing.Rectangle(0, 0, $TileSize, $TileSize)
                $g.DrawImage($stripBmp, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
            }
            finally { $g.Dispose() }
            $result += $tile
        }
        return ,$result
    }
    finally { $stripBmp.Dispose() }
}

$edgeMasters = $null

function Render-SvgToPng {
    param(
        [Parameter(Mandatory)][string]$SvgContent,
        [Parameter(Mandatory)][int]$Width,
        [Parameter(Mandatory)][int]$Height,
        [Parameter(Mandatory)][string]$DestinationPng,
        [int]$EdgeMasterIndex = 0
    )

    if ($backend.Kind -eq 'edge') {
        Resize-PngFromBitmap -SourceBitmap $edgeMasters[$EdgeMasterIndex] -Width $Width -Height $Height -DestinationPng $DestinationPng
        return
    }

    $id = [guid]::NewGuid().ToString('N')
    $svgFile = Join-Path $tmpDir "src-$Width-$Height-$id.svg"
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($svgFile, $SvgContent, $utf8NoBom)

    if ($backend.Kind -eq 'inkscape') {
        & $backend.Path $svgFile --export-type=png --export-width=$Width --export-height=$Height --export-filename=$DestinationPng | Out-Null
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $DestinationPng)) {
            throw "Inkscape failed to render '$DestinationPng'."
        }
        return
    }

    if ($backend.Kind -eq 'magick') {
        & $backend.Path -background none -density 384 $svgFile -resize "${Width}x${Height}!" $DestinationPng | Out-Null
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $DestinationPng)) {
            throw "ImageMagick failed to render '$DestinationPng'."
        }
        return
    }
}

function New-CenteredTilePng {
    param(
        [Parameter(Mandatory)][string]$EmblemPng,
        [Parameter(Mandatory)][int]$CanvasWidth,
        [Parameter(Mandatory)][int]$CanvasHeight,
        [Parameter(Mandatory)][int]$EmblemSize,
        [Parameter(Mandatory)][string]$DestinationPng
    )

    $emblem = [System.Drawing.Bitmap]::new($EmblemPng)
    try {
        $canvas = [System.Drawing.Bitmap]::new($CanvasWidth, $CanvasHeight, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        try {
            $g = [System.Drawing.Graphics]::FromImage($canvas)
            try {
                $g.Clear([System.Drawing.Color]::Transparent)
                $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
                $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
                $x = [int][Math]::Round(($CanvasWidth - $EmblemSize) / 2.0)
                $y = [int][Math]::Round(($CanvasHeight - $EmblemSize) / 2.0)
                $g.DrawImage($emblem, (New-Object System.Drawing.Rectangle($x, $y, $EmblemSize, $EmblemSize)))
            }
            finally { $g.Dispose() }
            $canvas.Save($DestinationPng, [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally { $canvas.Dispose() }
    }
    finally { $emblem.Dispose() }
}

function Write-MultiSizeIco {
    param(
        [Parameter(Mandatory)][string[]]$PngPaths,
        [Parameter(Mandatory)][int[]]$Sizes,
        [Parameter(Mandatory)][string]$DestinationIco
    )

    $pngData = $PngPaths | ForEach-Object { ,[System.IO.File]::ReadAllBytes($_) }
    $fs = [System.IO.File]::Create($DestinationIco)
    $bw = [System.IO.BinaryWriter]::new($fs)
    try {
        $bw.Write([uint16]0)
        $bw.Write([uint16]1)
        $bw.Write([uint16]$PngPaths.Count)
        $offset = 6 + (16 * $PngPaths.Count)
        for ($i = 0; $i -lt $PngPaths.Count; $i++) {
            $sz = $Sizes[$i]
            $bytes = $pngData[$i]
            $dimByte = [byte]($(if ($sz -ge 256) { 0 } else { $sz }))
            $bw.Write($dimByte)
            $bw.Write($dimByte)
            $bw.Write([byte]0)
            $bw.Write([byte]0)
            $bw.Write([uint16]1)
            $bw.Write([uint16]32)
            $bw.Write([uint32]$bytes.Length)
            $bw.Write([uint32]$offset)
            $offset += $bytes.Length
        }
        foreach ($bytes in $pngData) {
            $bw.Write($bytes)
        }
    }
    finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

function Add-StatusBadgeToSvg {
    param(
        [Parameter(Mandatory)][string]$BaseSvg,
        [Parameter(Mandatory)][string]$FillColor
    )

    $badge = @"
  <circle cx="102" cy="102" r="24" fill="#0B1628" />
  <circle cx="102" cy="102" r="18" fill="$FillColor" />
"@
    return ($BaseSvg -replace '</svg>', "$badge`n</svg>")
}

try {
    $masterSvg = Get-Content -LiteralPath $SourceSvg -Raw
    $activeSvg = Add-StatusBadgeToSvg -BaseSvg $masterSvg -FillColor '#23D160'
    $warningSvg = Add-StatusBadgeToSvg -BaseSvg $masterSvg -FillColor '#FFB900'

    if ($backend.Kind -eq 'edge') {
        $edgeMasters = Render-EdgeMasterStrip -SvgContents @($masterSvg, $activeSvg, $warningSvg) -TileSize 512
    }

    $squareTargets = @(
        @{ Name = 'Square44x44Logo.png'; Size = 44 },
        @{ Name = 'StoreLogo.png'; Size = 50 },
        @{ Name = 'Square71x71Logo.png'; Size = 71 },
        @{ Name = 'AppLogo.png'; Size = 96 },
        @{ Name = 'Square150x150Logo.png'; Size = 150 },
        @{ Name = 'Square310x310Logo.png'; Size = 310 }
    )

    foreach ($t in $squareTargets) {
        $dest = Join-Path $OutputDirectory $t.Name
        Render-SvgToPng -SvgContent $masterSvg -Width $t.Size -Height $t.Size -DestinationPng $dest -EdgeMasterIndex 0
        Write-Host "  [OK] $($t.Name) ($($t.Size)x$($t.Size))" -ForegroundColor Green
    }

    # Exact-pixel taskbar targetsize assets (standard, unplated, lightunplated)
    $targetSizes = @(16, 24, 32, 48, 256)
    $icoPngMap = @{}
    foreach ($sz in $targetSizes) {
        $basePath = Join-Path $OutputDirectory "Square44x44Logo.targetsize-$sz.png"
        Render-SvgToPng -SvgContent $masterSvg -Width $sz -Height $sz -DestinationPng $basePath -EdgeMasterIndex 0
        Copy-Item -LiteralPath $basePath -Destination (Join-Path $OutputDirectory "Square44x44Logo.targetsize-${sz}_altform-unplated.png") -Force
        Copy-Item -LiteralPath $basePath -Destination (Join-Path $OutputDirectory "Square44x44Logo.targetsize-${sz}_altform-lightunplated.png") -Force
        $icoPngMap[$sz] = $basePath
        Write-Host "  [OK] Square44x44Logo.targetsize-$sz (+ unplated/lightunplated)" -ForegroundColor Green
    }

    # Wide tile (310x150) and SplashScreen (620x300) centered on transparent canvas
    $emblem256 = $icoPngMap[256]
    New-CenteredTilePng -EmblemPng $emblem256 -CanvasWidth 310 -CanvasHeight 150 -EmblemSize 110 -DestinationPng (Join-Path $OutputDirectory 'Wide310x150Logo.png')
    Write-Host '  [OK] Wide310x150Logo.png (310x150)' -ForegroundColor Green
    New-CenteredTilePng -EmblemPng $emblem256 -CanvasWidth 620 -CanvasHeight 300 -EmblemSize 184 -DestinationPng (Join-Path $OutputDirectory 'SplashScreen.png')
    Write-Host '  [OK] SplashScreen.png (620x300)' -ForegroundColor Green

    # Multi-size ICOs (16, 24, 32, 48, 64, 256)
    $icoSizes = @(16, 24, 32, 48, 64, 256)
    $png64 = Join-Path $tmpDir 'base-64.png'
    Render-SvgToPng -SvgContent $masterSvg -Width 64 -Height 64 -DestinationPng $png64 -EdgeMasterIndex 0
    $icoPngMap[64] = $png64

    $baseIcoPngs = $icoSizes | ForEach-Object { $icoPngMap[$_] }
    Write-MultiSizeIco -PngPaths $baseIcoPngs -Sizes $icoSizes -DestinationIco (Join-Path $OutputDirectory 'app.ico')
    Copy-Item -LiteralPath (Join-Path $OutputDirectory 'app.ico') -Destination (Join-Path $OutputDirectory 'tray-idle.ico') -Force
    Write-Host '  [OK] app.ico & tray-idle.ico (16/24/32/48/64/256)' -ForegroundColor Green

    $trayVariants = @(
        @{ File = 'tray-active.ico'; Svg = $activeSvg; Index = 1 },
        @{ File = 'tray-warning.ico'; Svg = $warningSvg; Index = 2 }
    )
    foreach ($variant in $trayVariants) {
        $variantPngs = @()
        foreach ($sz in $icoSizes) {
            $p = Join-Path $tmpDir "$($variant.File)-$sz.png"
            Render-SvgToPng -SvgContent $variant.Svg -Width $sz -Height $sz -DestinationPng $p -EdgeMasterIndex $variant.Index
            $variantPngs += $p
        }
        Write-MultiSizeIco -PngPaths $variantPngs -Sizes $icoSizes -DestinationIco (Join-Path $OutputDirectory $variant.File)
        Write-Host "  [OK] $($variant.File) (16/24/32/48/64/256)" -ForegroundColor Green
    }
}
finally {
    if ($edgeMasters) {
        foreach ($bmp in $edgeMasters) {
            if ($bmp) { $bmp.Dispose() }
        }
    }
    Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
}
