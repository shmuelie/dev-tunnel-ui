<#
.SYNOPSIS
    Generates MSIX package icons and Microsoft Store Partner Center visual assets
    matching the canonical DevTunnel UI vector brand geometry (assets/logo.svg).

.DESCRIPTION
    Deterministically renders anti-aliased 32-bit PNG visual assets and
    multi-resolution Win32 icons (app.ico and tray-*.ico) using Windows GDI+
    (System.Drawing) with zero external tool dependencies. Works under both
    Windows PowerShell 5.1 and PowerShell 7 (delegating the GDI+ render pass to
    powershell.exe when invoked from PowerShell Core).

    Generated outputs:
    - MSIX package assets in src/DevTunnelUi.App/Assets/ (base scale-100,
      scale-125/150/200/400, Square44x44Logo targetsize 16/24/32/48/256 plain,
      unplated, and light-unplated variants, AppLogo, SplashScreen, and
      multi-size ICOs: app.ico, tray-idle.ico, tray-active.ico, tray-warning.ico).
    - Partner Center Store listing artwork in store/assets/:
        * store-logo-300x300.png    (Icon, 1:1 300x300)
        * poster-art-1440x2160.png  (StoreLogo9x16, 2:3 1440x2160)
        * box-art-1080x1080.png     (StoreLogoSquare, 1:1 1080x1080)
        * super-hero-1920x1080.png  (PromotionalArt16x9, 16:9 1920x1080, text-free)
        * square-icon-358x358.png   (SquareIcon358X358, 358x358)
        * background-1000x800.png   (BackgroundImage1000X800, 1000x800, text-free)
        * promotional-414x180.png   (PromotionalArtwork414X180, 414x180)

.PARAMETER Scope
    Which asset groups to generate: 'All' (default), 'Store', or 'Msix'.

.PARAMETER RepoRoot
    Optional repository root path. Defaults to the parent of scripts/.

.EXAMPLE
    pwsh .\scripts\New-StoreAssets.ps1
#>
[CmdletBinding()]
param(
    [ValidateSet('All', 'Store', 'Msix')]
    [string] $Scope = 'All',
    [string] $RepoRoot
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $RepoRoot) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
$RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path

