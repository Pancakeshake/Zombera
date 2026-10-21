# Measure-LineupImage.ps1
# Reports what is actually IN a lineup PNG: the non-background bounding box, the pixel count, and the
# COLUMN CLUSTERS. The clusters are the neighbour test - the label sits above the head so it shares the
# character's columns, which means two separated clusters can only be two subjects in one shot.
param([Parameter(Mandatory = $true)][string[]]$Path, [int]$Tolerance = 3)

Add-Type -AssemblyName System.Drawing

foreach ($file in $Path) {
    $resolved = (Resolve-Path $file).Path
    $bmp = [System.Drawing.Bitmap]::FromFile($resolved)
    $w = $bmp.Width; $h = $bmp.Height
    $rect = New-Object System.Drawing.Rectangle 0, 0, $w, $h
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bytes = New-Object 'byte[]' ($data.Stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    $bmp.UnlockBits($data)

    $cols = New-Object 'int[]' $w
    $minX = $w; $maxX = -1; $minY = $h; $maxY = -1; $count = 0
    for ($y = 0; $y -lt $h; $y++) {
        $row = $y * $data.Stride
        for ($x = 0; $x -lt $w; $x++) {
            $i = $row + ($x * 4)
            if ([Math]::Abs($bytes[$i] - 13) -le $Tolerance -and
                [Math]::Abs($bytes[$i + 1] - 51) -le $Tolerance -and
                [Math]::Abs($bytes[$i + 2] - 13) -le $Tolerance) { continue }
            $count++
            $cols[$x]++
            if ($x -lt $minX) { $minX = $x }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
    $bmp.Dispose()

    # Column clusters, ignoring gaps narrower than 8 px so antialiasing does not split one subject.
    $clusters = @()
    $start = -1; $gap = 0
    for ($x = 0; $x -lt $w; $x++) {
        if ($cols[$x] -gt 0) {
            if ($start -lt 0) { $start = $x }
            $gap = 0
        }
        elseif ($start -ge 0) {
            $gap++
            if ($gap -ge 8) {
                $clusters += [pscustomobject]@{ from = $start; to = ($x - $gap); width = ($x - $gap - $start + 1) }
                $start = -1
            }
        }
    }
    if ($start -ge 0) { $clusters += [pscustomobject]@{ from = $start; to = ($w - 1); width = ($w - 1 - $start + 1) } }

    Write-Output ("FILE      " + (Split-Path $file -Leaf))
    Write-Output ("pixels    $count  of $($w*$h)")
    if ($count -gt 0) {
        Write-Output ("bbox      x[$minX..$maxX] y[$minY..$maxY]  w=$($maxX-$minX+1) h=$($maxY-$minY+1)")
        Write-Output ("centre    x=$([Math]::Round((($minX+$maxX)/2)/$w,3)) y=$([Math]::Round((($minY+$maxY)/2)/$h,3)) (0=left/top)")
    }
    Write-Output ("clusters  " + $clusters.Count)
    foreach ($c in $clusters) { Write-Output ("          x$($c.from)..$($c.to) width=$($c.width)") }
    Write-Output ""
}
