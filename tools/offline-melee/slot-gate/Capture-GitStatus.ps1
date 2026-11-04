# Capture a stable, sorted `git status -uall` snapshot for the melee slot. READ-ONLY against LIVE.
param([Parameter(Mandatory = $true)][string]$Out)
$ErrorActionPreference = 'Stop'
$lines = & git -C 'A:\Zombera' status --porcelain -uall
if ($LASTEXITCODE -ne 0) { throw 'git status failed' }
$sorted = @($lines | Sort-Object)
$dir = Split-Path $Out -Parent
if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
[System.IO.File]::WriteAllLines($Out, $sorted, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("captured {0} paths -> {1}" -f $sorted.Count, $Out)