# System.Drawing in .NET Framework 4.8 is built into every Windows host without
# external NuGet packages. Delegate to Windows PowerShell 5.1 when invoked from
# PowerShell 7 so this script works identically in local dev and CI.
if ($PSVersionTable.PSEdition -ne 'Desktop') {
    $winPs = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    if (-not (Test-Path -LiteralPath $winPs)) {
        throw "Windows PowerShell 5.1 not found at $winPs."
    }
    & $winPs -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $PSCommandPath -Scope $Scope -RepoRoot $RepoRoot
    if ($LASTEXITCODE -ne 0) {
        throw "New-StoreAssets.ps1 failed under Windows PowerShell with exit code $LASTEXITCODE."
    }
    return
}

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param(
        [float] $X,
        [float] $Y,
        [float] $Width,
        [float] $Height,
        [float] $Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = [Math]::Min($Radius, [Math]::Min($Width, $Height) / 2.0)
    if ($r -le 0.01) {
        $path.AddRectangle([System.Drawing.RectangleF]::new($X, $Y, $Width, $Height))
        return $path
    }
    $d = [float]($r * 2.0)
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $Width - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $Width - $d, $Y + $Height - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $Height - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-TunnelArchPath {
    param(
        [float] $CenterX,
        [float] $CenterY,
        [float] $Radius,
        [float] $BottomY
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]($Radius * 2.0)
    $path.AddLine([float]($CenterX - $Radius), $BottomY, [float]($CenterX - $Radius), $CenterY)
    $path.AddArc([float]($CenterX - $Radius), [float]($CenterY - $Radius), $d, $d, 180, 180)
    $path.AddLine([float]($CenterX + $Radius), $CenterY, [float]($CenterX + $Radius), $BottomY)
    return $path
}

function Set-HighQualityGraphics {
    param([System.Drawing.Graphics] $G)
    $G.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $G.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $G.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $G.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $G.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
}

function Draw-SquareMark {
    param(
        [System.Drawing.Graphics] $G,
        [float] $OriginX,
        [float] $OriginY,
        [float] $Size,
        [switch] $LightTheme,
        [switch] $FullBleedPlate,
        [object] $BadgeColor = $null
    )
    # Coordinates mirror assets/logo.svg on a 128x128 virtual grid.
    $s = [float]($Size / 128.0)

    $bgTop = if ($LightTheme) {
        [System.Drawing.Color]::FromArgb(255, 29, 140, 232)
    } else {
        [System.Drawing.Color]::FromArgb(255, 25, 130, 220)
    }
    $bgBot = [System.Drawing.Color]::FromArgb(255, 11, 94, 168)
    $outerArchColor = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
    $innerArchColor = [System.Drawing.Color]::FromArgb(255, 98, 208, 255)

    $pad = if ($FullBleedPlate) { 0.0 } else { 4.0 }
    $plateX = [float]($OriginX + $pad * $s)
    $plateY = [float]($OriginY + $pad * $s)
    $plateW = [float]((128.0 - 2.0 * $pad) * $s)
    $plateH = $plateW
    $radius = if ($FullBleedPlate) { [float]0.0 } else { [float](28.0 * $s) }

    $plateRect = [System.Drawing.RectangleF]::new($plateX, $plateY, $plateW, $plateH)
    $plateBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($plateRect, $bgTop, $bgBot, 45.0)
    $platePath = New-RoundedRectPath -X $plateX -Y $plateY -Width $plateW -Height $plateH -Radius $radius
    try {
        $G.FillPath($plateBrush, $platePath)
        if ($LightTheme -and -not $FullBleedPlate) {
            $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(140, 11, 74, 136), [float][Math]::Max(1.0, 2.0 * $s))
            try { $G.DrawPath($borderPen, $platePath) } finally { $borderPen.Dispose() }
        }
    } finally {
        $plateBrush.Dispose()
        $platePath.Dispose()
    }

    $cx = [float]($OriginX + 64.0 * $s)
    $cy = [float]($OriginY + 64.0 * $s)
    $bottomY = [float]($OriginY + 96.0 * $s)

    # Outer white tunnel arch (r = 36, stroke = 10)
    $outerPath = New-TunnelArchPath -CenterX $cx -CenterY $cy -Radius ([float](36.0 * $s)) -BottomY $bottomY
    $outerPen = New-Object System.Drawing.Pen($outerArchColor, [float][Math]::Max(1.5, 10.0 * $s))
    $outerPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Flat
    $outerPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Flat
    try {
        $G.DrawPath($outerPen, $outerPath)
    } finally {
        $outerPen.Dispose()
        $outerPath.Dispose()
    }

    # Inner cyan tunnel arch (r = 21, stroke = 8.5)
    $innerPath = New-TunnelArchPath -CenterX $cx -CenterY $cy -Radius ([float](21.0 * $s)) -BottomY $bottomY
    $innerPen = New-Object System.Drawing.Pen($innerArchColor, [float][Math]::Max(1.3, 8.5 * $s))
    $innerPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Flat
    $innerPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Flat
    try {
        $G.DrawPath($innerPen, $innerPath)
    } finally {
        $innerPen.Dispose()
        $innerPath.Dispose()
    }

    # Center portal node (cx = 64, cy = 70, r = 10.5)
    $dotR = [float](10.5 * $s)
    $dotBrush = New-Object System.Drawing.SolidBrush($outerArchColor)
    try {
        $G.FillEllipse($dotBrush, [float]($cx - $dotR), [float]($OriginY + 70.0 * $s - $dotR), [float]($dotR * 2.0), [float]($dotR * 2.0))
    } finally {
        $dotBrush.Dispose()
    }

    # Optional status badge for system tray variants (cx = 102, cy = 102)
    if ($null -ne $BadgeColor) {
        $bx = [float]($OriginX + 102.0 * $s)
        $by = [float]($OriginY + 102.0 * $s)
        $ringR = [float](24.0 * $s)
        $fillR = [float](18.0 * $s)
        $ringBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 11, 22, 40))
        $fillBrush = New-Object System.Drawing.SolidBrush(([System.Drawing.Color]$BadgeColor))
        try {
            $G.FillEllipse($ringBrush, [float]($bx - $ringR), [float]($by - $ringR), [float]($ringR * 2.0), [float]($ringR * 2.0))
            $G.FillEllipse($fillBrush, [float]($bx - $fillR), [float]($by - $fillR), [float]($fillR * 2.0), [float]($fillR * 2.0))
        } finally {
            $ringBrush.Dispose()
            $fillBrush.Dispose()
        }
    }
}

