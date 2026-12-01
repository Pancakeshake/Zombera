<#
.SYNOPSIS
  Idempotent Gate 3 integrated-branch ZRD1 Road Network Mesh Binary Disk Cache (EXP-040)
  + EXP-071 GodotKitLibrary Exterior .res Binary Mesh Disk Cache + BuildWorld Sub-Phase Profiler.
  Applied ONLY on the ephemeral godot/integrated-gate3 merge branch right after merging Track A
  (patches ONLY ZomberaSceneBuilder.cs, which is cleanly handled by Invoke-GodotGate3MergeAndRun.ps1).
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
$kitMeshCachePatched = $false

$rel = 'tools/godot-spike/scripts/ZomberaSceneBuilder.cs'
$full = Join-Path $WorktreeDir ($rel -replace '/', '\')
if (Test-Path -LiteralPath $full) {
    $norm = ([System.IO.File]::ReadAllText($full)).Replace("`r`n", "`n")
    $orig = $norm
    $binAnchor = "            var bin = RoadMeshStreamBuilder.BuildBinary(scene, focus.X, focus.Y, radius, out var tris, out var juncs, out _);"
    $arrAnchor = "            var arrays = new Godot.Collections.Array();"
    if ($norm -notmatch 'GodotRoadMeshDiskCache' -and $norm.Contains($binAnchor) -and $norm.Contains($arrAnchor)) {
        $hitBlock = @'
            var node = new MeshInstance3D { Name = "ZomberaRoads", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            var rdCacheDir = GodotRoadMeshDiskCache.ResolveCacheDirectory();
            var rdFp = GodotRoadMeshDiskCache.ComputeFingerprint(scene, focus, radius, out var rdFpSum);
            Vector3[] verts; Vector3[] norms; Color[] cols; int tris; int juncs;
            if (GodotRoadMeshDiskCache.TryLoad(rdCacheDir, rdFp, out var rdHit, out var rdHitMs))
            {
                RoadTriangleCount = tris = rdHit.Tris; RoadJunctionCount = juncs = rdHit.Juncs;
                verts = rdHit.Verts; norms = rdHit.Norms; cols = rdHit.Cols;
                GD.Print($"[RoadMeshCache] HIT road-{rdFp.Substring(0, 16)}.zrd1 ({rdHit.FileBytes / 1048576.0:F2} MB, tris={tris}, juncs={juncs}) in {rdHitMs} ms");
                if (tris <= 0) { parent.AddChild(node); return node; }
            }
            else
            {
            var bin = RoadMeshStreamBuilder.BuildBinary(scene, focus.X, focus.Y, radius, out tris, out juncs, out _);
'@.Replace("`r`n", "`n").TrimEnd("`n")
        $oldNodeBlock = "            var node = new MeshInstance3D { Name = `"ZomberaRoads`", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };`n            if (tris <= 0 || bin.Length < 16 + tris * 27 * 4)"
        $newNodeBlock = "            if (tris <= 0 || bin.Length < 16 + tris * 27 * 4)"
        $oldDecls = "            var verts = new Vector3[vertCount];`n            var norms = new Vector3[vertCount];`n            var cols = new Color[vertCount];"
        $newDecls = "            verts = new Vector3[vertCount];`n            norms = new Vector3[vertCount];`n            cols = new Color[vertCount];"
        $saveClose = @'
            if (GodotRoadMeshDiskCache.Save(rdCacheDir, rdFp, tris, juncs, verts, norms, cols, out var rdSaveMs, out var rdBytes))
                GD.Print($"[RoadMeshCache] MISS ({rdFpSum}) SAVED road-{rdFp.Substring(0, 16)}.zrd1 ({rdBytes / 1048576.0:F2} MB) in {rdSaveMs} ms");
            }

            var arrays = new Godot.Collections.Array();
'@.Replace("`r`n", "`n").TrimEnd("`n")
        $norm = $norm.Replace($binAnchor, $hitBlock).Replace($oldNodeBlock, $newNodeBlock).Replace($oldDecls, $newDecls).Replace($arrAnchor, $saveClose)
    }

    # EXP-071: Pre-warm & atomically cache GodotKitLibrary Exterior ArrayMeshes (105 GLBs / 64.5 MB -> binary .res)
    # plus per-subphase [BUILD_WORLD_PROFILE] timings, strictly inside ZomberaSceneBuilder.cs (no GodotKitLibrary.cs edits!).
    $buildKitsOld = @(
        '            var lib = new GodotKitLibrary(paths.KitIndexPath);',
        '            if (lib.Count == 0) return;',
        '            _kits = new GodotKitBuildingStreamer(parent, lib, data, scene);',
        '            _kits.Update(focus, force: true);',
        '            RenderedBuildingCount = _kits.RenderedCount;'
    ) -join "`n"
    $buildKitsNew = @(
        '            var lib = new GodotKitLibrary(paths.KitIndexPath);',
        '            if (lib.Count == 0) return;',
        '            _kitLib = lib; _kitIndexPath = paths.KitIndexPath;',
        '            var kitHits = WarmKitExteriorDiskCache(lib, paths.KitIndexPath, out _kitMeshCacheDir, out _kitLibSrcSig, out var kitWarmMs);',
        '            _kits = new GodotKitBuildingStreamer(parent, lib, data, scene);',
        '            _kits.Update(focus, force: true);',
        '            var kitSaved = SaveKitExteriorDiskCache(lib, paths.KitIndexPath, _kitMeshCacheDir, _kitLibSrcSig);',
        '            _savedKitMeshCount = _kits.LoadedKitCount;',
        '            GD.Print($"[KitMeshCache] exterior hits={kitHits} saved={kitSaved} warmMs={kitWarmMs} loadedKits={_kits.LoadedKitCount}");',
        '            RenderedBuildingCount = _kits.RenderedCount;'
    ) -join "`n"
    $buildWorldOld = @(
        '            var data = GodotWorldSceneData.Load(paths.SceneJsonPath);',
        '            _terrain = new GodotTerrainAndWaterBuilder(parent, scene, data);',
        '            _director?.SetGround(scene.Terrain);',
        '            _terrain.Update(focus, buildAll: true);',
        '            _roadParent = parent;',
        '            _roadNode = BuildRoadNetworkMesh(parent, scene, focus);',
        '            _roadFocusXZ = focus;',
        '            BuildKitBuildings(parent, scene, paths, data, focus);',
        '            if (_kits == null) BuildCityBuildings(parent, scene, focus);',
        '            if (File.Exists(paths.EdgeKitIndexPath) && data.Buildings.Length > 0)',
        '            {',
        '                var placements = Path.Combine(Path.GetDirectoryName(paths.SceneJsonPath) ?? "", "placements");',
        '                _street = new GodotStreetscapeDresser(parent, new GodotKitLibrary(paths.EdgeKitIndexPath), placements, paths.VehiclesDir, data, scene, focus);',
        '                _street.Update(focus, buildAll: true);',
        '                _director?.SetLampSources(_street.LampHeads.ToArray());',
        '            }',
        '            ApplyAtmosphereNow(_lastSimHours, _lastWeather);'
    ) -join "`n"
    $buildWorldNew = @(
        '            var bwSw = System.Diagnostics.Stopwatch.StartNew();',
        '            var data = GodotWorldSceneData.Load(paths.SceneJsonPath);',
        '            var bwSceneMs = bwSw.ElapsedMilliseconds; bwSw.Restart();',
        '            _terrain = new GodotTerrainAndWaterBuilder(parent, scene, data);',
        '            _director?.SetGround(scene.Terrain);',
        '            _terrain.Update(focus, buildAll: true);',
        '            var bwTerrainMs = bwSw.ElapsedMilliseconds; bwSw.Restart();',
        '            _roadParent = parent;',
        '            _roadNode = BuildRoadNetworkMesh(parent, scene, focus);',
        '            _roadFocusXZ = focus;',
        '            var bwRoadMs = bwSw.ElapsedMilliseconds; bwSw.Restart();',
        '            BuildKitBuildings(parent, scene, paths, data, focus);',
        '            if (_kits == null) BuildCityBuildings(parent, scene, focus);',
        '            var bwKitsMs = bwSw.ElapsedMilliseconds; bwSw.Restart();',
        '            if (File.Exists(paths.EdgeKitIndexPath) && data.Buildings.Length > 0)',
        '            {',
        '                var placements = Path.Combine(Path.GetDirectoryName(paths.SceneJsonPath) ?? "", "placements");',
        '                _street = new GodotStreetscapeDresser(parent, new GodotKitLibrary(paths.EdgeKitIndexPath), placements, paths.VehiclesDir, data, scene, focus);',
        '                _street.Update(focus, buildAll: true);',
        '                _director?.SetLampSources(_street.LampHeads.ToArray());',
        '            }',
        '            var bwStreetMs = bwSw.ElapsedMilliseconds; bwSw.Restart();',
        '            ApplyAtmosphereNow(_lastSimHours, _lastWeather);',
        '            GD.Print($"[BUILD_WORLD_PROFILE] sceneJsonMs={bwSceneMs} terrainMs={bwTerrainMs} roadMs={bwRoadMs} kitsMs={bwKitsMs} streetMs={bwStreetMs} atmoMs={bwSw.ElapsedMilliseconds}");'
    ) -join "`n"
    $kitHelpers = @'
        private GodotKitLibrary _kitLib;
        private string _kitIndexPath = "", _kitMeshCacheDir = "", _kitLibSrcSig = "";
        private int _savedKitMeshCount;

        private static bool IsKitMeshCacheDisabled() =>
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_WORLDSIM_CACHE"), "1", StringComparison.Ordinal) ||
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_KIT_MESH_CACHE"), "1", StringComparison.Ordinal);

        private static string ComputeKitLibrarySourceSig()
        {
            var p = Godot.ProjectSettings.GlobalizePath("res://scripts/World/GodotKitLibrary.cs");
            if (string.IsNullOrEmpty(p) || !File.Exists(p)) return "KITMESH-v1:nosrc";
            var txt = File.ReadAllText(p).Replace("\r\n", "\n");
            var h = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"KITMESH-v1:{txt.Length}\n{txt}"))).ToLowerInvariant();
            return h.Substring(0, 16);
        }

        private static string ComputeKitExteriorResPath(string cacheDir, string kitDir, string relFile, string srcSig)
        {
            var full = Path.Combine(kitDir, relFile ?? "");
            if (string.IsNullOrEmpty(full) || !File.Exists(full)) return null;
            var fi = new FileInfo(full);
            var key = $"KITMESH-v1|ext|{srcSig}|{Path.GetFullPath(full).ToLowerInvariant()}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
            var hex = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key))).ToLowerInvariant().Substring(0, 16);
            return Path.Combine(cacheDir, $"ext-{hex}.res");
        }

        private static Dictionary<string, Mesh> GetKitExteriorDict(GodotKitLibrary lib) =>
            typeof(GodotKitLibrary).GetField("_exterior", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(lib) as Dictionary<string, Mesh>;

        private static int WarmKitExteriorDiskCache(GodotKitLibrary lib, string indexPath, out string cacheDir, out string srcSig, out long warmMs)
        {
            cacheDir = Path.Combine(GodotRoadMeshDiskCache.ResolveCacheDirectory(), "kit-mesh-res");
            srcSig = ComputeKitLibrarySourceSig(); warmMs = 0;
            if (IsKitMeshCacheDisabled() || lib == null || !Directory.Exists(cacheDir)) return 0;
            var dict = GetKitExteriorDict(lib); var kitDir = Path.GetDirectoryName(indexPath) ?? "";
            if (dict == null) return 0;
            var sw = System.Diagnostics.Stopwatch.StartNew(); var hits = 0;
            foreach (var e in lib.Entries)
            {
                if (dict.ContainsKey(e.Name)) continue;
                var resPath = ComputeKitExteriorResPath(cacheDir, kitDir, e.File, srcSig);
                if (string.IsNullOrEmpty(resPath) || !File.Exists(resPath)) continue;
                try
                {
                    var loaded = ResourceLoader.Load<ArrayMesh>(resPath, "", ResourceLoader.CacheMode.Ignore);
                    if (loaded != null && loaded.GetSurfaceCount() > 0) { dict[e.Name] = loaded; hits++; }
                } catch { }
            }
            warmMs = sw.ElapsedMilliseconds;
            return hits;
        }

        private static int SaveKitExteriorDiskCache(GodotKitLibrary lib, string indexPath, string cacheDir, string srcSig)
        {
            if (IsKitMeshCacheDisabled() || lib == null || string.IsNullOrEmpty(cacheDir)) return 0;
            var dict = GetKitExteriorDict(lib); var kitDir = Path.GetDirectoryName(indexPath) ?? "";
            if (dict == null || dict.Count == 0) return 0;
            Directory.CreateDirectory(cacheDir); var saved = 0;
            foreach (var e in lib.Entries)
            {
                if (!dict.TryGetValue(e.Name, out var mesh) || mesh is not ArrayMesh am || am.GetSurfaceCount() == 0) continue;
                var resPath = ComputeKitExteriorResPath(cacheDir, kitDir, e.File, srcSig);
                if (string.IsNullOrEmpty(resPath) || File.Exists(resPath)) continue;
                var tmp = $"{resPath}.{System.Environment.ProcessId}.{Guid.NewGuid():N}.tmp.res";
                try
                {
                    if (ResourceSaver.Save(am, tmp) == Error.Ok && File.Exists(tmp)) { File.Move(tmp, resPath, overwrite: true); saved++; }
                    else if (File.Exists(tmp)) File.Delete(tmp);
                } catch { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
            }
            return saved;
        }

        private void BuildKitBuildings(
'@.Replace("`r`n", "`n").TrimEnd("`n")
    if ($norm -notmatch 'WarmKitExteriorDiskCache' -and $norm.Contains($buildKitsOld) -and $norm.Contains('        private void BuildKitBuildings(')) {
        $norm = $norm.Replace($buildKitsOld, $buildKitsNew).Replace('        private void BuildKitBuildings(', $kitHelpers)
        if ($norm.Contains($buildWorldOld)) { $norm = $norm.Replace($buildWorldOld, $buildWorldNew) }
        $updOld = "            _kits.Update(focusXZ);`n            RenderedBuildingCount = _kits.RenderedCount;"
        $updNew = "            _kits.Update(focusXZ);`n            if (_kits.LoadedKitCount > _savedKitMeshCount && _kitLib != null) { SaveKitExteriorDiskCache(_kitLib, _kitIndexPath, _kitMeshCacheDir, _kitLibSrcSig); _savedKitMeshCount = _kits.LoadedKitCount; }`n            RenderedBuildingCount = _kits.RenderedCount;"
        if ($norm.Contains($updOld)) { $norm = $norm.Replace($updOld, $updNew) }
    }
    $kitMeshCachePatched = ($norm -match 'WarmKitExteriorDiskCache') -and ($norm -match 'SaveKitExteriorDiskCache') -and ($norm -match 'kit-mesh-res')

    if ($norm -ne $orig) {
        [System.IO.File]::WriteAllText($full, $norm.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($rel)
    }
}

if ($changed.Count -gt 0 -and -not $NoCommit) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        foreach ($r in $changed) { $null = & git -C $WorktreeDir add -- $r 2>&1 }
        $null = & git -C $WorktreeDir commit -m 'chore(godot-qa): EXP-040/071 ZRD1 road cache + KitMesh .res disk cache + BuildWorld profiler' 2>&1
    } finally { $ErrorActionPreference = $prevEap }
}

[ordered]@{
    ok = $true; worktree = $WorktreeDir; patchedCount = $changed.Count; patchedFiles = @($changed.ToArray())
    kitMeshCachePatched = $kitMeshCachePatched
} | ConvertTo-Json -Compress
