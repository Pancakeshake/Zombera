# Merges the RidingProbe partials into one file for run_script. A plain concatenation is invalid C#:
# a `using` after a namespace block is error CS1529, so the using lines are hoisted to the top.
param([string]$OutDir = 'A:\ZomberaTemp\riding-probe')

$usings = New-Object System.Collections.Generic.SortedSet[string]
$body = New-Object System.Collections.Generic.List[string]
foreach ($file in Get-ChildItem (Join-Path $PSScriptRoot 'RidingProbe*.cs') | Sort-Object Name) {
    foreach ($line in Get-Content -LiteralPath $file.FullName) {
        if ($line -match '^\s*using\s+[^(]+;\s*$') { [void]$usings.Add($line.Trim()) } else { $body.Add($line) }
    }
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$merged = Join-Path $OutDir 'RidingProbeMerged.cs'
Set-Content -LiteralPath $merged -Encoding UTF8 -Value (@($usings) + $body)
Write-Output $merged