function Save-SquareIconPng {
    param(
        [string] $Path,
        [int] $Size,
        [switch] $LightTheme,
        [switch] $FullBleedPlate
    )
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        Set-HighQualityGraphics -G $g
        $g.Clear([System.Drawing.Color]::Transparent)
        Draw-SquareMark -G $g -OriginX 0 -OriginY 0 -Size $Size -LightTheme:$LightTheme -FullBleedPlate:$FullBleedPlate
        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

function Save-CenteredCanvasIconPng {
    param(
        [string] $Path,
        [int] $Width,
        [int] $Height,
        [float] $EmblemFraction
    )
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        Set-HighQualityGraphics -G $g
        $g.Clear([System.Drawing.Color]::Transparent)
        $emblemSize = [float]([Math]::Min($Width, $Height) * $EmblemFraction)
        $ox = [float](($Width - $emblemSize) / 2.0)
        $oy = [float](($Height - $emblemSize) / 2.0)
        Draw-SquareMark -G $g -OriginX $ox -OriginY $oy -Size $emblemSize
        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

function Save-MultiSizeIco {
    param(
        [string] $Path,
        [int[]] $Sizes = @(16, 24, 32, 48, 64, 256),
        [object] $BadgeColor = $null
    )
    $pngBuffers = [System.Collections.Generic.List[byte[]]]::new()
    foreach ($sz in $Sizes) {
        $bmp = New-Object System.Drawing.Bitmap($sz, $sz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $ms = New-Object System.IO.MemoryStream
        try {
            Set-HighQualityGraphics -G $g
            $g.Clear([System.Drawing.Color]::Transparent)
            Draw-SquareMark -G $g -OriginX 0 -OriginY 0 -Size $sz -BadgeColor $BadgeColor
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            $pngBuffers.Add($ms.ToArray())
        } finally {
            $ms.Dispose()
            $g.Dispose()
            $bmp.Dispose()
        }
    }

    $fs = [System.IO.File]::Create($Path)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        $bw.Write([uint16]0)
        $bw.Write([uint16]1)
        $bw.Write([uint16]$Sizes.Count)

        $offset = 6 + (16 * $Sizes.Count)
        for ($i = 0; $i -lt $Sizes.Count; $i++) {
            $dim = if ($Sizes[$i] -ge 256) { [byte]0 } else { [byte]$Sizes[$i] }
            $data = $pngBuffers[$i]
            $bw.Write($dim)
            $bw.Write($dim)
            $bw.Write([byte]0)
            $bw.Write([byte]0)
            $bw.Write([uint16]1)
            $bw.Write([uint16]32)
            $bw.Write([uint32]$data.Length)
            $bw.Write([uint32]$offset)
            $offset += $data.Length
        }
        foreach ($data in $pngBuffers) {
            $bw.Write($data)
        }
    } finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

function Draw-AmbientCanvas {
    param(
        [System.Drawing.Graphics] $G,
        [int] $Width,
        [int] $Height
    )
    $fullRect = [System.Drawing.Rectangle]::new(0, 0, $Width, $Height)
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $fullRect,
        [System.Drawing.Color]::FromArgb(255, 11, 22, 40),
        [System.Drawing.Color]::FromArgb(255, 13, 49, 92),
        135.0
    )
    try { $G.FillRectangle($bgBrush, $fullRect) } finally { $bgBrush.Dispose() }

    # Subtle architectural grid lines
    $gridStep = [int][Math]::Max(24, [Math]::Round([Math]::Min($Width, $Height) / 14.0))
    $gridPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(18, 98, 208, 255), 1.0)
    try {
        for ($x = $gridStep; $x -lt $Width; $x += $gridStep) {
            $G.DrawLine($gridPen, $x, 0, $x, $Height)
        }
        for ($y = $gridStep; $y -lt $Height; $y += $gridStep) {
            $G.DrawLine($gridPen, 0, $y, $Width, $y)
        }
    } finally {
        $gridPen.Dispose()
    }

    # Soft azure and cyan radial glows concentrated in upper two-thirds
    $glows = @(
        @{ X = $Width * 0.26; Y = $Height * 0.30; Rx = $Width * 0.44; Ry = $Height * 0.46; Color = [System.Drawing.Color]::FromArgb(56, 25, 130, 220) },
        @{ X = $Width * 0.74; Y = $Height * 0.32; Rx = $Width * 0.44; Ry = $Height * 0.46; Color = [System.Drawing.Color]::FromArgb(46, 98, 208, 255) }
    )
    foreach ($gl in $glows) {
        $gp = New-Object System.Drawing.Drawing2D.GraphicsPath
        $gp.AddEllipse([float]($gl.X - $gl.Rx), [float]($gl.Y - $gl.Ry), [float]($gl.Rx * 2.0), [float]($gl.Ry * 2.0))
        $pgb = New-Object System.Drawing.Drawing2D.PathGradientBrush($gp)
        $pgb.CenterColor = $gl.Color
        $pgb.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 11, 22, 40))
        try { $G.FillPath($pgb, $gp) } finally { $pgb.Dispose(); $gp.Dispose() }
    }
}

