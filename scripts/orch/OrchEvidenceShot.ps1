# OrchEvidenceShot.ps1 - PNG header read + 48x27 colour sample for the `orch evidence` shot part.
# Distinct ARGB values <= 4 marks a blank capture; a bitmap load failure keeps distinctColours at -1.
function Read-OrchEvidenceShotPng {
    param([string] $Path)
    $width = 0; $height = 0; $distinct = -1; $samples = 48 * 27
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try { $bytes = New-Object 'System.Byte[]' 24; $read = $stream.Read($bytes, 0, 24) } finally { $stream.Dispose() }
    if ($read -ge 24 -and $bytes[0] -eq 137 -and $bytes[1] -eq 80 -and $bytes[2] -eq 78 -and $bytes[3] -eq 71) {
        $width = ([int]$bytes[16] -shl 24) -bor ([int]$bytes[17] -shl 16) -bor ([int]$bytes[18] -shl 8) -bor [int]$bytes[19]
        $height = ([int]$bytes[20] -shl 24) -bor ([int]$bytes[21] -shl 16) -bor ([int]$bytes[22] -shl 8) -bor [int]$bytes[23]
    }
    if ($width -gt 0 -and $height -gt 0) {
        try {
            Add-Type -AssemblyName System.Drawing
            $bitmap = New-Object System.Drawing.Bitmap $Path
            try {
                $colours = @{}
                for ($y = 0; $y -lt 27; $y++) { for ($x = 0; $x -lt 48; $x++) { $colours[$bitmap.GetPixel([int]($x * ($width - 1) / 47), [int]($y * ($height - 1) / 26)).ToArgb()] = 1 } }
                $distinct = $colours.Count
            } finally { $bitmap.Dispose() }
        } catch { $distinct = -1 }
    }
    return [pscustomobject]@{ Width = [int]$width; Height = [int]$height; DistinctColours = [int]$distinct; Samples = [int]$samples }
}
