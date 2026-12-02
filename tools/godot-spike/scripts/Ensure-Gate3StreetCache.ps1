<#
.SYNOPSIS
  Idempotent Gate 3 integrated-branch ZSTR1 Streetscape Binary Disk Cache + EXP-075/076 Fast-Miss patcher
  (EXP-038 / EXP-062 / EXP-073 / EXP-075 / EXP-076). Applied ONLY on godot/integrated-gate3 right after Track A merge:
    1. Installs GodotStreetscapeDresser.DiskCache.cs with EXP-073 scoped SHA256 hash (ZSTR1-SCOPED-v3),
       EXP-075 LoadAllFast / AddPowerLinesFast / SnapOrphanSwitchbackPolesFast, and EXP-076 parallel wild
       vegetation (AddWildVegetationFast), parallel spatial-striped fences + dilated driveway filter (AddFencesFast),
       parallel SaveToDiskCache struct packing, and parallel cell.Props.Sort.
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
$streetParallelVegFencePatched = $false

if ((Test-Path -LiteralPath $dresserFull) -and (Test-Path -LiteralPath $tmplFull)) {
    $tmplNorm = ([System.IO.File]::ReadAllText($tmplFull)).Replace("`r`n", "`n")
    # EXP-076: Parallelize SaveToDiskCache cell struct packing across 1,702 cells
    $oldSaveLoop = @(
        '            var cells = new List<StreetCacheCell>(_cells.Count);',
        '            foreach (var kv in _cells)',
        '            {',
        '                var c = kv.Value;',
        '                var props = new StreetCacheProp[c.Props.Count];',
        '                for (var i = 0; i < c.Props.Count; i++)',
        '                {',
        '                    var p = c.Props[i];',
        '                    props[i] = new StreetCacheProp { Proto = p.Proto, X = p.X, Y = p.Y, Z = p.Z, Yaw = p.Yaw, Sx = p.Sx, Sy = p.Sy, Sz = p.Sz };',
        '                }',
        '                var panels = new StreetCachePanel[c.Panels.Count];',
        '                for (var i = 0; i < c.Panels.Count; i++)',
        '                {',
        '                    var pn = c.Panels[i];',
        '                    panels[i] = new StreetCachePanel { Style = pn.Style, Ax = pn.A.X, Ay = pn.A.Y, Az = pn.A.Z, Bx = pn.B.X, By = pn.B.Y, Bz = pn.B.Z };',
        '                }',
        '                var wf = new float[c.WirePoints.Count * 3];',
        '                for (var i = 0; i < c.WirePoints.Count; i++)',
        '                {',
        '                    var w = c.WirePoints[i];',
        '                    wf[i * 3] = w.X; wf[i * 3 + 1] = w.Y; wf[i * 3 + 2] = w.Z;',
        '                }',
        '                cells.Add(new StreetCacheCell { Key = kv.Key, Props = props, Panels = panels, WireFloats = wf });',
        '            }',
        '',
        '            var snap = new StreetCacheSnapshot',
        '            {',
        '                FenceStyleNames = fenceNames, ProtoNames = protoNames,',
        '                LampHeads = LampHeads.ToArray(), Cells = cells.ToArray(), TotalProps = PropCount,',
        '            };'
    ) -join "`n"
    $newSaveLoop = @(
        '            var kvs = new KeyValuePair<long, Cell>[_cells.Count]; int kvIdx = 0; foreach (var kv in _cells) kvs[kvIdx++] = kv;',
        '            var cellsArr = new StreetCacheCell[kvs.Length];',
        '            System.Threading.Tasks.Parallel.For(0, kvs.Length, ci => {',
        '                var c = kvs[ci].Value;',
        '                var props = new StreetCacheProp[c.Props.Count];',
        '                for (var i = 0; i < c.Props.Count; i++) { var p = c.Props[i]; props[i] = new StreetCacheProp { Proto = p.Proto, X = p.X, Y = p.Y, Z = p.Z, Yaw = p.Yaw, Sx = p.Sx, Sy = p.Sy, Sz = p.Sz }; }',
        '                var panels = new StreetCachePanel[c.Panels.Count];',
        '                for (var i = 0; i < c.Panels.Count; i++) { var pn = c.Panels[i]; panels[i] = new StreetCachePanel { Style = pn.Style, Ax = pn.A.X, Ay = pn.A.Y, Az = pn.A.Z, Bx = pn.B.X, By = pn.B.Y, Bz = pn.B.Z }; }',
        '                var wf = new float[c.WirePoints.Count * 3];',
        '                for (var i = 0; i < c.WirePoints.Count; i++) { var w = c.WirePoints[i]; wf[i * 3] = w.X; wf[i * 3 + 1] = w.Y; wf[i * 3 + 2] = w.Z; }',
        '                cellsArr[ci] = new StreetCacheCell { Key = kvs[ci].Key, Props = props, Panels = panels, WireFloats = wf };',
        '            });',
        '            var snap = new StreetCacheSnapshot { FenceStyleNames = fenceNames, ProtoNames = protoNames, LampHeads = LampHeads.ToArray(), Cells = cellsArr, TotalProps = PropCount };'
    ) -join "`n"
    if ($tmplNorm.Contains($oldSaveLoop)) { $tmplNorm = $tmplNorm.Replace($oldSaveLoop, $newSaveLoop) }

    $wildcardHelper = @'
            return Resolve(name);
        }

        // EXP-062/073: Scoped SHA256 content-hash over ONLY true streetscape dependencies via
        // ProjectSettings.GlobalizePath("res://scripts/World"): GodotStreetscapeDresser*.cs (excl. DiskCache.cs),
        // GodotStreetscapeFields.cs, ResidentialPodiumGrader.cs, BuildingKitAssigner.cs & BuildingKitMatcher*.cs.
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
            if (string.IsNullOrEmpty(worldDir) || !Directory.Exists(worldDir)) return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            var files = Directory.GetFiles(worldDir, "GodotStreetscapeDresser*.cs", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var path in files) { if (IsExcludedFromStreetCache(Path.GetFileName(path))) continue; AppendNormalizedFileHash(sha, path); wildcardCount++; }
            string[] extraDeps = { "GodotStreetscapeFields.cs", "ResidentialPodiumGrader.cs", "BuildingKitAssigner.cs", "BuildingKitMatcher.cs", "BuildingKitMatcher.Tables.cs" };
            foreach (var dep in extraDeps) { var p = Path.Combine(worldDir, dep); if (!File.Exists(p)) continue; AppendNormalizedFileHash(sha, p); wildcardCount++; }
            return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }

        private static void AppendNormalizedFileHash(System.Security.Cryptography.IncrementalHash sha, string path)
        {
            var name = Path.GetFileName(path); var normalized = File.ReadAllText(path).Replace("\r\n", "\n");
            var bytes = System.Text.Encoding.UTF8.GetBytes(normalized);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"street-src:{name}:{bytes.Length}\n")); sha.AppendData(bytes); sha.AppendData(System.Text.Encoding.UTF8.GetBytes("\n"));
        }

        // EXP-075/076: Fast-miss streetscape loader (ZPL1 cache + parallel powerlines + parallel wild veg + parallel striped fences).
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
            AddFencesFast(groups["placements-fences.json"]);
            var fencesMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var pat in new[] { "placements-city-trees.json", "placements-city-garden-*.json", "placements-parks.json" })
                foreach (var f in Seat(MaterializeGroup(groups[pat]))) { AddVegetation(f.Items, residential: true); AddHedges(f.Lines); }
            AddWildVegetationFast(groups["placements-wilderness-nature-*.json"]);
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

        private void AddWildVegetationFast(CachedPlacementGroup wg)
        {
            if (wg == null || wg.FileItems.Length == 0) return;
            EnsureWildPineProto(); EnsureWildBroadleafProto();
            var pool = wg.Pool; var protoByPool = new int[pool.Length]; Array.Fill(protoByPool, -2);
            for (var fi = 0; fi < wg.FileItems.Length; fi++) foreach (var it in wg.FileItems[fi]) if (protoByPool[it.PrefabId] == -2) protoByPool[it.PrefabId] = Resolve(pool[it.PrefabId]);
            var baseH = new float[_protos.Count]; var isTree = new bool[_protos.Count];
            for (var i = 0; i < _protos.Count; i++) { baseH[i] = _protos[i].BaseH; isTree[i] = _protos[i].IsTree; }
            int nf = wg.FileItems.Length;
            var perFileProps = new List<Prop>[nf]; var perFileSkips = new Dictionary<string, int>[nf];
            System.Threading.Tasks.Parallel.For(0, nf, fi => {
                var items = wg.FileItems[fi]; var outP = new List<Prop>(items.Length); var sk = new Dictionary<string, int>(8);
                void Sk(string w) { sk.TryGetValue(w, out var n); sk[w] = n + 1; }
                void EmitW(float jx, float jz, int proto, bool roadside) {
                    float sy = (roadside ? 0.85f : 0.62f) + Hash2(jx * 0.5f, jz * 0.5f) * (roadside ? 0.50f : 1.03f);
                    float sx = 0.72f + Hash2(jx * 0.9f + 1f, jz * 0.3f) * 0.63f, sz = 0.72f + Hash2(jx * 0.4f, jz * 0.8f + 3f) * 0.63f;
                    if (sy * baseH[proto] > OpenZoneMaxH) { float k = OpenZoneMaxH / (sy * baseH[proto]); sx *= k; sy *= k; sz *= k; }
                    outP.Add(new Prop { Proto = proto, X = jx, Y = _ground.Sample(jx, jz), Z = jz, Yaw = Hash2(jx * 1.1f, jz * 1.7f) * (2f * MathF.PI), Sx = sx, Sy = sy, Sz = sz });
                }
                for (var idx = 0; idx < items.Length; idx++) {
                    var it = items[idx]; float gy = _ground.Sample(it.X, it.Z);
                    if (MathF.Abs(gy - it.Y) > 1f) Sk(gy < it.Y ? "seat-was-floating" : "seat-was-sunk");
                    int proto = protoByPool[it.PrefabId]; if (proto < 0) { Sk(pool[it.PrefabId]); continue; }
                    if (!isTree[proto]) { outP.Add(new Prop { Proto = proto, X = it.X, Y = gy, Z = it.Z, Yaw = it.Yaw * Deg, Sx = it.Sx, Sy = it.Sy, Sz = it.Sz }); continue; }
                    bool open = _fields.RoadEdgeDist(it.X, it.Z) >= RoadSatM; float jx, jz;
                    if (open) { if (!OpenHillSeat(it.X, it.Z, out jx, out jz)) { Sk("wild-jitter-road"); continue; } }
                    else if (_fields.NearestLowBuildingH(it.X, it.Z, 40f, 12f) < 0) {
                        if (!FeatheredKeep(WarpedClearingMask(it.X, it.Z), it.X * 2.9f + 5.1f, it.Z * 3.7f - 2.4f)) { Sk("wild-clearing-road"); continue; }
                        jx = it.X + (Hash2(it.X * 1.7f, it.Z * 0.9f) - 0.5f) * 24f; jz = it.Z + (Hash2(it.Z * 1.3f, it.X * 2.1f) - 0.5f) * 24f;
                    } else RoadsideJitter(it.X, it.Z, out jx, out jz);
                    if (!SeatClear(ref jx, ref jz, it.X, it.Z)) { Sk("wild-jitter-blocked"); continue; }
                    bool openS = _fields.RoadEdgeDist(jx, jz) >= RoadSatM; float mask = WarpedClearingMask(jx, jz);
                    if (openS && !FeatheredKeep(mask, jx * 3.1f - 4.2f, jz * 2.6f + 7.7f)) { Sk("wild-clearing"); continue; }
                    EmitW(jx, jz, WildSpeciesProto(jx, jz, proto), !openS);
                    if (openS && mask > 0.52f) {
                        int n = 3 + (int)(Hash2(jx * 3.3f, jz * 2.7f) * 3f);
                        for (var c = 0; c < n; c++) {
                            float ang = Hash2(jx * (1.3f + c), jz * (2.1f - c)) * (2f * MathF.PI), rad = 12f + Hash2(jz * (0.9f + c), jx * (1.7f + c)) * 22f;
                            float gx = jx + MathF.Cos(ang) * rad, gz = jz + MathF.Sin(ang) * rad; if (!Clear(gx, gz)) continue;
                            int cp = GroveSpecies(gx, gz, proto); float h = 0.60f + Hash2(gx * 0.5f, gz * 0.5f) * 1.00f, w = 0.75f + Hash2(gx * 0.8f, gz * 0.6f) * 0.55f;
                            if (h * baseH[cp] > OpenZoneMaxH) { float k = OpenZoneMaxH / (h * baseH[cp]); w *= k; h *= k; }
                            outP.Add(new Prop { Proto = cp, X = gx, Y = _ground.Sample(gx, gz), Z = gz, Yaw = Hash2(gx, gz) * (2f * MathF.PI), Sx = w, Sy = h, Sz = w });
                        }
                    }
                }
                perFileProps[fi] = outP; perFileSkips[fi] = sk;
            });
            long lastKey = long.MinValue; Cell lastCell = null;
            for (var fi = 0; fi < nf; fi++) {
                foreach (var kv in perFileSkips[fi]) { _skipped.TryGetValue(kv.Key, out var n); _skipped[kv.Key] = n + kv.Value; }
                var list = perFileProps[fi];
                for (var i = 0; i < list.Count; i++) {
                    var pr = list[i]; var key = ((long)(int)MathF.Floor(pr.X / CellM) << 32) | (uint)(int)MathF.Floor(pr.Z / CellM);
                    if (key != lastKey) { lastKey = key; if (!_cells.TryGetValue(key, out lastCell)) _cells[key] = lastCell = new Cell(); }
                    lastCell.Props.Add(pr); PropCount++;
                }
            }
        }

        private void AddFencesFast(CachedPlacementGroup fg)
        {
            if (fg == null || fg.FileLines.Length == 0) return;
            var lines = fg.FileLines[0]; var pool = fg.Pool;
            var styleByPool = new int[pool.Length]; Array.Fill(styleByPool, -2);
            for (var i = 0; i < lines.Length; i++) if (styleByPool[lines[i].PrefabId] == -2) styleByPool[lines[i].PrefabId] = FenceStyle(pool[lines[i].PrefabId]);
            var capProto = FencePostCapProto();
            var driveHit = new HashSet<long>(_driveways.Count * 9);
            foreach (var kv in _driveways) { int cx = (int)(kv.Key >> 32), cz = (int)(uint)kv.Key; for (var ox = -1; ox <= 1; ox++) for (var oz = -1; oz <= 1; oz++) driveHit.Add(((long)(cx + ox) << 32) | (uint)(cz + oz)); }
            var stripeMap = new Dictionary<int, List<int>>(64); var boundary = new List<int>(512);
            for (var ri = 0; ri < lines.Length; ri++) {
                var pts = lines[ri].Points; if (pts.Length < 2) { boundary.Add(ri); continue; }
                float mnX = pts[0].X, mxX = pts[0].X; for (var k = 1; k < pts.Length; k++) { if (pts[k].X < mnX) mnX = pts[k].X; if (pts[k].X > mxX) mxX = pts[k].X; }
                int s0 = (int)MathF.Floor((mnX - 1f) / CellM), s1 = (int)MathF.Floor((mxX + 1f) / CellM);
                if (s0 != s1) boundary.Add(ri); else { if (!stripeMap.TryGetValue(s0, out var bl)) stripeMap[s0] = bl = new List<int>(256); bl.Add(ri); }
            }
            var stripeLists = new List<int>[stripeMap.Count]; int smi = 0; foreach (var bl in stripeMap.Values) stripeLists[smi++] = bl;
            var sProps = new List<Prop>[stripeLists.Length]; var sPanels = new List<(float Mx, float Mz, Panel Pn)>[stripeLists.Length]; var sSkips = new Dictionary<string, int>[stripeLists.Length];
            var styleH = new float[_fenceStyles.Count]; var stylePost = new int[_fenceStyles.Count];
            for (var i = 0; i < _fenceStyles.Count; i++) { styleH[i] = _fenceStyles[i].H; stylePost[i] = _fenceStyles[i].Post; }
            System.Threading.Tasks.Parallel.For(0, stripeLists.Length, si => {
                var runIds = stripeLists[si]; var cGrid = new Dictionary<long, List<Vector3>>(256);
                var outP = new List<Prop>(runIds.Count * 16); var outPn = new List<(float, float, Panel)>(runIds.Count * 8); var sk = new Dictionary<string, int>(10);
                void Sk(string w) { sk.TryGetValue(w, out var n); sk[w] = n + 1; }
                void AddPost(int st, Vector3 gp, float pLY, float cLY, bool pier) {
                    float ml = MathF.Max(pLY, cLY), tb = ml > -1e8f ? MathF.Max(gp.Y, ml) : gp.Y, bot = gp.Y - 0.45f, top = tb + styleH[st] + 0.10f;
                    float pw = pier ? 0.30f : 0.22f, cw = pier ? 0.34f : 0.26f;
                    outP.Add(new Prop { Proto = stylePost[st], X = gp.X, Y = (bot + top) * 0.5f, Z = gp.Z, Sx = pw, Sy = top - bot, Sz = pw });
                    outP.Add(new Prop { Proto = capProto, X = gp.X, Y = top + 0.035f, Z = gp.Z, Sx = cw, Sy = 0.07f, Sz = cw });
                    var ck = GridKey(gp.X, gp.Z, 2f); if (!cGrid.TryGetValue(ck, out var cl)) cGrid[ck] = cl = new List<Vector3>(2); if (cl.Count < 4) cl.Add(gp);
                }
                for (var r = 0; r < runIds.Count; r++) {
                    var run = lines[runIds[r]]; var pts = run.Points;
                    var seated = new Vector3[pts.Length];
                    for (var k = 0; k < pts.Length; k++) { var pt = pts[k]; float gy = _ground.Sample(pt.X, pt.Z); if (MathF.Abs(gy - pt.Y) > 1f) Sk(gy < pt.Y ? "seat-was-floating" : "seat-was-sunk"); seated[k] = new Vector3(pt.X, gy, pt.Z); }
                    int st = styleByPool[run.PrefabId]; if (st < 0) { Sk(pool[run.PrefabId]); continue; }
                    float piece = MathF.Max(0.8f, run.Piece);
                    if (seated.Length == 2 && new Vector2(seated[1].X - seated[0].X, seated[1].Z - seated[0].Z).Length() < MathF.Max(2.35f, piece * 0.62f)) { Sk("fence-stub"); continue; }
                    bool lastKept = false; Vector3 lastB = Vector3.Zero; float lastLY = float.MinValue;
                    for (var i = 1; i < seated.Length; i++) {
                        Vector3 a = SnapFenceCorner(seated[i - 1], cGrid), b = SnapFenceCorner(seated[i], cGrid);
                        float len = new Vector2(b.X - a.X, b.Z - a.Z).Length();
                        if (len < 1f) { if (lastKept) { AddPost(st, lastB, lastLY, lastLY, true); lastKept = false; lastLY = float.MinValue; } continue; }
                        int n = Math.Max(1, (int)MathF.Round(len / MathF.Max(1f, piece))); if (len / n < 1f) n = Math.Max(1, (int)MathF.Floor(len));
                        float pLen = len / n, dx = (b.X - a.X) / len, dz = (b.Z - a.Z) / len, ins = MathF.Min(0.13f, pLen * 0.18f);
                        for (var k = 0; k < n; k++) {
                            var pa = a.Lerp(b, (float)k / n); var pb = a.Lerp(b, (float)(k + 1) / n);
                            float ga = _ground.Sample(pa.X, pa.Z), gb = _ground.Sample(pb.X, pb.Z);
                            Vector3 gaP = new(pa.X, ga, pa.Z), gbP = new(pb.X, gb, pb.Z);
                            float dy = MathF.Abs(gb - ga), mx = (pa.X + pb.X) * 0.5f, mz = (pa.Z + pb.Z) * 0.5f;
                            bool keep = true;
                            if (pLen < 0.85f) { Sk("fence-sliver"); keep = false; }
                            else if (dy > FenceMaxDy || dy > FenceMaxSlope * pLen) { Sk("fence-slope"); keep = false; }
                            else if (_fields.RoadEdgeDist(mx, mz) < FenceRoadPadM) { Sk("fence-road"); keep = false; }
                            else if (driveHit.Contains(GridKey(mx, mz, DriveCellM)) && InDriveway(mx, mz)) { Sk("fence-driveway"); keep = false; }
                            else if (_fields.InsideBuilding(mx, mz, 0.25f)) { Sk("fence-building"); keep = false; }
                            if (!keep && lastKept) { AddPost(st, lastB, lastLY, lastLY, true); lastLY = float.MinValue; }
                            if (keep) {
                                float ly = MathF.Min(ga, gb); AddPost(st, gaP, lastKept ? lastLY : ly, ly, !lastKept || (k == 0 && i > 1)); Sk("kept-fence-panel");
                                outPn.Add((mx, mz, new Panel { Style = st, A = new Vector3(pa.X + dx * ins, ly, pa.Z + dz * ins), B = new Vector3(pb.X - dx * ins, ly, pb.Z - dz * ins) })); lastLY = ly;
                            }
                            lastKept = keep; lastB = gbP;
                        }
                    }
                    if (lastKept) AddPost(st, lastB, lastLY, lastLY, true);
                }
                sProps[si] = outP; sPanels[si] = outPn; sSkips[si] = sk;
            });
            long lastKey = long.MinValue; Cell lastCell = null;
            for (var si = 0; si < stripeLists.Length; si++) {
                foreach (var kv in sSkips[si]) { _skipped.TryGetValue(kv.Key, out var n); _skipped[kv.Key] = n + kv.Value; }
                var pl = sProps[si]; for (var i = 0; i < pl.Count; i++) { var pr = pl[i]; var key = ((long)(int)MathF.Floor(pr.X / CellM) << 32) | (uint)(int)MathF.Floor(pr.Z / CellM); if (key != lastKey) { lastKey = key; if (!_cells.TryGetValue(key, out lastCell)) _cells[key] = lastCell = new Cell(); } lastCell.Props.Add(pr); PropCount++; }
                var pnl = sPanels[si]; for (var i = 0; i < pnl.Count; i++) { var p = pnl[i]; var key = ((long)(int)MathF.Floor(p.Mx / CellM) << 32) | (uint)(int)MathF.Floor(p.Mz / CellM); if (key != lastKey) { lastKey = key; if (!_cells.TryGetValue(key, out lastCell)) _cells[key] = lastCell = new Cell(); } lastCell.Panels.Add(p.Pn); }
            }
            if (boundary.Count > 0) {
                var bFile = new RawFile(); bFile.Lines.Capacity = boundary.Count;
                foreach (var ri in boundary) { var ln = lines[ri]; var ptsCopy = (Vector3[])ln.Points.Clone(); bFile.Lines.Add(new RawLine { Prefab = pool[ln.PrefabId], Piece = ln.Piece, Points = ptsCopy }); }
                AddFences(Seat(new[] { bFile })[0].Lines);
            }
        }

        private void AddPowerLinesFast(RawFile f)
        {
            var poles = new List<RawItem>(f.Items.Count);
            foreach (var it in f.Items) if (IsInCarparkOverheadClearance(it.X, it.Z)) Skip("carpark-underground-pole"); else if (Resolve(it.Prefab) >= 0) poles.Add(it); else Skip(it.Prefab);
            var snapGrid = new Dictionary<long, List<int>>(); for (var i = 0; i < poles.Count; i++) GridAdd(snapGrid, poles[i].X, poles[i].Z, PoleSnapM, i);
            var ends = new int[f.Lines.Count * 2]; var degree = new int[poles.Count];
            for (var w = 0; w < f.Lines.Count; w++) SnapWire(f.Lines[w], poles, snapGrid, ends, degree, w);
            var alias = DedupePoles(poles, degree); var polesArr = poles.ToArray();
            System.Threading.Tasks.Parallel.For(0, polesArr.Length, i => { if (alias[i] != i || _fields.RoadEdgeDist(polesArr[i].X, polesArr[i].Z) >= 3.0f) return; polesArr[i] = PushPoleOffRoad(polesArr[i]); });
            for (var i = 0; i < polesArr.Length; i++) poles[i] = polesArr[i];
            SnapOrphanSwitchbackPolesFast(poles, alias, ends);
            for (var i = 0; i < poles.Count; i++) if (alias[i] == i) AddProp(Resolve(poles[i].Prefab), poles[i].X, _ground.Sample(poles[i].X, poles[i].Z), poles[i].Z, poles[i].Yaw * Deg, poles[i].Sx, poles[i].Sy, poles[i].Sz);
            var spans = new HashSet<long>(); for (var w = 0; w < f.Lines.Count; w++) AddSpan(f.Lines[w], poles, alias, ends[w * 2], ends[w * 2 + 1], spans);
        }

        private void SnapOrphanSwitchbackPolesFast(List<RawItem> poles, int[] alias, int[] ends)
        {
            var adj = new Dictionary<int, List<int>>();
            for (var w = 0; w + 1 < ends.Length; w += 2) {
                if (ends[w] < 0 || ends[w + 1] < 0) continue; int ka = alias[ends[w]], kb = alias[ends[w + 1]]; if (ka == kb) continue;
                if (!adj.TryGetValue(ka, out var la)) adj[ka] = la = new List<int>(3); if (!la.Contains(kb)) la.Add(kb);
                if (!adj.TryGetValue(kb, out var lb)) adj[kb] = lb = new List<int>(3); if (!lb.Contains(ka)) lb.Add(ka);
            }
            var adjKeys = new int[adj.Count]; var adjVals = new List<int>[adj.Count]; { var idx = 0; foreach (var kv in adj) { adjKeys[idx] = kv.Key; adjVals[idx] = kv.Value; idx++; } }
            var maybeOrphan = new bool[adjKeys.Length];
            System.Threading.Tasks.Parallel.For(0, adjKeys.Length, i => { if (adjVals[i].Count < 2) return; var p = poles[adjKeys[i]]; var close = FindNearestPavedRoad(p.X, p.Z, 24f); maybeOrphan[i] = (close == null || close.Value.Dist - close.Value.HalfWidth > 4.5f); });
            var active = new HashSet<int>(); for (var i = 0; i < adjKeys.Length; i++) if (maybeOrphan[i]) active.Add(adjKeys[i]);
            var nextActive = new HashSet<int>(); int snapped = 0;
            for (var pass = 0; pass < 4 && active.Count > 0; pass++) {
                nextActive.Clear(); int passHits = 0;
                for (var i = 0; i < adjKeys.Length; i++) { var k = adjKeys[i]; if (!active.Contains(k)) continue; if (TrySnapOrphanPole(poles, k, adjVals[i])) { passHits++; nextActive.Add(k); foreach (var nb in adjVals[i]) { active.Add(nb); nextActive.Add(nb); } } }
                snapped += passHits; if (passHits == 0) break; (active, nextActive) = (nextActive, active);
            }
            if (snapped > 0) GD.Print($"[POWER_SNAP] snappedOrphanPoles={snapped}");
        }
    }
}
'@.Replace("`r`n", "`n")
    $tmplTail = "            return Resolve(name);`n        }`n    }`n}"
    if (-not $tmplNorm.Contains($tmplTail)) {
        throw "Unexpected template tail in $tmplFull (cannot inject EXP-062/073/075/076 street helpers)"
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
        '            var tFp = Time.GetTicksMsec(); var t1 = tFp; var scProf = ""; long scYardsMs = 0, scSaveMs = 0; bool scHit = true;',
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
        $sortNew = '            System.Threading.Tasks.Parallel.ForEach(_cells.Values, cell => cell.Props.Sort((a, b) => a.Proto.CompareTo(b.Proto)));' + "`n" + '            var tc3 = Time.GetTicksMsec(); GD.Print($"[STREET_PROFILE] hit={scHit} fpMs={tFp - t0} fieldsMs={t1 - tFp} {scProf}yardsMs={scYardsMs} saveMs={scSaveMs} carparkMs={tc1 - tc0} shopfrontsMs={tc2 - tc1} sortMs={tc3 - tc2} totalMs={tc3 - t0}");'
        if ($norm.Contains($sortOld)) { $norm = $norm.Replace($sortOld, $sortNew) }
    }
    $wildcardStreetHashPatched = ($norm -match 'CombineWildcardStreetFingerprint') -and ($partialCs -match 'GodotStreetscapeDresser\*\.cs')
    $scopedStreetHashPatched = $wildcardStreetHashPatched -and ($partialCs -match 'ZSTR1-SCOPED-v3') -and ($partialCs -match 'IsExcludedFromStreetCache')
    $streetFastMissPatched = ($norm -match 'GodotStreetscapeFastCache\.BuildOrRestoreFields') -and ($norm -match 'LoadAllFast') -and ($norm -match '\[STREET_PROFILE\]') -and ($partialCs -match 'SnapOrphanSwitchbackPolesFast')
    $streetParallelVegFencePatched = $streetFastMissPatched -and ($partialCs -match 'AddWildVegetationFast') -and ($partialCs -match 'AddFencesFast') -and ($norm -match 'Parallel\.ForEach\(_cells\.Values')
    if ($norm -ne $orig) {
        [System.IO.File]::WriteAllText($dresserFull, $norm.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($dresserRel)
    }
}

if ($changed.Count -gt 0 -and -not $NoCommit) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        foreach ($rel in $changed) { $null = & git -C $WorktreeDir add -- $rel 2>&1 }
        $null = & git -C $WorktreeDir commit -m 'chore(godot-qa): EXP-038/062/073/075/076 ZSTR1 street cache + parallel veg/fences/power/sort + profiler' 2>&1
    } finally { $ErrorActionPreference = $prevEap }
}

[ordered]@{
    ok = $true; worktree = $WorktreeDir; patchedCount = $changed.Count; patchedFiles = @($changed.ToArray())
    wildcardStreetHashPatched = $wildcardStreetHashPatched; scopedStreetHashPatched = $scopedStreetHashPatched
    streetFastMissPatched = $streetFastMissPatched; streetParallelVegFencePatched = $streetParallelVegFencePatched
} | ConvertTo-Json -Compress
