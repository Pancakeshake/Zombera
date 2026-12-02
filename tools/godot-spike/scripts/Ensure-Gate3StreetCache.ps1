<#
.SYNOPSIS
  Idempotent Gate 3 integrated-branch ZSTR1 Streetscape Binary Disk Cache + EXP-075 Fast-Miss patcher
  (EXP-038 / EXP-062 / EXP-073 / EXP-075). Applied ONLY on godot/integrated-gate3 right after Track A merge:
    1. Installs GodotStreetscapeDresser.DiskCache.cs with EXP-073 scoped SHA256 hash (ZSTR1-SCOPED-v3) +
       EXP-075 LoadAllFast / AddPowerLinesFast / SnapOrphanSwitchbackPolesFast (parallel PushPoleOffRoad +
       24m->95m parallel pre-filter + in-pass-cascade dirty-frontier orphan pole snap).
    2. Patches GodotStreetscapeDresser.cs ctor to use GodotStreetscapeFastCache (ZSF1 fields + ZPL1 placements),
       run LoadAllFast + AddResidentialYardTrees before SaveToDiskCache, and emit [STREET_PROFILE].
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
$wildcardStreetHashPatched = $false
$scopedStreetHashPatched = $false
$streetFastMissPatched = $false

if ((Test-Path -LiteralPath $dresserFull) -and (Test-Path -LiteralPath $tmplFull)) {
    $tmplNorm = ([System.IO.File]::ReadAllText($tmplFull)).Replace("`r`n", "`n")
    $wildcardHelper = @'
            return Resolve(name);
        }

        // EXP-062/073: Scoped SHA256 content-hash over ONLY true streetscape dependencies via
        // ProjectSettings.GlobalizePath("res://scripts/World"): GodotStreetscapeDresser*.cs (excl. DiskCache.cs),
        // GodotStreetscapeFields.cs, ResidentialPodiumGrader.cs, BuildingKitAssigner.cs & BuildingKitMatcher*.cs.
        // Explicitly excludes non-streetscape files (GodotTerrainAndWaterBuilder*, GodotKitBuildingStreamer*/RoofDetails,
        // GodotKitLibrary, GodotCellStreamer, GodotLotGrader, RoadHairpinFilletPass*, GodotSubsystemBootstrap*).
        public static string CombineWildcardStreetFingerprint(string baseFp, out int wildcardCount) =>
            CombineWildcardStreetFingerprintFromDir(baseFp, Godot.ProjectSettings.GlobalizePath("res://scripts/World"), out wildcardCount);

        private static bool IsExcludedFromStreetCache(string fileName) =>
            string.Equals(fileName, "GodotStreetscapeDresser.DiskCache.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("GodotTerrainAndWaterBuilder", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("GodotKitBuildingStreamer", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "GodotKitLibrary.cs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "GodotCellStreamer.cs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "GodotLotGrader.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("RoadHairpinFilletPass", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("GodotSubsystemBootstrap", StringComparison.OrdinalIgnoreCase);

        public static string CombineWildcardStreetFingerprintFromDir(string baseFp, string worldDir, out int wildcardCount)
        {
            wildcardCount = 0;
            using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"ZSTR1-SCOPED-v3:{baseFp ?? ""}\n"));
            if (string.IsNullOrEmpty(worldDir) || !Directory.Exists(worldDir))
                return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();

            var files = Directory.GetFiles(worldDir, "GodotStreetscapeDresser*.cs", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var path in files)
            {
                if (IsExcludedFromStreetCache(Path.GetFileName(path))) continue;
                AppendNormalizedFileHash(sha, path);
                wildcardCount++;
            }
            string[] extraDeps = { "GodotStreetscapeFields.cs", "ResidentialPodiumGrader.cs", "BuildingKitAssigner.cs", "BuildingKitMatcher.cs", "BuildingKitMatcher.Tables.cs" };
            foreach (var dep in extraDeps)
            {
                var p = Path.Combine(worldDir, dep);
                if (!File.Exists(p)) continue;
                AppendNormalizedFileHash(sha, p);
                wildcardCount++;
            }
            return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }

        private static void AppendNormalizedFileHash(System.Security.Cryptography.IncrementalHash sha, string path)
        {
            var name = Path.GetFileName(path);
            var normalized = File.ReadAllText(path).Replace("\r\n", "\n");
            var bytes = System.Text.Encoding.UTF8.GetBytes(normalized);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"street-src:{name}:{bytes.Length}\n"));
            sha.AppendData(bytes);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes("\n"));
        }

        // EXP-075: Fast-miss streetscape loader using ZPL1 binary placement cache + parallel PushPoleOffRoad +
        // 24m->95m parallel pre-filtered dirty-frontier SnapOrphanSwitchbackPolesFast (bit-exact, 0 visual diffs).
        private void LoadAllFast(string dir, out string profile)
        {
            profile = "";
            if (!Directory.Exists(dir)) { GD.PrintErr($"[STREET] no placements dir {dir}"); return; }
            string[] pats = {
                "placements-street-grid-*.json", "placements-parked-cars.json", "placements-power-lines.json",
                "placements-fences.json", "placements-city-trees.json", "placements-city-garden-*.json",
                "placements-parks.json", "placements-wilderness-nature-*.json",
                "placements-street-lamps.json", "placements-traffic-lights.json", "placements-street-signs.json"
            };
            var groups = GodotStreetscapeFastCache.LoadAllPlacementGroups(dir, pats, out var parseMs, out _);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var f in MaterializeGroup(groups["placements-street-grid-*.json"]))
                foreach (var it in f.Items) if (it.Prefab.StartsWith("SM_KerbRamp", StringComparison.Ordinal)) AddDriveway(it.X, it.Z);
            foreach (var f in Seat(MaterializeGroup(groups["placements-parked-cars.json"]))) AddCars(f.Items);
            var carsMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var f in MaterializeGroup(groups["placements-power-lines.json"])) AddPowerLinesFast(f);
            var powerMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var f in Seat(MaterializeGroup(groups["placements-fences.json"]))) AddFences(f.Lines);
            var fencesMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var pat in new[] { "placements-city-trees.json", "placements-city-garden-*.json", "placements-parks.json" })
                foreach (var f in Seat(MaterializeGroup(groups[pat]))) { AddVegetation(f.Items, residential: true); AddHedges(f.Lines); }
            foreach (var f in Seat(MaterializeGroup(groups["placements-wilderness-nature-*.json"]))) AddVegetation(f.Items, residential: false);
            var vegMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var pat in new[] { "placements-street-lamps.json", "placements-traffic-lights.json", "placements-street-signs.json" })
                foreach (var f in Seat(MaterializeGroup(groups[pat]))) AddPlain(f.Items);
            EmitDownhillRoadsideCanopy();
            var plainMs = sw.ElapsedMilliseconds;
            profile = $"parseMs={parseMs} carsMs={carsMs} powerMs={powerMs} fencesMs={fencesMs} vegMs={vegMs} plainMs={plainMs} ";
        }

        private static RawFile[] MaterializeGroup(CachedPlacementGroup g)
        {
            var res = new RawFile[g.FileItems.Length]; var pool = g.Pool;
            for (var fi = 0; fi < res.Length; fi++)
            {
                var rf = new RawFile(); var its = g.FileItems[fi]; rf.Items.Capacity = its.Length;
                for (var k = 0; k < its.Length; k++) { var it = its[k]; rf.Items.Add(new RawItem { Prefab = pool[it.PrefabId], X = it.X, Y = it.Y, Z = it.Z, Yaw = it.Yaw, Sx = it.Sx, Sy = it.Sy, Sz = it.Sz }); }
                var lns = g.FileLines[fi]; rf.Lines.Capacity = lns.Length;
                for (var k = 0; k < lns.Length; k++) { var ln = lns[k]; rf.Lines.Add(new RawLine { Prefab = pool[ln.PrefabId], Piece = ln.Piece, Points = ln.Points }); }
                res[fi] = rf;
            }
            return res;
        }

        private void AddPowerLinesFast(RawFile f)
        {
            var poles = new List<RawItem>(f.Items.Count);
            foreach (var it in f.Items)
                if (IsInCarparkOverheadClearance(it.X, it.Z)) Skip("carpark-underground-pole");
                else if (Resolve(it.Prefab) >= 0) poles.Add(it);
                else Skip(it.Prefab);
            var snapGrid = new Dictionary<long, List<int>>();
            for (var i = 0; i < poles.Count; i++) GridAdd(snapGrid, poles[i].X, poles[i].Z, PoleSnapM, i);
            var ends = new int[f.Lines.Count * 2]; var degree = new int[poles.Count];
            for (var w = 0; w < f.Lines.Count; w++) SnapWire(f.Lines[w], poles, snapGrid, ends, degree, w);
            var alias = DedupePoles(poles, degree);
            var polesArr = poles.ToArray();
            System.Threading.Tasks.Parallel.For(0, polesArr.Length, i =>
            {
                if (alias[i] != i || _fields.RoadEdgeDist(polesArr[i].X, polesArr[i].Z) >= 3.0f) return;
                polesArr[i] = PushPoleOffRoad(polesArr[i]);
            });
            for (var i = 0; i < polesArr.Length; i++) poles[i] = polesArr[i];
            SnapOrphanSwitchbackPolesFast(poles, alias, ends);
            for (var i = 0; i < poles.Count; i++)
                if (alias[i] == i) AddProp(Resolve(poles[i].Prefab), poles[i].X, _ground.Sample(poles[i].X, poles[i].Z), poles[i].Z, poles[i].Yaw * Deg, poles[i].Sx, poles[i].Sy, poles[i].Sz);
            var spans = new HashSet<long>();
            for (var w = 0; w < f.Lines.Count; w++) AddSpan(f.Lines[w], poles, alias, ends[w * 2], ends[w * 2 + 1], spans);
        }

        private void SnapOrphanSwitchbackPolesFast(List<RawItem> poles, int[] alias, int[] ends)
        {
            var adj = new Dictionary<int, List<int>>();
            for (var w = 0; w + 1 < ends.Length; w += 2)
            {
                if (ends[w] < 0 || ends[w + 1] < 0) continue;
                int ka = alias[ends[w]], kb = alias[ends[w + 1]]; if (ka == kb) continue;
                if (!adj.TryGetValue(ka, out var la)) adj[ka] = la = new List<int>(3); if (!la.Contains(kb)) la.Add(kb);
                if (!adj.TryGetValue(kb, out var lb)) adj[kb] = lb = new List<int>(3); if (!lb.Contains(ka)) lb.Add(ka);
            }
            var adjKeys = new int[adj.Count]; var adjVals = new List<int>[adj.Count];
            { var idx = 0; foreach (var kv in adj) { adjKeys[idx] = kv.Key; adjVals[idx] = kv.Value; idx++; } }
            var maybeOrphan = new bool[adjKeys.Length];
            System.Threading.Tasks.Parallel.For(0, adjKeys.Length, i =>
            {
                if (adjVals[i].Count < 2) return;
                var p = poles[adjKeys[i]];
                var close = FindNearestPavedRoad(p.X, p.Z, 24f);
                maybeOrphan[i] = (close == null || close.Value.Dist - close.Value.HalfWidth > 4.5f);
            });
            var active = new HashSet<int>(); for (var i = 0; i < adjKeys.Length; i++) if (maybeOrphan[i]) active.Add(adjKeys[i]);
            var nextActive = new HashSet<int>(); int snapped = 0;
            for (var pass = 0; pass < 4 && active.Count > 0; pass++)
            {
                nextActive.Clear(); int passHits = 0;
                for (var i = 0; i < adjKeys.Length; i++)
                {
                    var k = adjKeys[i]; if (!active.Contains(k)) continue;
                    if (TrySnapOrphanPole(poles, k, adjVals[i])) { passHits++; nextActive.Add(k); foreach (var nb in adjVals[i]) { active.Add(nb); nextActive.Add(nb); } }
                }
                snapped += passHits; if (passHits == 0) break;
                (active, nextActive) = (nextActive, active);
            }
            if (snapped > 0) GD.Print($"[POWER_SNAP] snappedOrphanPoles={snapped}");
        }
    }
}
'@.Replace("`r`n", "`n")
    $tmplTail = "            return Resolve(name);`n        }`n    }`n}"
    if (-not $tmplNorm.Contains($tmplTail)) {
        throw "Unexpected template tail in $tmplFull (cannot inject EXP-062/073/075 street helpers)"
    }
    $partialCs = ($tmplNorm.Replace($tmplTail, $wildcardHelper.TrimEnd("`n"))).Replace("`n", "`r`n")
    if (-not (Test-Path -LiteralPath $partialFull) -or [System.IO.File]::ReadAllText($partialFull) -ne $partialCs) {
        [System.IO.File]::WriteAllText($partialFull, $partialCs, $utf8NoBom)
        [void]$changed.Add($partialRel)
    }

    $norm = ([System.IO.File]::ReadAllText($dresserFull)).Replace("`r`n", "`n")
    $orig = $norm
    $hasYardTrees = $norm.Contains("            AddResidentialYardTrees();")
    $oldBlock = @(
        '            var t0 = Time.GetTicksMsec();',
        '            _fields = new GodotStreetscapeFields(scene, data.Buildings, worldMax.X, worldMax.Y);',
        '            var t1 = Time.GetTicksMsec();',
        '            _ground = scene.Terrain;',
        '            _scene = scene;',
        '            _focus = focus;',
        '            _carparkRect = PlanCommercialCarpark();',
        '            LoadAll(placementsDir);',
        '            RenderCommercialCarpark();',
        '            RenderShopfronts();'
    ) -join "`n"
    $yardMissLines = if ($hasYardTrees) { "`n                var ty0 = Time.GetTicksMsec(); AddResidentialYardTrees(); scYardsMs = (long)(Time.GetTicksMsec() - ty0);" } else { "" }
    $newBlock = @(
        '            _ground = scene.Terrain;',
        '            _scene = scene;',
        '            _focus = focus;',
        '            _carparkRect = PlanCommercialCarpark();',
        '            var t0 = Time.GetTicksMsec();',
        '            var scCacheDir = GodotStreetscapeDiskCache.ResolveCacheDirectory();',
        '            var scBaseFp = GodotStreetscapeDiskCache.ComputeFingerprint(placementsDir, vehiclesDir, scene, worldMax, _carparkRect, out var scFpSum);',
        '            var scFp = CombineWildcardStreetFingerprint(scBaseFp, out var scWildcardSrc);',
        '            scFpSum = $"{scFpSum} wsrc={scWildcardSrc}";',
        '            var t1 = t0; var scProf = ""; long scYardsMs = 0, scSaveMs = 0; bool scHit = true;',
        '            if (!TryRestoreFromDiskCache(scCacheDir, scFp, out _))',
        '            {',
        '                scHit = false;',
        '                _fields = (GodotStreetscapeFields)GodotStreetscapeFastCache.BuildOrRestoreFields(typeof(GodotStreetscapeFields), scene, data.Buildings, worldMax.X, worldMax.Y, out _, out _) ?? new GodotStreetscapeFields(scene, data.Buildings, worldMax.X, worldMax.Y);',
        '                t1 = Time.GetTicksMsec();',
        ("                LoadAllFast(placementsDir, out scProf);" + $yardMissLines),
        '                var ts0 = Time.GetTicksMsec(); SaveToDiskCache(scCacheDir, scFp, scFpSum); scSaveMs = (long)(Time.GetTicksMsec() - ts0);',
        '            }',
        '            var tc0 = Time.GetTicksMsec(); RenderCommercialCarpark(); var tc1 = Time.GetTicksMsec(); RenderShopfronts(); var tc2 = Time.GetTicksMsec();'
    ) -join "`n"

    if ($norm -notmatch 'TryRestoreFromDiskCache' -and $norm.Contains($oldBlock)) {
        if ($hasYardTrees) { $norm = $norm.Replace("            RenderShopfronts();`n            AddResidentialYardTrees();", "            RenderShopfronts();") }
        $norm = $norm.Replace($oldBlock, $newBlock)
        $sortOld = '            foreach (var cell in _cells.Values) cell.Props.Sort((a, b) => a.Proto.CompareTo(b.Proto));'
        $sortNew = $sortOld + "`n" + '            var tc3 = Time.GetTicksMsec(); GD.Print($"[STREET_PROFILE] hit={scHit} fieldsMs={t1 - t0} {scProf}yardsMs={scYardsMs} saveMs={scSaveMs} carparkMs={tc1 - tc0} shopfrontsMs={tc2 - tc1} sortMs={tc3 - tc2} totalMs={tc3 - t0}");'
        if ($norm.Contains($sortOld)) { $norm = $norm.Replace($sortOld, $sortNew) }
    }
    $wildcardStreetHashPatched = ($norm -match 'CombineWildcardStreetFingerprint') -and ($partialCs -match 'GodotStreetscapeDresser\*\.cs')
    $scopedStreetHashPatched = $wildcardStreetHashPatched -and ($partialCs -match 'ZSTR1-SCOPED-v3') -and ($partialCs -match 'IsExcludedFromStreetCache')
    $streetFastMissPatched = ($norm -match 'GodotStreetscapeFastCache\.BuildOrRestoreFields') -and ($norm -match 'LoadAllFast') -and ($norm -match '\[STREET_PROFILE\]') -and ($partialCs -match 'SnapOrphanSwitchbackPolesFast')
    if ($norm -ne $orig) {
        [System.IO.File]::WriteAllText($dresserFull, $norm.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($dresserRel)
    }
}

if ($changed.Count -gt 0 -and -not $NoCommit) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        foreach ($rel in $changed) { $null = & git -C $WorktreeDir add -- $rel 2>&1 }
        $null = & git -C $WorktreeDir commit -m 'chore(godot-qa): EXP-038/062/073/075 ZSTR1 scoped street cache + fast-miss ZSF1/ZPL1/powerlines + profiler' 2>&1
    } finally { $ErrorActionPreference = $prevEap }
}

[ordered]@{
    ok = $true; worktree = $WorktreeDir; patchedCount = $changed.Count; patchedFiles = @($changed.ToArray())
    wildcardStreetHashPatched = $wildcardStreetHashPatched; scopedStreetHashPatched = $scopedStreetHashPatched
    streetFastMissPatched = $streetFastMissPatched
} | ConvertTo-Json -Compress
