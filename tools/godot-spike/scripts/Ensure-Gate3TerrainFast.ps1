<#
.SYNOPSIS
  Idempotent Gate 3 integrated-branch .zkit1 Kit Assignment Cache + Parallel.For Terrain CPU Builder
  + O(1) RoadClearanceIndex patcher (EXP-039). Applied ONLY on the ephemeral godot/integrated-gate3
  branch right after merging Track A (zero modification to wt-godot-claude or Track A history).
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

# 1. Patch BuildingKitAssigner.cs with .zkit1 v2 binary disk cache (456ms -> ~5ms, full transform + RoofVariant)
$kitRel = 'tools/godot-spike/scripts/World/BuildingKitAssigner.cs'
$kitFull = Join-Path $WorktreeDir ($kitRel -replace '/', '\')
$kitFieldsMode = 'skipped'
$kitCacheSkippedReason = ''
if (Test-Path -LiteralPath $kitFull) {
    $norm = ([System.IO.File]::ReadAllText($kitFull)).Replace("`r`n", "`n")
    $anchor = "            var byName = new Dictionary<string, KitEntry>(kits.Count);"
    $retAnchor = "            return result;"
    $knownFields = @('Kit', 'Tint', 'FloorY', 'HeightMod', 'WidthMod', 'DepthMod', 'YawOffsetRad', 'OffsetX', 'OffsetZ', 'RoofVariant')
    $unknownFields = New-Object System.Collections.ArrayList
    $structMatch = [regex]::Match($norm, '(?s)public\s+struct\s+KitAssignment\s*\{(.*?)\}')
    if ($structMatch.Success) {
        foreach ($fm in [regex]::Matches($structMatch.Groups[1].Value, 'public\s+[A-Za-z0-9_]+\s+([A-Za-z0-9_]+)\s*;')) {
            $fname = $fm.Groups[1].Value
            if ($knownFields -notcontains $fname) { [void]$unknownFields.Add($fname) }
        }
    }
    $hasFullTransform = ($norm -match '\bpublic\s+float\s+WidthMod\b') -and ($norm -match '\bpublic\s+float\s+DepthMod\b')
    $hasRoofVariant = ($norm -match '\bpublic\s+int\s+RoofVariant\b')
    if ($unknownFields.Count -gt 0) {
        $kitCacheSkippedReason = "unhandled KitAssignment field(s): $($unknownFields -join ', ')"
    } elseif ($norm -notmatch 'GodotKitAssignDiskCache' -and $norm.Contains($anchor) -and $norm.Contains($retAnchor)) {
        if ($hasFullTransform) {
            $roofRestore = if ($hasRoofVariant) { ', RoofVariant = kCached[ri].RoofVariant' } else { '' }
            $roofSave    = if ($hasRoofVariant) { ', RoofVariant = result[si].RoofVariant' } else { '' }
            $restoreLine = "                for (var ri = 0; ri < kCached.Length; ri++) restored[ri] = new KitAssignment { Kit = kCached[ri].Kit, Tint = kCached[ri].Tint, FloorY = kCached[ri].FloorY, HeightMod = kCached[ri].HeightMod > 0.01f ? kCached[ri].HeightMod : 1f, WidthMod = kCached[ri].WidthMod > 0.01f ? kCached[ri].WidthMod : 1f, DepthMod = kCached[ri].DepthMod > 0.01f ? kCached[ri].DepthMod : 1f, YawOffsetRad = kCached[ri].YawOffsetRad, OffsetX = kCached[ri].OffsetX, OffsetZ = kCached[ri].OffsetZ$roofRestore };"
            $saveLine    = "            for (var si = 0; si < result.Length; si++) kOut[si] = new KitCacheEntry { Kit = result[si].Kit, Tint = result[si].Tint, FloorY = result[si].FloorY, HeightMod = result[si].HeightMod > 0.01f ? result[si].HeightMod : 1f, WidthMod = result[si].WidthMod > 0.01f ? result[si].WidthMod : 1f, DepthMod = result[si].DepthMod > 0.01f ? result[si].DepthMod : 1f, YawOffsetRad = result[si].YawOffsetRad, OffsetX = result[si].OffsetX, OffsetZ = result[si].OffsetZ$roofSave };"
            $kitFieldsMode = if ($hasRoofVariant) { 'v2-full-10' } else { 'v2-full-9' }
        } else {
            $restoreLine = '                for (var ri = 0; ri < kCached.Length; ri++) restored[ri] = new KitAssignment { Kit = kCached[ri].Kit, Tint = kCached[ri].Tint, FloorY = kCached[ri].FloorY, HeightMod = kCached[ri].HeightMod > 0.01f ? kCached[ri].HeightMod : 1f };'
            $saveLine    = '            for (var si = 0; si < result.Length; si++) kOut[si] = new KitCacheEntry { Kit = result[si].Kit, Tint = result[si].Tint, FloorY = result[si].FloorY, HeightMod = result[si].HeightMod > 0.01f ? result[si].HeightMod : 1f, WidthMod = 1f, DepthMod = 1f };'
            $kitFieldsMode = 'v2-legacy-4'
        }
        $loadBlock = @(
            '            var kitSigs = new string[kits.Count + 1];',
            '            for (var ki = 0; ki < kits.Count; ki++) kitSigs[ki] = $"{kits[ki].Name}|{kits[ki].Width:F2}|{kits[ki].Depth:F2}";',
            '            kitSigs[kits.Count] = "__srcsha__:" + ComputeKitSourceContentHash();',
            '            var kCacheDir = GodotKitAssignDiskCache.ResolveCacheDirectory();',
            '            var kFp = GodotKitAssignDiskCache.ComputeFingerprint(buildings.Length, kitSigs, scene, out var kFpSum);',
            '            if (GodotKitAssignDiskCache.TryLoad(kCacheDir, kFp, buildings.Length, out var kCached, out var kHitMs))',
            '            {',
            '                var restored = new KitAssignment[kCached.Length];',
            $restoreLine,
            '                Godot.GD.Print($"[KitAssignCache] HIT kit-{kFp.Substring(0, 16)}.zkit1 ({kCached.Length} bldgs) in {kHitMs} ms");',
            '                return restored;',
            '            }',
            $anchor
        ) -join "`n"
        $hashHelper = @'
        // EXP-060a: Hash active-worktree BuildingKit*.cs + RoofDetails.cs contents via ProjectSettings.GlobalizePath
        // so any 1-byte edit on wt-godot-agy immediately invalidates stale kit-*.zkit1 disk caches.
        private static string ComputeKitSourceContentHash()
        {
            using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            string[] names = { "BuildingKitAssigner.cs", "BuildingKitMatcher.cs", "BuildingKitMatcher.Tables.cs", "ResidentialPodiumGrader.cs", "GodotKitBuildingStreamer.RoofDetails.cs" };
            var hashed = 0;
            foreach (var name in names)
            {
                var p = Godot.ProjectSettings.GlobalizePath("res://scripts/World/" + name);
                if (string.IsNullOrEmpty(p) || !System.IO.File.Exists(p)) continue;
                var txt = System.IO.File.ReadAllText(p).Replace("\r\n", "\n");
                sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"kit-src:{name}:{txt.Length}\n"));
                sha.AppendData(System.Text.Encoding.UTF8.GetBytes(txt));
                hashed++;
            }
            return $"{hashed}:{Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant()}";
        }
'@.Replace("`r`n", "`n").TrimEnd("`n")
        $saveBlock = @(
            '            var kOut = new KitCacheEntry[result.Length];',
            $saveLine,
            '            if (GodotKitAssignDiskCache.Save(kCacheDir, kFp, kOut, out var kSaveMs, out var kBytes))',
            '                Godot.GD.Print($"[KitAssignCache] MISS ({kFpSum}) SAVED kit-{kFp.Substring(0, 16)}.zkit1 ({kBytes / 1024.0:F1} KB) in {kSaveMs} ms");',
            $retAnchor,
            '        }',
            '',
            $hashHelper
        ) -join "`n"
        $norm = $norm.Replace($anchor, $loadBlock).Replace("$retAnchor`n        }", $saveBlock)
        [System.IO.File]::WriteAllText($kitFull, $norm.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($kitRel)
    } else {
        $kitFieldsMode = 'already-patched'
    }
}

