# OrchRecipeImageDiff.ps1 - pure System.Drawing pixel diff for tool.image-diff.
# No process, no slot, no network. Inputs must be PNGs inside the lab; the only write is the
# diff PNG and its JSON summary inside the private recipe run directory.

if (-not (Get-Command New-OrchRecipeCheck -ErrorAction SilentlyContinue)) {
    function New-OrchRecipeCheck {
        param([string] $Name, [bool] $Ok, [string] $Detail = '')
        return [ordered]@{ name = $Name; ok = [bool]$Ok; detail = [string]$Detail }
    }
}

function Get-OrchRecipeImagePngOk {
    param([string] $Path)
    $info = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if (($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
    if ($info.Length -lt 33 -or $info.Length -gt 67108864) { return $false }
    $bytes = New-Object byte[] 8
    $fs = New-Object IO.FileStream($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try { $null = $fs.Read($bytes, 0, 8) } finally { $fs.Dispose() }
    $signature = @(137, 80, 78, 71, 13, 10, 26, 10)
    for ($i = 0; $i -lt 8; $i++) { if ([int]$bytes[$i] -ne $signature[$i]) { return $false } }
    return $true
}

function Write-OrchRecipeImageDiffJson {
    param([string] $RunDir, $Data)
    if ([string]::IsNullOrWhiteSpace($RunDir)) { return $null }
    $path = Join-Path $RunDir 'image-diff.json'
    if ([IO.File]::Exists($path)) { throw 'image-diff.json already exists' }
    $enc = New-Object System.Text.UTF8Encoding($false)
    $bytes = $enc.GetBytes(($Data | ConvertTo-Json -Depth 8))
    $fs = New-Object IO.FileStream($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $fs.Write($bytes, 0, $bytes.Length); $fs.Flush($true) } finally { $fs.Dispose() }
    return $path
}

function Invoke-OrchRecipeImageDiff {
    param([string] $PathA, [string] $PathB, [int] $Threshold, [string] $RunDir, [string] $LabRoot)
    $checks = New-Object System.Collections.ArrayList
    if ($Threshold -lt 0 -or $Threshold -gt 255) {
        [void]$checks.Add((New-OrchRecipeCheck 'image-diff.threshold' $false 'threshold must be 0..255'))
        return [pscustomobject]@{ Ok = $false; ErrorCode = 'threshold'; Checks = @($checks); Data = $null }
    }
    if ([string]::IsNullOrWhiteSpace($LabRoot)) {
        [void]$checks.Add((New-OrchRecipeCheck 'image-diff.lab' $false 'lab root is required'))
        return [pscustomobject]@{ Ok = $false; ErrorCode = 'lab'; Checks = @($checks); Data = $null }
    }
    $lab = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\')
    $inputsOk = $true
    $a = $null; $b = $null
    try {
        $a = ConvertTo-OrchRecipeAbsolutePath $PathA 'a'
        $b = ConvertTo-OrchRecipeAbsolutePath $PathB 'b'
    } catch {
        $inputsOk = $false
    }
    if ($inputsOk) {
        foreach ($path in @($a, $b)) {
            if (-not (Test-OrchRecipeUnder $path $lab)) { $inputsOk = $false }
            elseif (-not [IO.File]::Exists($path)) { $inputsOk = $false }
            elseif (-not (Get-OrchRecipeImagePngOk $path)) { $inputsOk = $false }
        }
    }
    [void]$checks.Add((New-OrchRecipeCheck 'image-diff.inputs' $inputsOk $(if ($inputsOk) { '' } else { 'a and b must be existent PNG files inside the lab' })))
    if (-not $inputsOk) {
        return [pscustomobject]@{ Ok = $false; ErrorCode = 'inputs'; Checks = @($checks); Data = $null }
    }
    [void]$checks.Add((New-OrchRecipeCheck 'image-diff.within-run' $true ''))
    Add-Type -AssemblyName System.Drawing -ErrorAction Stop
    $bmpA = $null; $bmpB = $null; $bmpOut = $null
    $dataA = $null; $dataB = $null; $dataOut = $null
    try {
        $bmpA = [System.Drawing.Bitmap]::FromFile($a)
        $bmpB = [System.Drawing.Bitmap]::FromFile($b)
        $widthA = [int]$bmpA.Width; $heightA = [int]$bmpA.Height
        $widthB = [int]$bmpB.Width; $heightB = [int]$bmpB.Height
        if ($widthA -ne $widthB -or $heightA -ne $heightB) {
            [void]$checks.Add((New-OrchRecipeCheck 'image-diff.size' $false "a=${widthA}x${heightA} b=${widthB}x${heightB}"))
            $data = [ordered]@{
                schema = 'orch.recipe.image-diff/1'; ok = $false; error = 'size-mismatch'
                threshold = [int]$Threshold; aWidth = $widthA; aHeight = $heightA
                bWidth = $widthB; bHeight = $heightB
            }
            try { $null = Write-OrchRecipeImageDiffJson $RunDir $data } catch { }
            return [pscustomobject]@{ Ok = $false; ErrorCode = 'size-mismatch'; Checks = @($checks); Data = $data }
        }
        $totalPixels = [long]$widthA * [long]$heightA
        if ($widthA -lt 1 -or $heightA -lt 1 -or $widthA -gt 8192 -or $heightA -gt 8192 -or $totalPixels -gt 67108864) {
            [void]$checks.Add((New-OrchRecipeCheck 'image-diff.size' $false 'image dimensions are outside the supported bounds'))
            return [pscustomobject]@{ Ok = $false; ErrorCode = 'size-bounds'; Checks = @($checks); Data = $null }
        }
        [void]$checks.Add((New-OrchRecipeCheck 'image-diff.size' $true "${widthA}x${heightA}"))
        $rect = New-Object System.Drawing.Rectangle(0, 0, $widthA, $heightA)
        $fmt = [System.Drawing.Imaging.PixelFormat]::Format32bppArgb
        $read = [System.Drawing.Imaging.ImageLockMode]::ReadOnly
        $write = [System.Drawing.Imaging.ImageLockMode]::WriteOnly
        $dataA = $bmpA.LockBits($rect, $read, $fmt)
        $dataB = $bmpB.LockBits($rect, $read, $fmt)
        $bmpOut = New-Object System.Drawing.Bitmap($widthA, $heightA, $fmt)
        $dataOut = $bmpOut.LockBits($rect, $write, $fmt)
        $strideA = [int]$dataA.Stride; $strideB = [int]$dataB.Stride; $strideOut = [int]$dataOut.Stride
        $bytesA = New-Object byte[] ($strideA * $heightA)
        $bytesB = New-Object byte[] ($strideB * $heightA)
        $bytesOut = New-Object byte[] ($strideOut * $heightA)
        [System.Runtime.InteropServices.Marshal]::Copy($dataA.Scan0, $bytesA, 0, $bytesA.Length)
        [System.Runtime.InteropServices.Marshal]::Copy($dataB.Scan0, $bytesB, 0, $bytesB.Length)
        $changed = 0L; $maxDelta = 0
        $minX = $widthA; $minY = $heightA; $maxX = -1; $maxY = -1
        for ($y = 0; $y -lt $heightA; $y++) {
            $rowA = $y * $strideA; $rowB = $y * $strideB; $rowO = $y * $strideOut
            for ($x = 0; $x -lt $widthA; $x++) {
                $iA = $rowA + $x * 4; $iB = $rowB + $x * 4; $iO = $rowO + $x * 4
                $db = [Math]::Abs([int]$bytesA[$iA] - [int]$bytesB[$iB])
                $dg = [Math]::Abs([int]$bytesA[$iA + 1] - [int]$bytesB[$iB + 1])
                $dr = [Math]::Abs([int]$bytesA[$iA + 2] - [int]$bytesB[$iB + 2])
                $da = [Math]::Abs([int]$bytesA[$iA + 3] - [int]$bytesB[$iB + 3])
                $delta = $db; if ($dg -gt $delta) { $delta = $dg }; if ($dr -gt $delta) { $delta = $dr }; if ($da -gt $delta) { $delta = $da }
                if ($delta -gt $maxDelta) { $maxDelta = $delta }
                if ($delta -gt $Threshold) {
                    $changed++
                    if ($x -lt $minX) { $minX = $x }; if ($x -gt $maxX) { $maxX = $x }
                    if ($y -lt $minY) { $minY = $y }; if ($y -gt $maxY) { $maxY = $y }
                    $bytesOut[$iO] = 0; $bytesOut[$iO + 1] = 0; $bytesOut[$iO + 2] = 255; $bytesOut[$iO + 3] = 255
                } else {
                    $bytesOut[$iO] = [byte][int]([int]$bytesB[$iB] * 0.35)
                    $bytesOut[$iO + 1] = [byte][int]([int]$bytesB[$iB + 1] * 0.35)
                    $bytesOut[$iO + 2] = [byte][int]([int]$bytesB[$iB + 2] * 0.35)
                    $bytesOut[$iO + 3] = 255
                }
            }
        }
        [System.Runtime.InteropServices.Marshal]::Copy($bytesOut, 0, $dataOut.Scan0, $bytesOut.Length)
        $bmpA.UnlockBits($dataA); $dataA = $null
        $bmpB.UnlockBits($dataB); $dataB = $null
        $bmpOut.UnlockBits($dataOut); $dataOut = $null
        $bboxW = 0; $bboxH = 0
        if ($changed -gt 0) { $bboxW = $maxX - $minX + 1; $bboxH = $maxY - $minY + 1 } else { $minX = 0; $minY = 0 }
        $percent = [Math]::Round(($changed * 100.0 / $totalPixels), 6)
        $diffPath = Join-Path $RunDir 'image-diff.png'
        if ([IO.File]::Exists($diffPath)) { throw 'image-diff.png already exists' }
        $stream = New-Object System.IO.MemoryStream
        try {
            $bmpOut.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
            $png = $stream.ToArray()
        } finally { $stream.Dispose() }
        if ($png.Length -le 0) { throw 'diff PNG encode failed' }
        $fs = New-Object IO.FileStream($diffPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
        try { $fs.Write($png, 0, $png.Length); $fs.Flush($true) } finally { $fs.Dispose() }
        $data = [ordered]@{
            schema = 'orch.recipe.image-diff/1'; ok = $true; error = ''
            threshold = [int]$Threshold; width = $widthA; height = $heightA
            changedPixels = [long]$changed; totalPixels = [long]$totalPixels
            changedPixelPercent = [double]$percent; maxDelta = [int]$maxDelta
            bbox = [ordered]@{ x = $minX; y = $minY; width = $bboxW; height = $bboxH }
            boundingBox = [ordered]@{ x = $minX; y = $minY; width = $bboxW; height = $bboxH }
            diffPath = $diffPath; diffBytes = [long]$png.Length
        }
        $jsonPath = Write-OrchRecipeImageDiffJson $RunDir $data
        [void]$checks.Add((New-OrchRecipeCheck 'image-diff.changed' $true "changed=$changed/$totalPixels maxDelta=$maxDelta"))
        [void]$checks.Add((New-OrchRecipeCheck 'image-diff.output' $true "diffBytes=$($png.Length)"))
        return [pscustomobject]@{ Ok = $true; ErrorCode = ''; Checks = @($checks); Data = $data }
    } catch {
        [void]$checks.Add((New-OrchRecipeCheck 'image-diff.read' $false 'image comparison could not be completed'))
        return [pscustomobject]@{ Ok = $false; ErrorCode = 'image-diff'; Checks = @($checks); Data = $null }
    } finally {
        if ($null -ne $dataA) { try { $bmpA.UnlockBits($dataA) } catch { } }
        if ($null -ne $dataB) { try { $bmpB.UnlockBits($dataB) } catch { } }
        if ($null -ne $dataOut) { try { $bmpOut.UnlockBits($dataOut) } catch { } }
        if ($null -ne $bmpOut) { try { $bmpOut.Dispose() } catch { } }
        if ($null -ne $bmpA) { try { $bmpA.Dispose() } catch { } }
        if ($null -ne $bmpB) { try { $bmpB.Dispose() } catch { } }
    }
}
