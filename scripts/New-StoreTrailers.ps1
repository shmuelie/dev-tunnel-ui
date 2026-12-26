<#
.SYNOPSIS
    Generates Partner Center-compliant 1920x1080 MP4 trailers, 1920x1080 PNG
    thumbnails, and WebVTT closed captions under store/trailers/.

.DESCRIPTION
    Builds a concise product overview trailer from the DevTunnel UI Store visual
    assets and live-captured WinUI 3 screenshots using ffmpeg, adhering strictly
    to Microsoft Store Partner Center MP4 specifications:
    - Container: MP4, Fast Start (moov atom at front), no edit lists
    - Video: 1920x1080 progressive H.264 (AVC1), High Profile Level 4.1, yuv420p,
      30 fps, closed GOP of half frame rate (15), 2 consecutive B-frames, CABAC
    - Audio: AAC-LC stereo, 48 kHz, 384 kbps
    - Thumbnail: distinct 1920x1080 PNG per trailer
    - Closed captions: synchronized WebVTT (.vtt) per trailer

    Requires ffmpeg on PATH.

.PARAMETER RepoRoot
    Optional repository root path. Defaults to the parent of scripts/.

.EXAMPLE
    pwsh .\scripts\New-StoreTrailers.ps1
#>
[CmdletBinding()]
param(
    [string] $RepoRoot
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $RepoRoot) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
$RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path

$ffmpeg = Get-Command ffmpeg -ErrorAction SilentlyContinue
if (-not $ffmpeg) {
    throw 'ffmpeg was not found on PATH. Install ffmpeg (e.g. winget install Gyan.FFmpeg) to generate Store trailers.'
}

$trailersDir = Join-Path $RepoRoot 'store\trailers'
$screenshotsDir = Join-Path $RepoRoot 'store\screenshots'
$assetsDir = Join-Path $RepoRoot 'store\assets'
New-Item -ItemType Directory -Force -Path $trailersDir | Out-Null

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("dtui-trailers-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tempDir | Out-Null

function New-CardImage {
    param(
        [string] $OutputPath,
        [string] $BackgroundImage,
        [string] $Heading,
        [string] $Subtitle,
        [string] $Badge = ''
    )
    $scriptPath = Join-Path $tempDir ("card-" + [guid]::NewGuid().ToString('N') + '.ps1')
    $code = @'
param($OutPath, $BgPath, $Heading, $Subtitle, $Badge)
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(1920, 1080, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
try {
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

    if ($BgPath -and (Test-Path -LiteralPath $BgPath)) {
        $bg = [System.Drawing.Image]::FromFile($BgPath)
        try { $g.DrawImage($bg, 0, 0, 1920, 1080) } finally { $bg.Dispose() }
        $scrim = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(180, 10, 18, 32))
        try { $g.FillRectangle($scrim, 0, 0, 1920, 1080) } finally { $scrim.Dispose() }
    } else {
        $g.Clear([System.Drawing.Color]::FromArgb(255, 11, 22, 40))
    }

    $cardRect = [System.Drawing.Rectangle]::new(220, 300, 1480, 440)
    $cardBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(228, 13, 28, 52))
    $cardPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(230, 98, 208, 255), 2.5)
    try {
        $g.FillRectangle($cardBrush, $cardRect)
        $g.DrawRectangle($cardPen, $cardRect)
    } finally {
        $cardPen.Dispose(); $cardBrush.Dispose()
    }

    $fmt = New-Object System.Drawing.StringFormat
    $fmt.Alignment = [System.Drawing.StringAlignment]::Center
    $fmt.LineAlignment = [System.Drawing.StringAlignment]::Near

    $titleFont = New-Object System.Drawing.Font('Segoe UI', 76, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $subFont = New-Object System.Drawing.Font('Segoe UI Semibold', 34, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
    $badgeFont = New-Object System.Drawing.Font('Segoe UI Semibold', 24, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 244, 248, 255))
    $cyanBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 98, 208, 255))
    $subBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 180, 204, 228))
    try {
        if ($Badge) {
            $g.DrawString($Badge, $badgeFont, $cyanBrush, 960, 355, $fmt)
        }
        $g.DrawString($Heading, $titleFont, $whiteBrush, 960, 420, $fmt)
        $g.DrawString($Subtitle, $subFont, $subBrush, 960, 555, $fmt)
    } finally {
        $fmt.Dispose(); $titleFont.Dispose(); $subFont.Dispose(); $badgeFont.Dispose()
        $whiteBrush.Dispose(); $cyanBrush.Dispose(); $subBrush.Dispose()
    }

    $bmp.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
} finally {
    $g.Dispose(); $bmp.Dispose()
}
'@
    [System.IO.File]::WriteAllText($scriptPath, $code, (New-Object System.Text.UTF8Encoding($false)))
    $winPs = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    & $winPs -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $scriptPath $OutputPath $BackgroundImage $Heading $Subtitle $Badge
    if ($LASTEXITCODE -ne 0) {
        throw "Failed generating trailer card $OutputPath."
    }
}

