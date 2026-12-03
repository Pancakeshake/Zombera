// GodotStreetscapeDresser.DiskCache.cs — Auto-generated on integrated Gate 3 branch (EXP-038).
// Bridges GodotStreetscapeDresser cells/protos/fence-styles/lamps with ZSTR1 binary cache.
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private bool TryRestoreFromDiskCache(string cacheDir, string fp, out long hitMs)
        {
            hitMs = 0;
            if (!GodotStreetscapeDiskCache.TryLoad(cacheDir, fp, out var snap, out hitMs)) return false;
            foreach (var fName in snap.FenceStyleNames) FenceStyle(fName);

            var remap = new int[snap.ProtoNames.Length];
            for (var i = 0; i < snap.ProtoNames.Length; i++)
            {
                remap[i] = ResolveCachedProto(snap.ProtoNames[i]);
                if (remap[i] < 0)
                {
                    _cells.Clear(); LampHeads.Clear(); PropCount = 0;
                    _fenceStyles.Clear(); _protos.Clear(); _protoByKey.Clear(); _foliage.Clear();
                    _fencePostCap = _wildPineProto = _wildBroadleafProto = _slenderEucalyptProto = -1;
                    return false;
                }
            }

            foreach (var sc in snap.Cells)
            {
                var cell = new Cell();
                cell.Props.Capacity = sc.Props.Length;
                for (var i = 0; i < sc.Props.Length; i++)
                {
                    var p = sc.Props[i];
                    cell.Props.Add(new Prop { Proto = remap[p.Proto], X = p.X, Y = p.Y, Z = p.Z, Yaw = p.Yaw, Sx = p.Sx, Sy = p.Sy, Sz = p.Sz });
                }
                cell.Panels.Capacity = sc.Panels.Length;
                for (var i = 0; i < sc.Panels.Length; i++)
                {
                    var pn = sc.Panels[i];
                    cell.Panels.Add(new Panel { Style = pn.Style, A = new Vector3(pn.Ax, pn.Ay, pn.Az), B = new Vector3(pn.Bx, pn.By, pn.Bz) });
                }
                cell.WirePoints.Capacity = sc.WireFloats.Length / 3;
                for (var i = 0; i + 2 < sc.WireFloats.Length; i += 3)
                    cell.WirePoints.Add(new Vector3(sc.WireFloats[i], sc.WireFloats[i + 1], sc.WireFloats[i + 2]));
                _cells[sc.Key] = cell;
                PropCount += sc.Props.Length;
            }
            LampHeads.AddRange(snap.LampHeads);
            GD.Print($"[StreetCache] HIT street-{fp.Substring(0, 16)}.zstr1 ({snap.FileBytes / 1048576.0:F2} MB) in {hitMs} ms " +
                     $"(props={PropCount} protos={_protos.Count} cells={_cells.Count} lamps={LampHeads.Count})");
            return true;
        }

        private void SaveToDiskCache(string cacheDir, string fp, string fpSummary)
        {
            var fenceNames = new string[_fenceStyles.Count];
            for (var i = 0; i < _fenceStyles.Count; i++) fenceNames[i] = _fenceStyles[i].Name;
            var protoNames = new string[_protos.Count];
            for (var i = 0; i < _protos.Count; i++) protoNames[i] = _protos[i].Name;

            var kvs = new KeyValuePair<long, Cell>[_cells.Count]; int kvIdx = 0; foreach (var kv in _cells) kvs[kvIdx++] = kv;
            var cellsArr = new StreetCacheCell[kvs.Length];
            System.Threading.Tasks.Parallel.For(0, kvs.Length, ci => {
                var c = kvs[ci].Value; var props = new StreetCacheProp[c.Props.Count]; var panels = new StreetCachePanel[c.Panels.Count]; var wf = new float[c.WirePoints.Count * 3];
                for (var i = 0; i < c.Props.Count; i++) { var p = c.Props[i]; props[i] = new StreetCacheProp { Proto = p.Proto, X = p.X, Y = p.Y, Z = p.Z, Yaw = p.Yaw, Sx = p.Sx, Sy = p.Sy, Sz = p.Sz }; }
                for (var i = 0; i < c.Panels.Count; i++) { var pn = c.Panels[i]; panels[i] = new StreetCachePanel { Style = pn.Style, Ax = pn.A.X, Ay = pn.A.Y, Az = pn.A.Z, Bx = pn.B.X, By = pn.B.Y, Bz = pn.B.Z }; }
                for (var i = 0; i < c.WirePoints.Count; i++) { var w = c.WirePoints[i]; wf[i * 3] = w.X; wf[i * 3 + 1] = w.Y; wf[i * 3 + 2] = w.Z; }
                cellsArr[ci] = new StreetCacheCell { Key = kvs[ci].Key, Props = props, Panels = panels, WireFloats = wf }; });
            var snap = new StreetCacheSnapshot { FenceStyleNames = fenceNames, ProtoNames = protoNames, LampHeads = LampHeads.ToArray(), Cells = cellsArr, TotalProps = PropCount };
            if (GodotStreetscapeDiskCache.Save(cacheDir, fp, snap, out var saveMs, out var bytes))
                GD.Print($"[StreetCache] MISS ({fpSummary}) SAVED street-{fp.Substring(0, 16)}.zstr1 ({bytes / 1048576.0:F2} MB) in {saveMs} ms");
        }

        private int ResolveCachedProto(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            // Generated geometry has a cache name but no matching mesh in the edge-kit library.
            switch (name)
            {
                case "FenceCap": return FencePostCapProto();
                case "WildPine": return EnsureWildPineProto();
                case "WildBroadleaf": return EnsureWildBroadleafProto();
                case "SlenderEucalypt": return EnsureSlenderEucalyptProto();
            }
            if (name.StartsWith("FencePost_", StringComparison.Ordinal))
            {
                var fIdx = FenceStyle(name.Substring("FencePost_".Length));
                return fIdx >= 0 ? _fenceStyles[fIdx].Post : -1;
            }
            if (name.StartsWith("svp_", StringComparison.Ordinal))
            {
                if (_protoByKey.TryGetValue(name, out var existing)) return existing;
                var mesh = LoadMergedGlb(Path.Combine(_vehiclesDir ?? "", name + ".glb"));
                return _protoByKey[name] = mesh == null ? -1 : AddProto(new ProtoMesh { Name = name, Mesh = mesh, VisibleM = 450f, BaseH = 1.5f });
            }
            return Resolve(name);
        }
        public static string CombineWildcardStreetFingerprint(string baseFp, out int wildcardCount) => CombineWildcardStreetFingerprintFromDir(baseFp, Godot.ProjectSettings.GlobalizePath("res://scripts/World"), out wildcardCount);
        private static bool IsExcludedFromStreetCache(string f) => string.Equals(f, "GodotStreetscapeDresser.DiskCache.cs", StringComparison.OrdinalIgnoreCase) || f.StartsWith("GodotTerrainAndWaterBuilder", StringComparison.OrdinalIgnoreCase) || f.StartsWith("GodotKitBuildingStreamer", StringComparison.OrdinalIgnoreCase) || string.Equals(f, "GodotKitLibrary.cs", StringComparison.OrdinalIgnoreCase) || string.Equals(f, "GodotCellStreamer.cs", StringComparison.OrdinalIgnoreCase) || string.Equals(f, "GodotLotGrader.cs", StringComparison.OrdinalIgnoreCase) || f.StartsWith("RoadHairpinFilletPass", StringComparison.OrdinalIgnoreCase) || f.StartsWith("GodotSubsystemBootstrap", StringComparison.OrdinalIgnoreCase);
        public static string CombineWildcardStreetFingerprintFromDir(string baseFp, string worldDir, out int wildcardCount)
        {
            wildcardCount = 0; using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"ZSTR1-SCOPED-v4:{baseFp ?? ""}\n"));
            if (string.IsNullOrEmpty(worldDir) || !File.Exists(Path.Combine(worldDir, "GodotStreetscapeDresser.FenceGround.cs")))
                sha.AppendData(typeof(GodotStreetscapeDresser).Module.ModuleVersionId.ToByteArray());
            if (string.IsNullOrEmpty(worldDir) || !Directory.Exists(worldDir)) return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            var files = Directory.GetFiles(worldDir, "GodotStreetscapeDresser*.cs", SearchOption.TopDirectoryOnly); Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var p in files) { if (IsExcludedFromStreetCache(Path.GetFileName(p))) continue; AppendNormalizedFileHash(sha, p); wildcardCount++; }
            foreach (var dep in new[] { "GodotStreetscapeFields.cs", "StreetFenceSelector.cs", "ResidentialPodiumGrader.cs", "BuildingKitAssigner.cs", "BuildingKitMatcher.cs", "BuildingKitMatcher.Tables.cs" }) { var p = Path.Combine(worldDir, dep); if (!File.Exists(p)) continue; AppendNormalizedFileHash(sha, p); wildcardCount++; }
            foreach (var dep in new[] { "GodotLotGrader.cs", "GodotRoadShoulderGround.cs", "../WorldCache/GodotTerrainFastBuild.cs" })
                if (WorldCacheFastMemo.AppendNormalizedFile(sha, $"fence-ground:{dep}\n", Path.Combine(worldDir, dep))) wildcardCount++;
            foreach (var dep in new[] { "CurbsideTransit.cs", "GodotWorldSceneData.Transit.cs" })
                if (WorldCacheFastMemo.AppendNormalizedFile(sha, $"transit:{dep}\n", Path.Combine(worldDir, dep))) wildcardCount++;
            var accessFiles = Directory.GetFiles(worldDir,"ResidentialStreetAccess*.cs");
            Array.Sort(accessFiles,StringComparer.Ordinal);
            foreach (var accessSource in accessFiles)
            { AppendNormalizedFileHash(sha,accessSource); wildcardCount++; }
            return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }
        private static void AppendNormalizedFileHash(System.Security.Cryptography.IncrementalHash sha, string path) { var bytes = System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(path).Replace("\r\n", "\n")); sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"street-src:{Path.GetFileName(path)}:{bytes.Length}\n")); sha.AppendData(bytes); sha.AppendData(System.Text.Encoding.UTF8.GetBytes("\n")); }
        private const string StreetGridPattern = "placements-street-grid-*.json";

        private void IndexKerbRamps(CachedPlacementGroup group)
        {
            foreach (var file in group.FileItems)
            foreach (var item in file)
                if (group.Pool[item.PrefabId].StartsWith("SM_KerbRamp", StringComparison.Ordinal))
                    AddDriveway(item.X, item.Z);
        }

        private void LoadAllFast(string dir, out string profile)
        {
            profile = ""; if (!Directory.Exists(dir)) { GD.PrintErr($"[STREET] no placements dir {dir}"); return; }
            string[] pats = { StreetGridPattern, "placements-parked-cars.json", "placements-power-lines.json", "placements-fences.json", "placements-city-trees.json", "placements-city-garden-*.json", "placements-parks.json", "placements-wilderness-nature-*.json", "placements-street-lamps.json", "placements-traffic-lights.json", "placements-street-signs.json" };
            var groups = GodotStreetscapeFastCache.LoadAllPlacementGroups(dir, pats, out var parseMs, out _); var sw = System.Diagnostics.Stopwatch.StartNew();
            IndexKerbRamps(groups[StreetGridPattern]);
            PrepareTransit();
            foreach (var f in Seat(MaterializeGroup(groups["placements-parked-cars.json"]))) AddCars(f.Items); var carsMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var f in MaterializeGroup(groups["placements-power-lines.json"])) AddPowerLinesFast(f); var powerMs = sw.ElapsedMilliseconds; sw.Restart();
            AddFencesFast(groups["placements-fences.json"]); var fencesMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var pat in new[] { "placements-city-trees.json", "placements-city-garden-*.json", "placements-parks.json" }) foreach (var f in Seat(MaterializeGroup(groups[pat]))) { AddVegetation(f.Items, residential: true); AddHedges(f.Lines); }
            foreach (var f in Seat(MaterializeGroup(groups["placements-wilderness-nature-*.json"]))) AddVegetation(f.Items, residential: false); var vegMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var pat in new[] { "placements-street-lamps.json", "placements-traffic-lights.json", "placements-street-signs.json" }) foreach (var f in Seat(MaterializeGroup(groups[pat]))) AddPlain(f.Items);
            EmitDownhillRoadsideCanopy(); profile = $"parseMs={parseMs} carsMs={carsMs} powerMs={powerMs} fencesMs={fencesMs} vegMs={vegMs} plainMs={sw.ElapsedMilliseconds} ";
        }
        private static RawFile[] MaterializeGroup(CachedPlacementGroup g)
        {
            var res = new RawFile[g.FileItems.Length]; var pool = g.Pool;
            for (var fi = 0; fi < res.Length; fi++) {
                var rf = new RawFile(); var its = g.FileItems[fi]; rf.Items.Capacity = its.Length; var lns = g.FileLines[fi]; rf.Lines.Capacity = lns.Length;
                for (var k = 0; k < its.Length; k++) { var it = its[k]; rf.Items.Add(new RawItem { Prefab = pool[it.PrefabId], X = it.X, Y = it.Y, Z = it.Z, Yaw = it.Yaw, Sx = it.Sx, Sy = it.Sy, Sz = it.Sz }); }
                for (var k = 0; k < lns.Length; k++) { var ln = lns[k]; rf.Lines.Add(new RawLine { Prefab = pool[ln.PrefabId], Piece = ln.Piece, Points = ln.Points }); }
                res[fi] = rf;
            }
            return res;
        }
        private void AddWildVegetationFast(CachedPlacementGroup wg)
        {
            if (wg == null || wg.FileItems.Length == 0) return;
            EnsureWildPineProto(); EnsureWildBroadleafProto(); EnsureSlenderEucalyptProto();
            var pool = wg.Pool; var protoByPool = new int[pool.Length]; Array.Fill(protoByPool, -2);
            for (var fi = 0; fi < wg.FileItems.Length; fi++) foreach (var it in wg.FileItems[fi]) if (protoByPool[it.PrefabId] == -2) protoByPool[it.PrefabId] = Resolve(pool[it.PrefabId]);
            var baseH = new float[_protos.Count]; var isTree = new bool[_protos.Count]; for (var i = 0; i < _protos.Count; i++) { baseH[i] = _protos[i].BaseH; isTree[i] = _protos[i].IsTree; }
            int nf = wg.FileItems.Length; var perFileProps = new List<Prop>[nf]; var perFileSkips = new Dictionary<string, int>[nf];
            System.Threading.Tasks.Parallel.For(0, nf, fi => {
                var items = wg.FileItems[fi]; var outP = new List<Prop>(items.Length); var sk = new Dictionary<string, int>(8);
                void Sk(string w) { sk.TryGetValue(w, out var n); sk[w] = n + 1; }
                void EmitW(float jx, float jz, int proto, bool roadside) {
                    float sy = (roadside ? 0.85f : 0.62f) + Hash2(jx * 0.5f, jz * 0.5f) * (roadside ? 0.50f : 1.03f), sx = 0.72f + Hash2(jx * 0.9f + 1f, jz * 0.3f) * 0.63f, sz = 0.72f + Hash2(jx * 0.4f, jz * 0.8f + 3f) * 0.63f;
                    if (sy * baseH[proto] > OpenZoneMaxH) { float k = OpenZoneMaxH / (sy * baseH[proto]); sx *= k; sy *= k; sz *= k; }
                    outP.Add(new Prop { Proto = proto, X = jx, Y = _ground.Sample(jx, jz), Z = jz, Yaw = Hash2(jx * 1.1f, jz * 1.7f) * (2f * MathF.PI), Sx = sx, Sy = sy, Sz = sz });
                }
                void EmitGrove(float cx, float cz, int streetProto) {
                    int n = 2 + (int)(Hash2(cx * 3.3f, cz * 2.7f) * 4f);
                    for (var c = 0; c < n; c++) {
                        float ang = Hash2(cx * (1.3f + c), cz * (2.1f - c)) * (2f * MathF.PI), rad = 3.0f + Hash2(cz * (0.9f + c), cx * (1.7f + c)) * 8.5f, gx = cx + MathF.Cos(ang) * rad, gz = cz + MathF.Sin(ang) * rad; if (!Clear(gx, gz)) continue;
                        int cp = GroveSpecies(gx, gz, streetProto); float h = 0.55f + Hash2(gx * 0.5f, gz * 0.5f) * 1.10f, wx = 0.68f + Hash2(gx * 0.8f, gz * 0.6f) * 0.62f, wz = 0.68f + Hash2(gz * 0.7f, gx * 0.9f) * 0.62f;
                        if (h * baseH[cp] > OpenZoneMaxH) { float k = OpenZoneMaxH / (h * baseH[cp]); wx *= k; wz *= k; h *= k; }
                        outP.Add(new Prop { Proto = cp, X = gx, Y = _ground.Sample(gx, gz), Z = gz, Yaw = Hash2(gx, gz) * (2f * MathF.PI), Sx = wx, Sy = h, Sz = wz });
                    }
                }
                for (var idx = 0; idx < items.Length; idx++) {
                    var it = items[idx]; float gy = _ground.Sample(it.X, it.Z); if (MathF.Abs(gy - it.Y) > 1f) Sk(gy < it.Y ? "seat-was-floating" : "seat-was-sunk");
                    int proto = protoByPool[it.PrefabId]; if (proto < 0) { Sk(pool[it.PrefabId]); continue; }
                    if (!isTree[proto]) { outP.Add(new Prop { Proto = proto, X = it.X, Y = gy, Z = it.Z, Yaw = it.Yaw * Deg, Sx = it.Sx, Sy = it.Sy, Sz = it.Sz }); continue; }
                    bool open = _fields.RoadEdgeDist(it.X, it.Z) >= RoadSatM; float dFocus2 = (it.X - _focus.X) * (it.X - _focus.X) + (it.Z - _focus.Y) * (it.Z - _focus.Y), jx, jz;
                    if (open) { if (!OpenHillSeat(it.X, it.Z, out jx, out jz)) { Sk("wild-jitter-road"); continue; } }
                    else if (_fields.NearestLowBuildingH(it.X, it.Z, 40f, 12f) < 0) { jx = it.X + (Hash2(it.X * 1.7f, it.Z * 0.9f) - 0.5f) * 48f; jz = it.Z + (Hash2(it.Z * 1.3f, it.X * 2.1f) - 0.5f) * 48f; }
                    else RoadsideJitter(it.X, it.Z, out jx, out jz);
                    if (!SeatClear(ref jx, ref jz, it.X, it.Z)) { Sk("wild-jitter-blocked"); continue; }
                    bool openS = _fields.RoadEdgeDist(jx, jz) >= RoadSatM; float mask = WarpedClearingMask(jx, jz);
                    if (dFocus2 > 220f * 220f && (openS || _fields.NearestLowBuildingH(jx, jz, 34f, 40f) < 0f)) {
                        if (mask <= 0.55f) { Sk("wild-clearing"); continue; }
                        if (Hash2(jx * 2.7f + 3.1f, jz * 1.9f - 4.3f) < 0.35f) { Sk("wild-slope-gap"); continue; }
                        EmitW(jx, jz, WildSpeciesProto(jx, jz, proto), false); EmitGrove(jx, jz, proto); continue;
                    }
                    if (openS && !FeatheredKeep(mask, jx * 3.1f - 4.2f, jz * 2.6f + 7.7f)) { Sk("wild-clearing"); continue; }
                    EmitW(jx, jz, WildSpeciesProto(jx, jz, proto), !openS);
                    if (openS && mask > 0.50f) EmitGrove(jx, jz, proto);
                }
                perFileProps[fi] = outP; perFileSkips[fi] = sk;
            });
            long lastKey = long.MinValue; Cell lastCell = null;
            for (var fi = 0; fi < nf; fi++) { foreach (var kv in perFileSkips[fi]) { _skipped.TryGetValue(kv.Key, out var n); _skipped[kv.Key] = n + kv.Value; } var list = perFileProps[fi]; for (var i = 0; i < list.Count; i++) { var pr = list[i]; var key = ((long)(int)MathF.Floor(pr.X / CellM) << 32) | (uint)(int)MathF.Floor(pr.Z / CellM); if (key != lastKey) { lastKey = key; if (!_cells.TryGetValue(key, out lastCell)) _cells[key] = lastCell = new Cell(); } lastCell.Props.Add(pr); PropCount++; } }
        }
        private void AddFencesFast(CachedPlacementGroup group)
        {
            if (group == null) return;
            foreach (var file in MaterializeGroup(group))
                AddFences(file.Lines);
        }
        private void AddPowerLinesFast(RawFile f)
        {
            var poles = new List<RawItem>(f.Items.Count); foreach (var it in f.Items) if (IsInCarparkOverheadClearance(it.X, it.Z)) Skip("carpark-underground-pole"); else if (Resolve(it.Prefab) >= 0) poles.Add(it); else Skip(it.Prefab);
            var snapGrid = new Dictionary<long, List<int>>(); for (var i = 0; i < poles.Count; i++) GridAdd(snapGrid, poles[i].X, poles[i].Z, PoleSnapM, i);
            var ends = new int[f.Lines.Count * 2]; var degree = new int[poles.Count]; for (var w = 0; w < f.Lines.Count; w++) SnapWire(f.Lines[w], poles, snapGrid, ends, degree, w);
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
            for (var w = 0; w + 1 < ends.Length; w += 2) { if (ends[w] < 0 || ends[w + 1] < 0) continue; int ka = alias[ends[w]], kb = alias[ends[w + 1]]; if (ka == kb) continue; if (!adj.TryGetValue(ka, out var la)) adj[ka] = la = new List<int>(3); if (!la.Contains(kb)) la.Add(kb); if (!adj.TryGetValue(kb, out var lb)) adj[kb] = lb = new List<int>(3); if (!lb.Contains(ka)) lb.Add(ka); }
            var adjKeys = new int[adj.Count]; var adjVals = new List<int>[adj.Count]; { var idx = 0; foreach (var kv in adj) { adjKeys[idx] = kv.Key; adjVals[idx] = kv.Value; idx++; } }
            var maybeOrphan = new bool[adjKeys.Length];
            System.Threading.Tasks.Parallel.For(0, adjKeys.Length, i => { if (adjVals[i].Count < 2) return; var p = poles[adjKeys[i]]; var close = FindNearestPavedRoad(p.X, p.Z, 24f); maybeOrphan[i] = (close == null || close.Value.Dist - close.Value.HalfWidth > 4.5f); });
            var active = new HashSet<int>(); for (var i = 0; i < adjKeys.Length; i++) if (maybeOrphan[i]) active.Add(adjKeys[i]); var nextActive = new HashSet<int>(); int snapped = 0;
            for (var pass = 0; pass < 4 && active.Count > 0; pass++) { nextActive.Clear(); int passHits = 0; for (var i = 0; i < adjKeys.Length; i++) { var k = adjKeys[i]; if (!active.Contains(k)) continue; if (TrySnapOrphanPole(poles, k, adjVals[i])) { passHits++; nextActive.Add(k); foreach (var nb in adjVals[i]) { active.Add(nb); nextActive.Add(nb); } } } snapped += passHits; if (passHits == 0) break; (active, nextActive) = (nextActive, active); }
            if (snapped > 0) GD.Print($"[POWER_SNAP] snappedOrphanPoles={snapped}");
        }
        private void RenderShopfrontsFast(string scCacheDir, string scFp, out string shopInfo)
        {
            shopInfo = "";
            var shopFp = GodotShopfrontFastCache.ComputeFingerprint(scFp + "|signed-frontages-v1|" + _buildingKits?.ArchitectureFingerprint, _scene, _focus, _carparkRect, _hasCarpark, _fields != null, Godot.ProjectSettings.GlobalizePath("res://scripts/Qa"));
            if (GodotShopfrontFastCache.TryRestore(scCacheDir, shopFp, _root, WordTextures, out var cVeh, out var cLog, out var hitMs)) {
                BindShopMaterialsFromRoot();
                if (_hasCarpark) { float du = ChooseClearDrivewayCenterU(); BuildSeamlessCarparkDrivewayMesh(du, _carparkWalkInV - 0.40f, MathF.Max(StallD + 0.45f, _carparkLenV - 1.65f), ClampDrivewayToRoadShoulder(du, _carparkDriveEndV)); }
                foreach (var v in cVeh) { int p = ResolveShopVehicleProto(v.ProtoName); if (p >= 0) AddProp(p, v.X, v.Y, v.Z, v.Yaw, v.Sx, v.Sy, v.Sz); }
                if (!string.IsNullOrEmpty(cLog)) GD.Print(cLog); shopInfo = $"shopHit=True shopRestMs={hitMs} "; return;
            }
            int childStart = _root.GetChildCount(); var cellBefore = new Dictionary<long, int>(_cells.Count); foreach (var kv in _cells) cellBefore[kv.Key] = kv.Value.Props.Count;
            string shopLog = "", subProf = ""; RenderShopfronts();
            var addedVeh = new List<CachedShopVehicle>(64);
            foreach (var kv in _cells) { int prev = cellBefore.TryGetValue(kv.Key, out var n0) ? n0 : 0; var pl = kv.Value.Props; for (int i = prev; i < pl.Count; i++) { var pr = pl[i]; addedVeh.Add(new CachedShopVehicle { ProtoName = _protos[pr.Proto].Name, X = pr.X, Y = pr.Y, Z = pr.Z, Yaw = pr.Yaw, Sx = pr.Sx, Sy = pr.Sy, Sz = pr.Sz }); } }
            var swS = System.Diagnostics.Stopwatch.StartNew();
            if (GodotShopfrontFastCache.Save(scCacheDir, shopFp, _root, childStart, addedVeh, shopLog, out var sBytes)) GD.Print($"[ShopfrontCache] MISS SAVED shopfronts-{shopFp.Substring(0, 16)}.zshp1 ({sBytes / 1048576.0:F2} MB) in {swS.ElapsedMilliseconds} ms");
            shopInfo = $"shopHit=False {subProf}shopSaveMs={swS.ElapsedMilliseconds} ";
        }
        private void BindShopMaterialsFromRoot()
        {
            StandardMaterial3D MatOf(string n) => (_root.GetNodeOrNull<MultiMeshInstance3D>(n)?.Multimesh?.Mesh as PrimitiveMesh)?.Material as StandardMaterial3D;
            _shopInteriorMat = MatOf("ShopInteriorDisplays"); _shopLitDisplayMat = MatOf("ShopLitMerchandise"); _shopDoorLiteMat = MatOf("ShopEntranceDoorLites");
            _shopShowcaseBackMat = MatOf("ShopShowcaseBacking"); _shopUpperWinMat = MatOf("ShopUpperFloorWindows"); _shopUpperTrimMat = MatOf("ShopUpperTrim"); _shopWindowGlowMat = MatOf("ShopWindowGlow");
        }
        private int ResolveShopVehicleProto(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1; if (_protoByKey.TryGetValue(name, out var id)) return id;
            if (name == "fallback_curb_microbus") return GetOrCreateSculptedVehicleProto(true); if (name == "fallback_curb_sedan") return GetOrCreateSculptedVehicleProto(false);
            if (name.StartsWith("svp_", StringComparison.Ordinal)) { var m = LoadMergedGlb(Path.Combine(_vehiclesDir ?? "", name + ".glb")); return _protoByKey[name] = m == null ? -1 : AddProto(new ProtoMesh { Name = name, Mesh = m, VisibleM = 650f, BaseH = name.Contains("microbus") ? 2.0f : 1.5f }); }
            return ResolveCachedProto(name);
        }
    }
}