function Draw-BottomOverlayFade {
    param(
        [System.Drawing.Graphics] $G,
        [int] $Width,
        [int] $Height,
        [double] $StartFraction = 0.66,
        [int] $BottomAlpha = 160
    )
    $fadeTop = [int][Math]::Round($Height * $StartFraction)
    $fadeRect = [System.Drawing.Rectangle]::new(0, $fadeTop, $Width, $Height - $fadeTop)
    $fadeBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $fadeRect,
        [System.Drawing.Color]::FromArgb(0, 8, 16, 30),
        [System.Drawing.Color]::FromArgb($BottomAlpha, 8, 16, 30),
        90.0
    )
    try { $G.FillRectangle($fadeBrush, $fadeRect) } finally { $fadeBrush.Dispose() }
}

function Draw-GeometricHeroMotif {
    param(
        [System.Drawing.Graphics] $G,
        [int] $Width,
        [int] $Height
    )
    # Strictly text-free and UI-free geometric tunnel motif centered in the
    # upper two-thirds (Microsoft Store 16:9 Super Hero & 1000x800 Background).
    $minDim = [Math]::Min($Width, $Height)
    $cx = [float]($Width * 0.5)
    $cy = [float]($Height * 0.40)

    # Concentric ambient relay rings radiating from the portal
    $ringSpecs = @(
        @{ R = $minDim * 0.24; Alpha = 46; W = 2.0 },
        @{ R = $minDim * 0.34; Alpha = 34; W = 2.0 },
        @{ R = $minDim * 0.45; Alpha = 24; W = 1.8 },
        @{ R = $minDim * 0.58; Alpha = 16; W = 1.5 }
    )
    foreach ($ring in $ringSpecs) {
        $r = [float]$ring.R
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb($ring.Alpha, 98, 208, 255), [float]$ring.W)
        try {
            $G.DrawEllipse($pen, [float]($cx - $r), [float]($cy - $r), [float]($r * 2.0), [float]($r * 2.0))
        } finally {
            $pen.Dispose()
        }
    }

    # Horizontal relay signal beams (left/right symmetry, pure abstract geometry)
    $beamY = $cy
    $beamGap = [float]($minDim * 0.22)
    $beamSpan = [float]([Math]::Max($minDim * 0.14, ($Width * 0.42) - $beamGap))
    $beamPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(72, 98, 208, 255), [float][Math]::Max(2.0, $minDim * 0.003))
    $beamPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $beamPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    try {
        foreach ($offsetFactor in @(-0.075, 0.0, 0.075)) {
            $y = [float]($beamY + $minDim * $offsetFactor)
            $lenScale = if ($offsetFactor -eq 0.0) { 1.0 } else { 0.72 }
            $G.DrawLine($beamPen, [float]($cx - $beamGap - $beamSpan * $lenScale), $y, [float]($cx - $beamGap), $y)
            $G.DrawLine($beamPen, [float]($cx + $beamGap), $y, [float]($cx + $beamGap + $beamSpan * $lenScale), $y)
        }
    } finally {
        $beamPen.Dispose()
    }

    # Endpoint relay nodes on the horizontal beams
    $nodeBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(170, 98, 208, 255))
    $nodeR = [float][Math]::Max(4.0, $minDim * 0.009)
    try {
        foreach ($side in @(-1.0, 1.0)) {
            $nx = [float]($cx + $side * ($beamGap + $beamSpan))
            $G.FillEllipse($nodeBrush, [float]($nx - $nodeR), [float]($beamY - $nodeR), [float]($nodeR * 2.0), [float]($nodeR * 2.0))
        }
    } finally {
        $nodeBrush.Dispose()
    }

    # Back layered depth cards behind the center emblem
    $emblemSize = [float]($minDim * 0.36)
    $ex = [float]($cx - $emblemSize / 2.0)
    $ey = [float]($cy - $emblemSize / 2.0)
    $cardRadius = [float]($emblemSize * (28.0 / 128.0))
    foreach ($layer in @(
        @{ Dx = -0.10; Dy = -0.07; Alpha = 40 },
        @{ Dx = 0.10;  Dy = 0.07;  Alpha = 50 }
    )) {
        $lx = [float]($ex + $emblemSize * $layer.Dx)
        $ly = [float]($ey + $emblemSize * $layer.Dy)
        $lp = New-RoundedRectPath -X $lx -Y $ly -Width $emblemSize -Height $emblemSize -Radius $cardRadius
        $lb = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb($layer.Alpha, 25, 130, 220))
        $lpen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb($layer.Alpha + 40, 98, 208, 255), [float][Math]::Max(1.5, $minDim * 0.002))
        try {
            $G.FillPath($lb, $lp)
            $G.DrawPath($lpen, $lp)
        } finally {
            $lpen.Dispose(); $lb.Dispose(); $lp.Dispose()
        }
    }

    # Center DevTunnel UI brand emblem
    Draw-SquareMark -G $G -OriginX $ex -OriginY $ey -Size $emblemSize

    # Subtle bottom-third fade for Store UI overlays
    Draw-BottomOverlayFade -G $G -Width $Width -Height $Height -StartFraction 0.66 -BottomAlpha 165
}