function Build-TrailerMp4 {
    param(
        [string[]] $SlidePaths,
        [double] $SlideSeconds,
        [double] $FadeSeconds,
        [string] $OutputMp4
    )
    $inputArgs = [System.Collections.Generic.List[string]]::new()
    foreach ($slide in $SlidePaths) {
        if (-not (Test-Path -LiteralPath $slide -PathType Leaf)) {
            throw "Trailer slide not found: $slide"
        }
        $inputArgs.Add('-loop'); $inputArgs.Add('1')
        $inputArgs.Add('-t'); $inputArgs.Add([string]::Format([System.Globalization.CultureInfo]::InvariantCulture, '{0:0.###}', $SlideSeconds))
        $inputArgs.Add('-framerate'); $inputArgs.Add('30')
        $inputArgs.Add('-i'); $inputArgs.Add($slide)
    }

    $totalDuration = ($SlidePaths.Count * $SlideSeconds) - (($SlidePaths.Count - 1) * $FadeSeconds)
    $inputArgs.Add('-f'); $inputArgs.Add('lavfi')
    $inputArgs.Add('-t'); $inputArgs.Add([string]::Format([System.Globalization.CultureInfo]::InvariantCulture, '{0:0.###}', $totalDuration))
    $inputArgs.Add('-i'); $inputArgs.Add('anullsrc=channel_layout=stereo:sample_rate=48000')

    $filters = [System.Collections.Generic.List[string]]::new()
    for ($i = 0; $i -lt $SlidePaths.Count; $i++) {
        $filters.Add("[$i`:v]scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2:color=#0b1628,setsar=1,fps=30,format=yuv420p[v$i]")
    }
    $prev = '[v0]'
    for ($i = 1; $i -lt $SlidePaths.Count; $i++) {
        $offset = $i * ($SlideSeconds - $FadeSeconds)
        $offsetStr = [string]::Format([System.Globalization.CultureInfo]::InvariantCulture, '{0:0.###}', $offset)
        $fadeStr = [string]::Format([System.Globalization.CultureInfo]::InvariantCulture, '{0:0.###}', $FadeSeconds)
        $next = if ($i -eq $SlidePaths.Count - 1) { '[vout]' } else { "[x$i]" }
        $filters.Add("$prev[v$i]xfade=transition=fade:duration=${fadeStr}:offset=${offsetStr}$next")
        $prev = $next
    }
    $filterComplex = $filters -join ';'
    $audioInputIdx = $SlidePaths.Count

    $ffArgs = [System.Collections.Generic.List[string]]::new()
    $ffArgs.Add('-y')
    $ffArgs.Add('-hide_banner')
    $ffArgs.Add('-loglevel'); $ffArgs.Add('error')
    foreach ($a in $inputArgs) { $ffArgs.Add($a) }
    $ffArgs.Add('-filter_complex'); $ffArgs.Add($filterComplex)
    $ffArgs.Add('-map'); $ffArgs.Add('[vout]')
    $ffArgs.Add('-map'); $ffArgs.Add("${audioInputIdx}:a")
    # Partner Center H.264 (avc1) High Profile L4.1, progressive, yuv420p, 30fps, closed GOP=15, 2 B-frames, CABAC
    $ffArgs.Add('-c:v'); $ffArgs.Add('libx264')
    $ffArgs.Add('-profile:v'); $ffArgs.Add('high')
    $ffArgs.Add('-level:v'); $ffArgs.Add('4.1')
    $ffArgs.Add('-pix_fmt'); $ffArgs.Add('yuv420p')
    $ffArgs.Add('-r'); $ffArgs.Add('30')
    $ffArgs.Add('-g'); $ffArgs.Add('15')
    $ffArgs.Add('-keyint_min'); $ffArgs.Add('15')
    $ffArgs.Add('-sc_threshold'); $ffArgs.Add('0')
    $ffArgs.Add('-bf'); $ffArgs.Add('2')
    $ffArgs.Add('-flags'); $ffArgs.Add('+cgop')
    $ffArgs.Add('-coder'); $ffArgs.Add('1')
    $ffArgs.Add('-crf'); $ffArgs.Add('23')
    $ffArgs.Add('-x264-params'); $ffArgs.Add('b-pyramid=none:b-adapt=0:closed-gop=1:cabac=1')
    # Partner Center AAC-LC Stereo 48kHz 384kbps
    $ffArgs.Add('-c:a'); $ffArgs.Add('aac')
    $ffArgs.Add('-profile:a'); $ffArgs.Add('aac_low')
    $ffArgs.Add('-ac'); $ffArgs.Add('2')
    $ffArgs.Add('-ar'); $ffArgs.Add('48000')
    $ffArgs.Add('-b:a'); $ffArgs.Add('384k')
    # Fast Start (moov at front) + No Edit Lists
    $ffArgs.Add('-movflags'); $ffArgs.Add('+faststart')
    $ffArgs.Add('-use_editlist'); $ffArgs.Add('0')
    $ffArgs.Add($OutputMp4)

    & $ffmpeg.Source @ffArgs
    if ($LASTEXITCODE -ne 0) {
        throw "ffmpeg failed producing $OutputMp4 with exit code $LASTEXITCODE."
    }
}

