# Dot-source this file from build.ps1. No desktop, font, or external asset is
# needed for the icon. The optional contact sheet uses the system UI font.
function New-LightNoteIcon {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string] $OutputDirectory,
        [switch] $Review
    )
    $ErrorActionPreference = 'Stop'
    Add-Type -AssemblyName System.Drawing
    $folder = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
    $outputFolder = [System.IO.Directory]::CreateDirectory($folder).FullName
    $sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)

    # Share a single set of original contours with the empty-state watermark.
    $mark = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src\Brand.cs'))
    function Set-Contour($path, [string] $name) {
        $d = [regex]::Match($mark, ($name + ' = "([^"]+)"')).Groups[1].Value
        if (!$d) { throw "Missing contour $name" }
        foreach ($op in [regex]::Matches($d, '[MLCZ][^MLCZ]*')) {
            $parts = $op.Value.Trim().Split(' ')
            if ($parts[0] -eq 'Z') { $path.CloseFigure(); continue }
            $point = [Drawing.PointF]::new([single]$parts[-2], [single]$parts[-1])
            if ($parts[0] -eq 'M') { $path.StartFigure() }
            if ($parts[0] -eq 'L') { $path.AddLine($last,$point) }
            if ($parts[0] -eq 'C') {
                $path.AddBezier($last, [Drawing.PointF]::new([single]$parts[1],[single]$parts[2]),
                    [Drawing.PointF]::new([single]$parts[3],[single]$parts[4]),$point)
            }
            $last = $point
        }
    }

    function New-LightNoteFrame([int] $size) {
        # Each frame is drawn from paths, not resampled from a larger icon.
        $small = $size -le 24
        $factor = if ($size -le 48) { 10 } else { 4 }
        $pixels = $size * $factor
        $high = [Drawing.Bitmap]::new($pixels, $pixels, [Drawing.Imaging.PixelFormat]::Format32bppPArgb)
        $g = [Drawing.Graphics]::FromImage($high)
        $tile = [Drawing.Drawing2D.GraphicsPath]::new()
        $outline = [Drawing.Drawing2D.GraphicsPath]::new()
        $weight = if ($size -le 16) { 10.5 } elseif ($size -le 24) { 9 } elseif ($size -le 40) { 8 } elseif ($size -le 64) { 7 } else { 6 }
        $pen = [Drawing.Pen]::new([Drawing.Color]::White, [single]$weight)
        $pen.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
        $pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
        $background = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(22,22,22))
        try {
            $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
            $g.ScaleTransform(($pixels / 128.0), ($pixels / 128.0))
            $tile.AddLine(36,0,92,0)
            $tile.AddBezier(92,0,117,0,128,11,128,36)
            $tile.AddLine(128,36,128,92)
            $tile.AddBezier(128,92,128,117,117,128,92,128)
            $tile.AddLine(92,128,36,128)
            $tile.AddBezier(36,128,11,128,0,117,0,92)
            $tile.AddLine(0,92,0,36)
            $tile.AddBezier(0,36,0,11,11,0,36,0)
            $tile.CloseFigure()
            $g.FillPath($background, $tile)
            if ($small) {
                $g.TranslateTransform(-3,-3)
                $g.ScaleTransform(1.047,1.047)
            }
            Set-Contour $outline 'Stroke'
            $g.DrawPath($pen,$outline)

            $frame = [Drawing.Bitmap]::new($size, $size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
            $down = [Drawing.Graphics]::FromImage($frame)
            $wrap = [Drawing.Imaging.ImageAttributes]::new()
            try {
                $down.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $down.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
                $down.CompositingMode = [Drawing.Drawing2D.CompositingMode]::SourceCopy
                $wrap.SetWrapMode([Drawing.Drawing2D.WrapMode]::TileFlipXY)
                $dest = [Drawing.Rectangle]::new(0,0,$size,$size)
                $down.DrawImage($high, $dest, 0, 0, $pixels, $pixels, [Drawing.GraphicsUnit]::Pixel, $wrap)
            } finally { $wrap.Dispose(); $down.Dispose() }
            return $frame
        } finally {
        }
    }

    function ConvertTo-LightNoteImage($bitmap) {
        # Small DIBs include a classic 1-bit transparency mask for shell / tray
        # consumers. The large frames use lossless PNG to keep the EXE small.
        $memory = [IO.MemoryStream]::new()
        $writer = [IO.BinaryWriter]::new($memory)
        try {
            $n = $bitmap.Width
            if ($n -ge 64) { $bitmap.Save($memory, [Drawing.Imaging.ImageFormat]::Png) }
            else {
                $writer.Write([int]40); $writer.Write($n); $writer.Write([int](2 * $n))
                $writer.Write([uint16]1); $writer.Write([uint16]32)
                $writer.Write([int]0); $writer.Write([int]($n * $n * 4))
                $writer.Write([byte[]]::new(16))
                $stride = [int](4 * [Math]::Ceiling($n / 32.0))
                $mask = [byte[]]::new($n * $stride)
                for ($row = 0; $row -lt $n; $row++) {
                    for ($x = 0; $x -lt $n; $x++) {
                        $pixel = $bitmap.GetPixel($x, ($n - $row - 1))
                        $writer.Write($pixel.ToArgb())
                        if ($pixel.A -eq 0) {
                            $at = $row * $stride + [int][Math]::Floor($x / 8)
                            $mask[$at] = $mask[$at] -bor (128 -shr ($x % 8))
                        }
                    }
                }
                $writer.Write($mask)
            }
            return ,$memory.ToArray()
        } finally { $writer.Dispose(); $memory.Dispose() }
    }

    function Save-LightNoteReview($bitmaps) {
        $sheet = [Drawing.Bitmap]::new(1120, 616)
        $board = [Drawing.Bitmap]::new(800, 300)
        $proof = [Drawing.Graphics]::FromImage($board)
        $contour = [Drawing.Drawing2D.GraphicsPath]::new()
        $line = [Drawing.Pen]::new([Drawing.Color]::FromArgb(22,22,22), [single]5.25)
        try {
            $proof.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $line.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
            $line.StartCap = $line.EndCap = [Drawing.Drawing2D.LineCap]::Round
            Set-Contour $contour 'Stroke'
            $proof.Clear([Drawing.Color]::FromArgb(247,247,245))
            $proof.FillRectangle([Drawing.Brushes]::White,0,0,400,300)
            $proof.TranslateTransform(72,24)
            $proof.ScaleTransform(2,2)
            $proof.DrawPath($line, $contour)
            $proof.ResetTransform()
            $proof.DrawImageUnscaled($bitmaps[128],478,86)
            $proof.DrawImageUnscaled($bitmaps[48],636,126)
            $proof.DrawImageUnscaled($bitmaps[20],710,140)
            $board.Save((Join-Path $outputFolder 'Mark.png'), [Drawing.Imaging.ImageFormat]::Png)
        } finally { $line.Dispose(); $contour.Dispose(); $proof.Dispose(); $board.Dispose() }
        $g = [Drawing.Graphics]::FromImage($sheet)
        $font = [Drawing.Font]::new('Segoe UI', 13, [Drawing.GraphicsUnit]::Pixel)
        try {
            foreach ($left in @(0,560)) {
                $dark = $left -gt 0
                $bg = if ($dark) { '#272727' } else { '#F6F6F4' }
                $ink = if ($dark) { '#D2D2D2' } else { '#676767' }
                $back = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($bg))
                $label = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($ink))
                try {
                    $g.FillRectangle($back, $left, 0, 560, 616)
                    $g.DrawImageUnscaled($bitmaps[256], ($left + 26), 24)
                    $g.DrawImageUnscaled($bitmaps[128], ($left + 360), 84)
                    $g.DrawString('256 px', $font, $label, ($left + 132), 287)
                    $g.DrawString('128 px', $font, $label, ($left + 402), 221)
                    $x = $left + 22
                    foreach ($n in @(16,20,24,32,40,48,64,96)) {
                        $g.DrawImageUnscaled($bitmaps[$n], $x, (409 - $n))
                        $g.DrawString([string]$n, $font, $label, ($x + $n / 2 - 9), 420)
                        $x += $n + 24
                    }
                    $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
                    $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
                    $x = $left + 36
                    foreach ($n in @(16,20,24,32)) {
                        $g.DrawImage($bitmaps[$n], [Drawing.Rectangle]::new($x,465,96,96))
                        $g.DrawString(("$n px"), $font, $label, ($x + 30), 571)
                        $x += 130
                    }
                } finally { $label.Dispose(); $back.Dispose() }
            }
            $sheet.Save((Join-Path $outputFolder 'IconReview.png'), [Drawing.Imaging.ImageFormat]::Png)
        } finally { $font.Dispose(); $g.Dispose(); $sheet.Dispose() }
    }

    $bitmaps = @{}
    $frames = [Collections.Generic.List[byte[]]]::new()
    $path = Join-Path $outputFolder 'LightNote.ico'
    try {
        foreach ($size in $sizes) {
            $bitmaps[$size] = New-LightNoteFrame $size
            $frames.Add((ConvertTo-LightNoteImage $bitmaps[$size]))
        }
        $writer = [IO.BinaryWriter]::new([IO.File]::Create($path))
        try {
            $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
            $offset = 6 + 16 * $frames.Count
            for ($i = 0; $i -lt $frames.Count; $i++) {
                $dimension = [byte]($sizes[$i] % 256)
                $writer.Write($dimension); $writer.Write($dimension); $writer.Write([uint16]0)
                $writer.Write([uint16]1); $writer.Write([uint16]32)
                $writer.Write([uint32]$frames[$i].Length); $writer.Write([uint32]$offset)
                $offset += $frames[$i].Length
            }
            foreach ($frame in $frames) { $writer.Write($frame) }
        } finally { $writer.Dispose() }
        if ($Review) { Save-LightNoteReview $bitmaps }
    } finally { foreach ($image in $bitmaps.Values) { $image.Dispose() } }
    return $path
}