function Save-TitledCardPng {
    param(
        [string] $Path,
        [int] $Width,
        [int] $Height,
        [switch] $CompactBanner
    )
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        Set-HighQualityGraphics -G $g
        Draw-AmbientCanvas -G $g -Width $Width -Height $Height

        $titleBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 244, 248, 255))
        $subBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 176, 198, 222))
        $accentBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 98, 208, 255))
        $centerFmt = New-Object System.Drawing.StringFormat
        $centerFmt.Alignment = [System.Drawing.StringAlignment]::Center
        $centerFmt.LineAlignment = [System.Drawing.StringAlignment]::Near

        try {
            if ($CompactBanner) {
                # 414x180 horizontal promotional banner: icon left (~68% height) + title & subtitle right
                $iconSize = [float]($Height * 0.68)
                $iconX = [float]($Width * 0.065)
                $iconY = [float](($Height - $iconSize) / 2.0)
                Draw-SquareMark -G $g -OriginX $iconX -OriginY $iconY -Size $iconSize

                $textX = [float]($iconX + $iconSize + $Width * 0.042)
                $titleFont = New-Object System.Drawing.Font('Segoe UI', [float]($Height * 0.195), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
                $subFont = New-Object System.Drawing.Font('Segoe UI', [float]($Height * 0.105), [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
                try {
                    $g.DrawString('DevTunnel UI', $titleFont, $titleBrush, $textX, [float]($Height * 0.23))
                    $g.DrawString('Microsoft Dev Tunnels', $subFont, $accentBrush, $textX, [float]($Height * 0.52))
                    $g.DrawString('Dashboard & Tray App', $subFont, $subBrush, $textX, [float]($Height * 0.67))
                } finally {
                    $titleFont.Dispose(); $subFont.Dispose()
                }
            } else {
                # Titled brand card strictly framed inside the upper two-thirds safe zone
                # per Partner Center StoreLogo9x16 (Poster) and StoreLogoSquare (Box Art) rules.
                $isPortrait = $Height -gt $Width
                $iconSize = if ($isPortrait) { [float]($Width * 0.42) } else { [float]($Width * 0.34) }
                $iconX = [float](($Width - $iconSize) / 2.0)
                $iconY = if ($isPortrait) { [float]($Height * 0.12) } else { [float]($Height * 0.09) }
                Draw-SquareMark -G $g -OriginX $iconX -OriginY $iconY -Size $iconSize

                $titleSize = if ($isPortrait) { [float]($Width * 0.098) } else { [float]($Width * 0.088) }
                $subSize = if ($isPortrait) { [float]($Width * 0.038) } else { [float]($Width * 0.036) }
                $titleFont = New-Object System.Drawing.Font('Segoe UI', $titleSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
                $subFont = New-Object System.Drawing.Font('Segoe UI Semibold', $subSize, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
                try {
                    $titleY = [float]($iconY + $iconSize + ($Height * 0.032))
                    $g.DrawString('DevTunnel UI', $titleFont, $titleBrush, [float]($Width / 2.0), $titleY, $centerFmt)
                    $subY = [float]($titleY + $titleSize * 1.32)
                    $g.DrawString('Microsoft Dev Tunnels for Windows', $subFont, $accentBrush, [float]($Width / 2.0), $subY, $centerFmt)
                } finally {
                    $titleFont.Dispose(); $subFont.Dispose()
                }

                # Keep bottom third clear with subtle dark gradient fade for Store overlays
                Draw-BottomOverlayFade -G $g -Width $Width -Height $Height -StartFraction 0.68 -BottomAlpha 150
            }
        } finally {
            $centerFmt.Dispose()
            $titleBrush.Dispose()
            $subBrush.Dispose()
            $accentBrush.Dispose()
        }

        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

function Save-TextFreeArtworkPng {
    param(
        [string] $Path,
        [int] $Width,
        [int] $Height
    )
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        Set-HighQualityGraphics -G $g
        Draw-AmbientCanvas -G $g -Width $Width -Height $Height
        Draw-GeometricHeroMotif -G $g -Width $Width -Height $Height
        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

$generated = [System.Collections.Generic.List[string]]::new()

if ($Scope -in @('All', 'Msix')) {
    $imgDir = Join-Path $RepoRoot 'src\DevTunnelUi.App\Assets'
    New-Item -ItemType Directory -Force -Path $imgDir | Out-Null

    # Base (scale-100) + MRT high-DPI scale variants (125, 150, 200, 400).
    # Keep unsuffixed base filenames as scale-100 to avoid duplicate scale-100
    # MakePri candidates.
    $squareSpecs = @(
        @{ File = 'StoreLogo.png';             Size = 50 },
        @{ File = 'StoreLogo.scale-125.png';   Size = 63 },
        @{ File = 'StoreLogo.scale-150.png';   Size = 75 },
        @{ File = 'StoreLogo.scale-200.png';   Size = 100 },
        @{ File = 'StoreLogo.scale-400.png';   Size = 200 },
        @{ File = 'Square44x44Logo.png';           Size = 44 },
        @{ File = 'Square44x44Logo.scale-125.png'; Size = 55 },
        @{ File = 'Square44x44Logo.scale-150.png'; Size = 66 },
        @{ File = 'Square44x44Logo.scale-200.png'; Size = 88 },
        @{ File = 'Square44x44Logo.scale-400.png'; Size = 176 },
        @{ File = 'Square71x71Logo.png';           Size = 71 },
        @{ File = 'AppLogo.png';                   Size = 96 },
        @{ File = 'Square150x150Logo.png';           Size = 150 },
        @{ File = 'Square150x150Logo.scale-125.png'; Size = 188 },
        @{ File = 'Square150x150Logo.scale-150.png'; Size = 225 },
        @{ File = 'Square150x150Logo.scale-200.png'; Size = 300 },
        @{ File = 'Square150x150Logo.scale-400.png'; Size = 600 },
        @{ File = 'Square310x310Logo.png';         Size = 310 }
    )
    foreach ($spec in $squareSpecs) {
        $out = Join-Path $imgDir $spec.File
        Save-SquareIconPng -Path $out -Size $spec.Size
        $generated.Add($out)
    }

    foreach ($ts in @(16, 24, 32, 48, 256)) {
        $plain = Join-Path $imgDir "Square44x44Logo.targetsize-$ts.png"
        Save-SquareIconPng -Path $plain -Size $ts
        $generated.Add($plain)

        $unplated = Join-Path $imgDir "Square44x44Logo.targetsize-${ts}_altform-unplated.png"
        Save-SquareIconPng -Path $unplated -Size $ts
        $generated.Add($unplated)

        $lightUnplated = Join-Path $imgDir "Square44x44Logo.targetsize-${ts}_altform-lightunplated.png"
        Save-SquareIconPng -Path $lightUnplated -Size $ts -LightTheme
        $generated.Add($lightUnplated)
    }

    $wideSpecs = @(
        @{ File = 'Wide310x150Logo.png';           W = 310;  H = 150; Fraction = 0.733 },
        @{ File = 'Wide310x150Logo.scale-125.png'; W = 388;  H = 188; Fraction = 0.733 },
        @{ File = 'Wide310x150Logo.scale-150.png'; W = 465;  H = 225; Fraction = 0.733 },
        @{ File = 'Wide310x150Logo.scale-200.png'; W = 620;  H = 300; Fraction = 0.733 },
        @{ File = 'Wide310x150Logo.scale-400.png'; W = 1240; H = 600; Fraction = 0.733 },
        @{ File = 'SplashScreen.png';              W = 620;  H = 300; Fraction = 0.613 }
    )
    foreach ($spec in $wideSpecs) {
        $out = Join-Path $imgDir $spec.File
        Save-CenteredCanvasIconPng -Path $out -Width $spec.W -Height $spec.H -EmblemFraction $spec.Fraction
        $generated.Add($out)
    }

    $icoSizes = @(16, 24, 32, 48, 64, 256)
    $appIco = Join-Path $imgDir 'app.ico'
    Save-MultiSizeIco -Path $appIco -Sizes $icoSizes
    $generated.Add($appIco)

    $trayIdleIco = Join-Path $imgDir 'tray-idle.ico'
    Copy-Item -LiteralPath $appIco -Destination $trayIdleIco -Force
    $generated.Add($trayIdleIco)

    $trayActiveIco = Join-Path $imgDir 'tray-active.ico'
    Save-MultiSizeIco -Path $trayActiveIco -Sizes $icoSizes -BadgeColor ([System.Drawing.Color]::FromArgb(255, 35, 209, 96))
    $generated.Add($trayActiveIco)

    $trayWarningIco = Join-Path $imgDir 'tray-warning.ico'
    Save-MultiSizeIco -Path $trayWarningIco -Sizes $icoSizes -BadgeColor ([System.Drawing.Color]::FromArgb(255, 255, 185, 0))
    $generated.Add($trayWarningIco)
}

if ($Scope -in @('All', 'Store')) {
    $storeAssetsDir = Join-Path $RepoRoot 'store\assets'
    New-Item -ItemType Directory -Force -Path $storeAssetsDir | Out-Null

    # 1:1 App tile icon (300x300) - full-bleed plate, no text
    $storeLogo = Join-Path $storeAssetsDir 'store-logo-300x300.png'
    Save-SquareIconPng -Path $storeLogo -Size 300 -FullBleedPlate
    $generated.Add($storeLogo)

    # 2:3 Poster art (1440x2160) - titled brand card in upper two-thirds + bottom fade
    $posterArt = Join-Path $storeAssetsDir 'poster-art-1440x2160.png'
    Save-TitledCardPng -Path $posterArt -Width 1440 -Height 2160
    $generated.Add($posterArt)

    # 1:1 Box art (1080x1080) - titled brand card in upper two-thirds + bottom fade
    $boxArt = Join-Path $storeAssetsDir 'box-art-1080x1080.png'
    Save-TitledCardPng -Path $boxArt -Width 1080 -Height 1080
    $generated.Add($boxArt)

    # 16:9 Super hero art (1920x1080) - strictly text-free & UI-free
    $superHero = Join-Path $storeAssetsDir 'super-hero-1920x1080.png'
    Save-TextFreeArtworkPng -Path $superHero -Width 1920 -Height 1080
    $generated.Add($superHero)

    # 358x358 Square promotional icon - full-bleed plate, no text
    $sq358 = Join-Path $storeAssetsDir 'square-icon-358x358.png'
    Save-SquareIconPng -Path $sq358 -Size 358 -FullBleedPlate
    $generated.Add($sq358)

    # 1000x800 Background artwork - strictly text-free & UI-free
    $bg1000 = Join-Path $storeAssetsDir 'background-1000x800.png'
    Save-TextFreeArtworkPng -Path $bg1000 -Width 1000 -Height 800
    $generated.Add($bg1000)

    # 414x180 Compact wide promotional banner - horizontal titled layout
    $promo414 = Join-Path $storeAssetsDir 'promotional-414x180.png'
    Save-TitledCardPng -Path $promo414 -Width 414 -Height 180 -CompactBanner
    $generated.Add($promo414)
}

Write-Host "Generated $($generated.Count) asset file(s) for scope '$Scope'."