try {
    $superHero = Join-Path $assetsDir 'super-hero-1920x1080.png'
    $intro = Join-Path $tempDir 'intro.png'
    $outro = Join-Path $tempDir 'outro.png'
    New-CardImage -OutputPath $intro -BackgroundImage $superHero -Badge 'WINDOWS DASHBOARD + SYSTEM TRAY' -Heading 'DevTunnel UI' -Subtitle 'Manage, host, and connect to Microsoft Dev Tunnels directly'
    New-CardImage -OutputPath $outro -BackgroundImage $superHero -Badge 'FAST STARTUP | X64 & ARM64 | ZERO TELEMETRY' -Heading 'DevTunnel UI' -Subtitle 'Connects directly to Microsoft Dev Tunnels with no CLI wrapper'

    # Overview trailer: 7 slides * 4.5s - 6 * 0.5s = 28.5s
    $slides = @(
        $intro,
        (Join-Path $screenshotsDir '01-tunnels.png'),
        (Join-Path $screenshotsDir '02-active-sessions.png'),
        (Join-Path $screenshotsDir '03-ssh-host.png'),
        (Join-Path $screenshotsDir '04-ssh-remote.png'),
        (Join-Path $screenshotsDir '06-diagnostics.png'),
        $outro
    )
    $mp4Path = Join-Path $trailersDir '01-devtunnel-ui-overview.mp4'
    Build-TrailerMp4 -SlidePaths $slides -SlideSeconds 4.5 -FadeSeconds 0.5 -OutputMp4 $mp4Path

    $thumbPath = Join-Path $trailersDir '01-devtunnel-ui-overview-thumbnail.png'
    New-CardImage -OutputPath $thumbPath -BackgroundImage (Join-Path $screenshotsDir '01-tunnels.png') -Badge 'OVERVIEW TRAILER' -Heading 'DevTunnel UI' -Subtitle 'Windows dashboard, tray host, SSH workspace, and DSC v3'

    $vttContent = @"
WEBVTT

00:00:00.000 --> 00:00:04.200
DevTunnel UI: a fast Windows dashboard and system tray companion for Microsoft Dev Tunnels.

00:00:04.200 --> 00:00:08.200
Manage tunnels, forwarded HTTP and HTTPS ports, access control rules, and scoped tokens in one view.

00:00:08.200 --> 00:00:12.200
Run concurrent in-process Host and Client tunnel sessions with automatic reconnect and live event logs.

00:00:12.200 --> 00:00:16.200
Expose your Windows machine over a private Dev Tunnel with elevation-free loopback user-mode sshd hosting.

00:00:16.200 --> 00:00:20.200
Manage outbound OpenSSH Host entries backed by the built-in devtunnelui-ssh.exe ProxyCommand helper.

00:00:20.200 --> 00:00:24.200
Inspect Dev Tunnels user quotas, regional clusters, and live in-memory diagnostic logs.

00:00:24.200 --> 00:00:28.500
Fast startup with no extra runtimes required, for Windows x64 and ARM64, with zero telemetry.
"@
    $vttPath = Join-Path $trailersDir '01-devtunnel-ui-overview.en-US.vtt'
    [System.IO.File]::WriteAllText($vttPath, ($vttContent -replace "`r", '') + "`n", (New-Object System.Text.UTF8Encoding($false)))

    Write-Host "Generated Partner Center overview trailer, thumbnail, and WebVTT captions in $trailersDir." -ForegroundColor Green
} finally {
    Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
}
