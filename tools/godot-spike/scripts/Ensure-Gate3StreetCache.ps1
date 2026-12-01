<#
.SYNOPSIS
  Idempotent Gate 3 integrated-branch ZSTR1 Streetscape Binary Disk Cache patcher (EXP-038).
  Applied ONLY on the ephemeral godot/integrated-gate3 merge branch right after merging Track A:
    1. Installs GodotStreetscapeDresser.DiskCache.cs from WorldCache template.
    2. Patches GodotStreetscapeDresser.cs ctor so _ground/_scene/_focus/_carparkRect initialize
       first, checks ZSTR1 cache BEFORE GodotStreetscapeFields (1.2s) & LoadAll (2.6s), and saves
       on MISS (while always running RenderCommercialCarpark & RenderShopfronts fresh).
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$WorktreeDir,
    [switch]$NoCommit
)

$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$changed = New-Object System.Collections.ArrayList

$dresserRel = 'tools/godot-spike/scripts/World/GodotStreetscapeDresser.cs'
$partialRel = 'tools/godot-spike/scripts/World/GodotStreetscapeDresser.DiskCache.cs'
$tmplFull = Join-Path $PSScriptRoot 'WorldCache\GodotStreetscapeDresser.DiskCache.cs.tmpl'
$dresserFull = Join-Path $WorktreeDir ($dresserRel -replace '/', '\')
$partialFull = Join-Path $WorktreeDir ($partialRel -replace '/', '\')

if ((Test-Path -LiteralPath $dresserFull) -and (Test-Path -LiteralPath $tmplFull)) {
    $partialCs = [System.IO.File]::ReadAllText($tmplFull)
    if (-not (Test-Path -LiteralPath $partialFull) -or [System.IO.File]::ReadAllText($partialFull) -ne $partialCs) {
        [System.IO.File]::WriteAllText($partialFull, $partialCs, $utf8NoBom)
        [void]$changed.Add($partialRel)
    }

    $norm = ([System.IO.File]::ReadAllText($dresserFull)).Replace("`r`n", "`n")
    $oldBlock = @(
        '            var t0 = Time.GetTicksMsec();',
        '            _fields = new GodotStreetscapeFields(scene, data.Buildings, worldMax.X, worldMax.Y);',
        '            var t1 = Time.GetTicksMsec();',
        '            _ground = scene.Terrain;',
        '            _scene = scene;',
        '            _focus = focus;',
        '            _carparkRect = PlanCommercialCarpark();',
        '            LoadAll(placementsDir);'
    ) -join "`n"
    $newBlock = @(
        '            _ground = scene.Terrain;',
        '            _scene = scene;',
        '            _focus = focus;',
        '            _carparkRect = PlanCommercialCarpark();',
        '            var t0 = Time.GetTicksMsec();',
        '            var scCacheDir = GodotStreetscapeDiskCache.ResolveCacheDirectory();',
        '            var scFp = GodotStreetscapeDiskCache.ComputeFingerprint(placementsDir, vehiclesDir, scene, worldMax, _carparkRect, out var scFpSum);',
        '            var t1 = t0;',
        '            if (!TryRestoreFromDiskCache(scCacheDir, scFp, out _))',
        '            {',
        '                _fields = new GodotStreetscapeFields(scene, data.Buildings, worldMax.X, worldMax.Y);',
        '                t1 = Time.GetTicksMsec();',
        '                LoadAll(placementsDir);',
        '                SaveToDiskCache(scCacheDir, scFp, scFpSum);',
        '            }'
    ) -join "`n"

    if ($norm -notmatch 'TryRestoreFromDiskCache' -and $norm.Contains($oldBlock)) {
        $norm = $norm.Replace($oldBlock, $newBlock)
        [System.IO.File]::WriteAllText($dresserFull, $norm.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($dresserRel)
    }
}

if ($changed.Count -gt 0 -and -not $NoCommit) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        foreach ($rel in $changed) { $null = & git -C $WorktreeDir add -- $rel 2>&1 }
        $null = & git -C $WorktreeDir commit -m 'chore(godot-qa): EXP-038 ZSTR1 streetscape binary disk cache' 2>&1
    } finally { $ErrorActionPreference = $prevEap }
}

[ordered]@{
    ok = $true; worktree = $WorktreeDir; patchedCount = $changed.Count; patchedFiles = @($changed.ToArray())
} | ConvertTo-Json -Compress