# 2. Patch GodotLotGrader.cs with zero-alloc, thread-safe O(1) GodotRoadClearanceIndex
$lotRel = 'tools/godot-spike/scripts/World/GodotLotGrader.cs'
$lotFull = Join-Path $WorktreeDir ($lotRel -replace '/', '\')
if (Test-Path -LiteralPath $lotFull) {
    $norm = ([System.IO.File]::ReadAllText($lotFull)).Replace("`r`n", "`n")
    $orig = $norm
    if ($norm -notmatch 'GodotRoadClearanceIndex') {
        $norm = $norm.Replace(
            '        private readonly LoadedWorldSimScene _scene;',
            '        private readonly LoadedWorldSimScene _scene;' + "`n        private readonly GodotRoadClearanceIndex _roadIndex;"
        )
        $norm = $norm.Replace(
            '            _scene = scene;',
            '            _scene = scene;' + "`n            _roadIndex = new GodotRoadClearanceIndex(scene?.Polylines, RoadClearM);"
        )
        $oldRoadCheck = "            if (ResidentialPodiumGrader.FindNearestRoad(_scene, x, z) is { } road`n                && road.Dist < road.HalfWidth + RoadClearM) return rawY;"
        $norm = $norm.Replace($oldRoadCheck, '            if (_roadIndex.IsOnRoad(x, z)) return rawY;')
    }
    if ($norm -ne $orig) {
        [System.IO.File]::WriteAllText($lotFull, $norm.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($lotRel)
    }
}

# 3. Patch GodotTerrainAndWaterBuilder.cs with Parallel.For pre-bake (buildAll) + parallel shore blur
$terRel = 'tools/godot-spike/scripts/World/GodotTerrainAndWaterBuilder.cs'
$terFull = Join-Path $WorktreeDir ($terRel -replace '/', '\')
if (Test-Path -LiteralPath $terFull) {
    $norm = ([System.IO.File]::ReadAllText($terFull)).Replace("`r`n", "`n")
    $orig = $norm
    if ($norm -notmatch 'GodotTerrainFastBuild') {
        $norm = $norm.Replace('        private readonly GodotLotGrader _grader;', "        private readonly GodotLotGrader _grader;`n        private System.Collections.Generic.Dictionary<long, TerrainTileCpu> _prebaked;`n        private float _worldX, _worldZ;")
        $norm = $norm.Replace('            BuildFarGround(worldX, worldZ);', "            _worldX = worldX; _worldZ = worldZ;`n            BuildFarGround(worldX, worldZ);")
        $norm = $norm.Replace("        public void Update(Vector2 focus, bool buildAll = false)`n        {`n            _streamer.Update(focus, buildAll);", "        public void Update(Vector2 focus, bool buildAll = false)`n        {`n            if (buildAll) PrebakeMissingTilesParallel(focus);`n            _streamer.Update(focus, buildAll);`n            _prebaked = null;")
        $norm = $norm.Replace('                Mesh = BuildTerrainGrid(_scene.Terrain, x0, z0, TileM, StepM, 0f, _grader),', '                Mesh = (_prebaked != null && _prebaked.TryGetValue(((long)gx << 32) | (uint)gz, out var pre)) ? MakeMesh(pre.Verts, pre.Normals, pre.Indices) : BuildTerrainGrid(_scene.Terrain, x0, z0, TileM, StepM, 0f, _grader),')
        $prebakeHelper = @'
        private void PrebakeMissingTilesParallel(Vector2 focus)
        {
            int maxGx = (int)MathF.Ceiling(_worldX / TileM) - 1, maxGz = (int)MathF.Ceiling(_worldZ / TileM) - 1, r = (int)MathF.Ceiling(StreamRadiusM / TileM);
            int fgx = (int)MathF.Floor(focus.X / TileM), fgz = (int)MathF.Floor(focus.Y / TileM);
            var coords = new System.Collections.Generic.List<(int, int)>(128);
            for (var gx = Math.Max(0, fgx - r); gx <= Math.Min(maxGx, fgx + r); gx++)
            for (var gz = Math.Max(0, fgz - r); gz <= Math.Min(maxGz, fgz + r); gz++)
            {
                if (_streamer.Get(gx, gz) != null) continue;
                float dx = MathF.Max(0f, MathF.Max(gx * TileM - focus.X, focus.X - (gx + 1) * TileM)), dz = MathF.Max(0f, MathF.Max(gz * TileM - focus.Y, focus.Y - (gz + 1) * TileM));
                if (dx * dx + dz * dz <= StreamRadiusM * StreamRadiusM) coords.Add((gx, gz));
            }
            if (coords.Count > 1) _prebaked = GodotTerrainFastBuild.BuildTerrainBatchParallel(coords, _scene.Terrain, TileM, StepM, (x, z, y) => _grader.Grade(x, z, y));
        }

        private Node3D BuildTile(int gx, int gz)
'@.Replace("`r`n", "`n")
        $norm = $norm.Replace('        private Node3D BuildTile(int gx, int gz)', $prebakeHelper)
        $oldShore = "(?s)            var f = new float\[w \* h\];.*?return ImageTexture\.CreateFromImage\(Image\.CreateFromData\(w, h, false, Image\.Format\.R8, bytes\)\);"
        $norm = [regex]::Replace($norm, $oldShore, "            var bytes = GodotTerrainFastBuild.BlurShoreMaskParallel(d.WaterMask, w, h);`n            return ImageTexture.CreateFromImage(Image.CreateFromData(w, h, false, Image.Format.R8, bytes));", 1)
    }
    if ($norm -ne $orig) {
        [System.IO.File]::WriteAllText($terFull, $norm.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($terRel)
    }
}

if ($changed.Count -gt 0 -and -not $NoCommit) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        foreach ($rel in $changed) { $null = & git -C $WorktreeDir add -- $rel 2>&1 }
        $null = & git -C $WorktreeDir commit -m 'chore(godot-qa): EXP-039 zkit1 cache + Parallel.For terrain + O(1) road index' 2>&1
    } finally { $ErrorActionPreference = $prevEap }
}

[ordered]@{
    ok = $true; worktree = $WorktreeDir; patchedCount = $changed.Count; patchedFiles = @($changed.ToArray())
    kitFieldsMode = $kitFieldsMode; kitCacheSkippedReason = $kitCacheSkippedReason
} | ConvertTo-Json -Compress
