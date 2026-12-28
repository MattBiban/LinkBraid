# Draws LinkBraid.ico: three strands in the first three line colours, plaited the same way as in the window.
# Small sizes get two thicker strands, so the crossing stays clear in the tray.
# Run: powershell -NoProfile -ExecutionPolicy Bypass -File draw-icon.ps1
param([string]$Out = (Join-Path $PSScriptRoot 'LinkBraid.ico'), [string]$Preview = '')
Add-Type -AssemblyName System.Drawing

$colours = '#338ced', '#e76624', '#00a888' | ForEach-Object { [Drawing.ColorTranslator]::FromHtml($_) }

function New-Mark([int]$size) {
    $big = 1024
    $small = $size -le 24
    $strands = if ($small) { 2 } else { 3 }
    $width = if ($small) { 230 } else { 170 }     # of a strand
    $gap = if ($small) { 110 } else { 60 }        # left clear where one strand passes under another
    $height = if ($small) { 260 } else { 340 }    # of the wave
    $length = if ($small) { 1180 } else { 1732 }  # of the wave
    $start = if ($small) { [Math]::PI / 2 } else { 0 }
    $turnsOver = if ($small) { 3 } else { 2 }

    $canvas = New-Object Drawing.Bitmap $big, $big
    $g = [Drawing.Graphics]::FromImage($canvas)
    $g.CompositingMode = 'SourceCopy'             # so a transparent pen cuts the gap out
    foreach ($layer in $false, $true) {
        for ($i = 0; $i -lt $strands; $i++) {
            $turn = 2 * [Math]::PI * $i / $strands
            $run = New-Object 'Collections.Generic.List[Drawing.PointF]'
            for ($x = 0; $x -le $big + 8; $x += 8) {
                $angle = 2 * [Math]::PI * ($x - $big / 2) / $length + $start + $turn
                $isOver = [Math]::Sin($turnsOver * $angle) -gt 0
                $inside = $x -ge $width / 2 -and $x -le $big - $width / 2
                if ($inside -and $isOver -eq $layer) { $run.Add((New-Object Drawing.PointF $x, ($big / 2 + $height * [Math]::Cos($angle)))) }
                elseif ($run.Count -gt 0) {
                    if ($run.Count -gt 1) {
                        $clear = New-Object Drawing.Pen ([Drawing.Color]::Transparent), ($width + $gap)
                        $pen = New-Object Drawing.Pen $colours[$i], $width
                        $pen.StartCap = $pen.EndCap = 'Round'
                        if ($layer) { $g.DrawCurve($clear, $run.ToArray()) }
                        $g.DrawCurve($pen, $run.ToArray())
                    }
                    $run.Clear()
                }
            }
        }
    }
    $g.Dispose()

    $icon = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($icon)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.DrawImage($canvas, 0, 0, $size, $size)
    $g.Dispose()
    $canvas.Dispose()
    $icon
}

# Up to 48 pixels as a plain bitmap, which every icon reader understands. Larger ones as PNG to keep the file small.
function Get-Bytes($bitmap) {
    $stream = New-Object IO.MemoryStream
    $size = $bitmap.Width
    if ($size -gt 48) {
        $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
        return , $stream.ToArray()
    }
    $w = New-Object IO.BinaryWriter $stream
    $w.Write([int]40); $w.Write([int]$size); $w.Write([int]($size * 2)); $w.Write([int16]1); $w.Write([int16]32)
    foreach ($zero in 1..6) { $w.Write([int]0) }
    for ($y = $size - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $size; $x++) { $w.Write($bitmap.GetPixel($x, $y).ToArgb()) } }
    $w.Write((New-Object byte[] ([Math]::Ceiling($size / 32) * 4 * $size)))
    return , $stream.ToArray()
}

$marks = 16, 20, 24, 32, 40, 48, 64, 128, 256 | ForEach-Object { New-Mark $_ }
$pictures = $marks | ForEach-Object { , (Get-Bytes $_) }

$file = New-Object IO.BinaryWriter ([IO.File]::Create($Out))
$file.Write([int16]0); $file.Write([int16]1); $file.Write([int16]$marks.Count)
$offset = 6 + 16 * $marks.Count
for ($i = 0; $i -lt $marks.Count; $i++) {
    $side = [byte]($marks[$i].Width % 256)
    $file.Write($side); $file.Write($side); $file.Write([int16]0); $file.Write([int16]1); $file.Write([int16]32)
    $file.Write([int]$pictures[$i].Length); $file.Write([int]$offset)
    $offset += $pictures[$i].Length
}
foreach ($picture in $pictures) { $file.Write([byte[]]$picture) }
$file.Close()

if ($Preview) {
    $sheet = New-Object Drawing.Bitmap 1000, 560
    $g = [Drawing.Graphics]::FromImage($sheet)
    $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
    foreach ($half in 0, 1) {
        $top = 280 * $half
        $g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml(('#f3f3f3', '#202020')[$half]))), 0, $top, 1000, 280)
        $x = 10
        foreach ($mark in $marks) { if ($mark.Width -ne 128) { $g.DrawImage($mark, $x, ($top + 10), $mark.Width, $mark.Width); $x += $mark.Width + 12 } }
        $g.DrawImage($marks[0], 300, ($top + 110), 160, 160)
        $g.DrawImage($marks[3], 120, ($top + 110), 160, 160)
    }
    $sheet.Save($Preview)
}
