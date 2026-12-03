// GodotStreetscapeDresser.Load.cs — parses placements/*.json (tile files in parallel; Godot calls stay on the main
// thread), then filters and adds vegetation (residential tree rescale), plain props and OBB-checked parked cars.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private const float Deg = MathF.PI / 180f;
        private const float TreeRoadPadM = 2.95f, TreeBuildingClearM = 2.45f, ShrubBuildingClearM = 1.05f;
        private const float OpenZoneMaxH = 13.5f;
        private const float HouseSearchM = 30f;
        private const float HouseMaxH = 12.2f;

        private ZomberaOrchHub.WorldSim.WorldTerrainSampler _ground;

        private struct RawItem { public string Prefab; public float X, Y, Z, Yaw, Sx, Sy, Sz; }
        private struct RawLine { public string Prefab; public float Piece; public Vector3[] Points; }
        private sealed class RawFile { public readonly List<RawItem> Items = new(); public readonly List<RawLine> Lines = new(); }

        private void LoadAll(string dir)
        {
            if (!Directory.Exists(dir)) { GD.PrintErr($"[STREET] no placements dir {dir}"); return; }
            var grid = ParseMany(dir, "placements-street-grid-*.json");
            foreach (var f in grid)
                foreach (var it in f.Items)
                    if (it.Prefab.StartsWith("SM_KerbRamp", StringComparison.Ordinal)) AddDriveway(it.X, it.Z);
            foreach (var f in Seat(ParseMany(dir, "placements-parked-cars.json"))) AddCars(f.Items);
            // Poles keep the viewer Y: wire heights are stored relative to it.
            foreach (var f in ParseMany(dir, "placements-power-lines.json")) AddPowerLines(f);
            foreach (var f in Seat(ParseMany(dir, "placements-fences.json"))) AddFences(f.Lines);
            foreach (var pattern in new[] { "placements-city-trees.json", "placements-city-garden-*.json", "placements-parks.json" })
                foreach (var f in Seat(ParseMany(dir, pattern))) { AddVegetation(f.Items, residential: true); AddHedges(f.Lines); }
            foreach (var f in Seat(ParseMany(dir, "placements-wilderness-nature-*.json"))) AddVegetation(f.Items, residential: false);
            foreach (var pattern in new[] { "placements-street-lamps.json", "placements-traffic-lights.json", "placements-street-signs.json" })
                foreach (var f in Seat(ParseMany(dir, pattern))) AddPlain(f.Items);
            EmitDownhillRoadsideCanopy();
        }

        // R45-A2 (02 & 06 #11 perf): Compact town downhill shade trees + light roadside woodland screens (1 companion max)
        // on uninhabited western hairpins (reachM=460, mask>0.56) to keep 06 hairpins screened at minimal prop cost.
        private void EmitDownhillRoadsideCanopy()
        {
            int hubIdx = GodotQaShotPlan.FindCutaway(_scene.Buildings, _focus);
            var hub = hubIdx < 0 ? _focus : new Vector2(_scene.Buildings[hubIdx].X, _scene.Buildings[hubIdx].Z);
            const float reachM = 460f, cellM = 20f;
            int cells = (int)(reachM / cellM);
            for (var ci = -cells; ci <= cells; ci++)
            for (var cj = -cells; cj <= cells; cj++)
            {
                float cx = hub.X + ci * cellM, cz = hub.Y + cj * cellM;
                float d2 = (cx - hub.X) * (cx - hub.X) + (cz - hub.Y) * (cz - hub.Y);
                if (d2 <= 180f * 180f && Hash2(cx * 0.13f + 2.7f, cz * 0.11f - 1.3f) > 0.68f) continue;
                if (d2 > 180f * 180f && ValueNoise(cx, cz, 68f) <= 0.56f) continue;
                if (!TryRoadsideVergePoint(cx, cz, cellM, out float tx, out float tz)) continue;
                EmitRoadsideCanopyTree(tx, tz, inTown: d2 <= 180f * 180f);
                if (d2 > 140f * 140f && _fields.NearestLowBuildingH(tx, tz, 34f, 40f) < 0f)
                    EmitGroveCompanions(tx, tz, EnsureSlenderEucalyptProto(), maxCompanions: 1);
            }
        }

        private bool TryRoadsideVergePoint(float cx, float cz, float cellM, out float tx, out float tz)
        {
            const float lo = TreeRoadPadM + 1.2f, hi = 5.0f, step = 4.5f;
            for (float ox = 0f; ox < cellM; ox += step)
            for (float oz = 0f; oz < cellM; oz += step)
            {
                tx = cx + ox; tz = cz + oz;
                float d = _fields.RoadEdgeDist(tx, tz);
                if (d >= lo && d < hi && !_fields.InsideScaledBuilding(tx, tz, 14f)) return true;
            }
            tx = tz = 0f;
            return false;
        }

        private void EmitRoadsideCanopyTree(float tx, float tz, bool inTown)
        {
            float sp = Hash2(tx * 1.7f, tz * 2.3f);
            int proto = inTown
                ? (sp < 0.62f ? EnsureWildBroadleafProto() : EnsureWildPineProto())
                : (sp < 0.38f ? EnsureWildBroadleafProto() : sp < 0.72f ? EnsureSlenderEucalyptProto() : EnsureWildPineProto());
            var p = _protos[proto];
            float sy = 0.88f + Hash2(tx * 0.5f, tz * 0.5f) * 0.60f, wx = 0.92f + Hash2(tx * 0.9f + 1f, tz * 0.3f) * 0.48f;
            float wz = 0.86f + Hash2(tz * 0.7f + 2f, tx * 0.4f) * 0.44f;
            if (sy * p.BaseH > OpenZoneMaxH) { float k = OpenZoneMaxH / (sy * p.BaseH); wx *= k; wz *= k; sy *= k; }
            AddProp(proto, tx, _ground.Sample(tx, tz), tz, Hash2(tx * 1.1f, tz * 1.7f) * (2f * MathF.PI), wx, sy, wz);
        }

        // Placement Y comes from the viewer's terrain; re-seat on rendered terrain so trees and hedges never float.
        private RawFile[] Seat(RawFile[] files)
        {
            foreach (var f in files)
            {
                for (var i = 0; i < f.Items.Count; i++) { var it = f.Items[i]; it.Y = SeatY(it.X, it.Y, it.Z); f.Items[i] = it; }
                foreach (var line in f.Lines)
                    for (var k = 0; k < line.Points.Length; k++) line.Points[k].Y = SeatY(line.Points[k].X, line.Points[k].Y, line.Points[k].Z);
            }
            return files;
        }
        private float SeatY(float x, float y, float z) { var g = _ground.Sample(x, z); if (MathF.Abs(g - y) > 1f) Skip(g < y ? "seat-was-floating" : "seat-was-sunk"); return g; }
        private static RawFile[] ParseMany(string dir, string pattern)
        {
            var files = Directory.GetFiles(dir, pattern); Array.Sort(files, StringComparer.Ordinal);
            var result = new RawFile[files.Length]; Parallel.For(0, files.Length, i => result[i] = ParseFile(files[i]));
            return result;
        }
        private static RawFile ParseFile(string path)
        {
            var file = new RawFile(); using var doc = JsonDocument.Parse(File.ReadAllBytes(path)); var root = doc.RootElement;
            if (root.TryGetProperty("items", out var items)) foreach (var e in items.EnumerateArray()) file.Items.Add(ParseItem(e));
            if (root.TryGetProperty("polylines", out var lines)) foreach (var e in lines.EnumerateArray()) file.Lines.Add(ParseLine(e));
            return file;
        }
        private static RawItem ParseItem(JsonElement e) => new()
        {
            Prefab = Str(e, "prefab") ?? Str(e, "kind") ?? "", X = F(e, "x", 0), Y = F(e, "y", 0), Z = F(e, "z", 0),
            Yaw = F(e, "yaw", 0), Sx = F(e, "sx", 1), Sy = F(e, "sy", 1), Sz = F(e, "sz", 1),
        };
        private static RawLine ParseLine(JsonElement e)
        {
            var pts = new List<Vector3>();
            if (e.TryGetProperty("points", out var arr))
                foreach (var p in arr.EnumerateArray()) if (p.GetArrayLength() >= 3) pts.Add(new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle()));
            return new RawLine { Prefab = Str(e, "prefab") ?? Str(e, "kind") ?? "", Piece = F(e, "piece", 3f), Points = pts.ToArray() };
        }
        private static string Str(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        private static float F(JsonElement e, string key, float fallback) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : fallback;
        private void AddPlain(List<RawItem> items)
        {
            foreach (var it in items)
            {
                var proto = Resolve(it.Prefab); if (proto < 0) { Skip(it.Prefab); continue; }
                AddProp(proto, it.X, it.Y, it.Z, it.Yaw * Deg, it.Sx, it.Sy, it.Sz);
                if (_protos[proto].Name.Contains("StreetLamp", StringComparison.Ordinal))
                    LampHeads.Add(new Vector3(it.X, it.Y + _protos[proto].BaseH * it.Sy * 0.95f, it.Z));
            }
        }
        public List<Vector3> LampHeads { get; } = new();

        private void AddVegetation(List<RawItem> items, bool residential)
        {
            foreach (var it in items)
            {
                var proto = Resolve(it.Prefab);
                if (proto < 0) { Skip(it.Prefab); continue; }
                var p = _protos[proto];
                if (p.IsTree && (!residential || _fields.NearestLowBuildingH(it.X, it.Z, 28f, 12f) < 0)) { AddWildTree(it, proto); continue; }
                if (!p.IsTree)
                {
                    var szAabb = p.Mesh.GetAabb().Size;
                    float vegPad = 1.85f + MathF.Min(1.20f, MathF.Max(szAabb.X * it.Sx, szAabb.Z * it.Sz) * 0.5f);
                    if (IsOnRoadOrSidewalk(it.X, it.Z, vegPad)) { Skip(residential ? "plant-road-city" : "plant-road-wild"); continue; }
                    if (InDriveway(it.X, it.Z) || _carparkRect.HasPoint(new Vector2(it.X, it.Z)) || _fields.InsideScaledBuilding(it.X, it.Z, ShrubBuildingClearM)) { Skip("plant-blocked"); continue; }
                }
                if (p.IsTree && IsOnRoadOrSidewalk(it.X, it.Z, TreeRoadPadM)) { Skip(residential ? "tree-road-pad-city" : "tree-road-pad-wild"); continue; }
                if (p.IsTree && _carparkRect.HasPoint(new Vector2(it.X, it.Z))) { Skip("tree-carpark"); continue; }
                if (p.IsTree && _fields.InsideScaledBuilding(it.X, it.Z, TreeBuildingClearM)) { Skip("tree-building"); continue; }
                float sx = it.Sx, sy = it.Sy, sz = it.Sz;
                if (p.IsTree && residential) ResidentialTreeScale(it.X, it.Z, p.BaseH, ref sx, ref sy, ref sz);
                if (p.IsTree)
                {
                    var dx = it.X - _lastTree.X; var dz = it.Z - _lastTree.Z;
                    if (dx * dx + dz * dz < 49f && Hash2(it.Z * 1.7f, it.X * 1.3f) < 0.28f) { Skip("tree-thin-dense"); continue; }
                    _lastTree = new Vector3(it.X, 0f, it.Z);
                    TreeSilhouette(it.X, it.Z, ref sx, ref sy, ref sz);
                }
                if (p.IsTree && sy * p.BaseH > OpenZoneMaxH) { var k = OpenZoneMaxH / (sy * p.BaseH); sx *= k; sy *= k; sz *= k; }
                AddProp(proto, it.X, it.Y, it.Z, it.Yaw * Deg, sx, sy, sz);
            }
        }

        private Vector3 _lastTree = new(1e9f, 0f, 1e9f);

        // R41-A2 (06 #12): Mix tall slender spires, wide spreading canopies, and compact saplings with independent X/Z vs Y
        // aspect ratios (height 0.78x..1.60x) so adjacent street/yard trees never repeat as a uniform dark band.
        private void TreeSilhouette(float x, float z, ref float sx, ref float sy, ref float sz)
        {
            var tier = Hash2(x * 0.7f + 3.1f, z * 0.7f - 2.2f);
            var hJit = Hash2(x * 1.9f - 5.0f, z * 2.3f + 4.0f);
            var aJit = Hash2(x * 2.7f + 1.3f, z * 1.1f - 6.6f);
            var zJit = Hash2(z * 2.1f + 4.7f, x * 1.5f - 3.9f);
            float hMul, wxMul, wzMul;
            if (tier < 0.36f) { hMul = 1.22f + 0.38f * hJit; wxMul = 0.68f + 0.18f * aJit; wzMul = 0.68f + 0.18f * zJit; }      // tall slender upright
            else if (tier < 0.74f) { hMul = 0.88f + 0.28f * hJit; wxMul = 1.04f + 0.30f * aJit; wzMul = 0.98f + 0.28f * zJit; } // broad spreading crown
            else { hMul = 0.78f + 0.18f * hJit; wxMul = 0.82f + 0.22f * aJit; wzMul = 0.80f + 0.22f * zJit; }                   // compact sapling
            sy *= hMul; sx *= wxMul; sz *= wzMul;
        }

        // Viewer rule: a tree next to a house stands 0.96–1.30x the house height, clamped to 4.65–8.05 m.
        private void ResidentialTreeScale(float x, float z, float baseH, ref float sx, ref float sy, ref float sz)
        {
            var h = _fields.NearestLowBuildingH(x, z, HouseSearchM, HouseMaxH);
            if (h < 0 || baseH <= 0.1f) return;
            var houseH = Math.Clamp(h, 3.8f, 7.2f);
            var h0 = Hash2(x, z);
            var h2 = Hash2(0.61f * x - 7.3f, 1.41f * z + 5.9f);
            var target = Math.Clamp(houseH * (0.96f + h2 * 0.34f), 4.65f, 8.05f);
            sy = target / baseH;
            sx = sz = sy * (0.90f + h0 * 0.20f);
        }

        private const float WildJitterM = 4.8f;
        private const float OpenHillJitterM = 74.0f;  // wide uniform-disk: trees wander the grassy strip between the right-ridge bands (06 #11)
        private const float RoadsideJitterM = 1.8f;
        private const float RoadSatM = 5.0f;          // RoadEdgeDist saturates at 5.1 m; >= this means "far from any road"

        // R46-A2 (01 #1 woodland restore at 100+ FPS): Goldilocks threshold (>0.60) + 115m macro clearing cut (<0.42)
        // restores broad hillside woodland stands on 01 while carving clean open meadows on 06, capped at 1 core companion!
        private void AddWildTree(RawItem it, int streetProto)
        {
            bool open = _fields.RoadEdgeDist(it.X, it.Z) >= RoadSatM;
            float dFocus2 = (it.X - _focus.X) * (it.X - _focus.X) + (it.Z - _focus.Y) * (it.Z - _focus.Y);
            float jx, jz;
            if (open) { if (!OpenHillSeat(it.X, it.Z, out jx, out jz)) { Skip("wild-jitter-road"); return; } }
            else if (_fields.NearestLowBuildingH(it.X, it.Z, 40f, 12f) < 0)
            {
                jx = it.X + (Hash2(it.X * 1.7f, it.Z * 0.9f) - 0.5f) * 48f;
                jz = it.Z + (Hash2(it.Z * 1.3f, it.X * 2.1f) - 0.5f) * 48f;
            }
            else RoadsideJitter(it.X, it.Z, out jx, out jz);
            if (!SeatClear(ref jx, ref jz, it.X, it.Z)) { Skip("wild-jitter-blocked"); return; }
            bool openSeated = _fields.RoadEdgeDist(jx, jz) >= RoadSatM;
            float mask = WarpedClearingMask(jx, jz);
            if (dFocus2 > 220f * 220f && (openSeated || _fields.NearestLowBuildingH(jx, jz, 34f, 40f) < 0f))
            {
                if (mask <= 0.60f || ValueNoise(jx + 63f, jz - 41f, 115f) < 0.42f) { Skip("wild-clearing"); return; }
                if (Hash2(jx * 2.7f + 3.1f, jz * 1.9f - 4.3f) < 0.36f) { Skip("wild-slope-gap"); return; }
                EmitWildTree(jx, jz, WildSpeciesProto(jx, jz, streetProto), roadside: false);
                if (mask > 0.68f) EmitGroveCompanions(jx, jz, streetProto, maxCompanions: 1);
                return;
            }
            if (openSeated && !FeatheredKeep(mask, jx * 3.1f - 4.2f, jz * 2.6f + 7.7f)) { Skip("wild-clearing"); return; }
            EmitWildTree(jx, jz, WildSpeciesProto(jx, jz, streetProto), roadside: !openSeated);
            if (openSeated && mask > 0.68f) EmitGroveCompanions(jx, jz, streetProto, maxCompanions: 1);
        }

        private bool OpenHillSeat(float x, float z, out float jx, out float jz)
        {
            float baseAng = Hash2(x * 1.3f, z * 0.7f) * (2f * MathF.PI);
            for (int i = 0; i < 5; i++)
            {
                float rad = 6f + MathF.Sqrt(Hash2(x * 1.9f + i * 4.1f, z * 1.1f - i * 2.3f)) * (OpenHillJitterM - 6f);
                float ang = baseAng + i * 2.39996323f;
                jx = x + MathF.Cos(ang) * rad; jz = z + MathF.Sin(ang) * rad;
                if (Clear(jx, jz)) return true;
            }
            jx = x; jz = z; return false;
        }

        private void RoadsideJitter(float x, float z, out float jx, out float jz)
        {
            jx = x + (Hash2(x * 1.3f, z * 0.7f) - 0.5f) * 2f * RoadsideJitterM;
            jz = z + (Hash2(z * 1.9f + 4.1f, x * 1.1f - 2.3f) - 0.5f) * 2f * RoadsideJitterM;
        }

        private static bool FeatheredKeep(float mask, float hx, float hz)
        {
            float p = Mathf.Clamp((mask - 0.44f) / 0.28f, 0f, 1f);
            return Hash2(hx, hz) <= p * p * (3f - 2f * p);
        }

        // Isotropic domain-warped multi-octave bushland pocket field (zero directional contour bands!).
        private float WarpedClearingMask(float x, float z)
        {
            float wx = x + (ValueNoise(x, z, 96f) - 0.5f) * 58f, wz = z + (ValueNoise(z + 115f, x - 78f, 96f) - 0.5f) * 58f;
            float macro = ValueNoise(wx, wz, 86f) * 0.58f + ValueNoise(wx + 41f, wz - 29f, 44f) * 0.42f;
            float micro = (ValueNoise(wz * 1.3f - 17f, wx * 1.3f + 23f, 28f) - 0.5f) * 0.16f;
            return Mathf.Clamp(macro + micro, 0f, 1f);
        }

        private bool SeatClear(ref float jx, ref float jz, float ox, float oz)
        {
            if (Clear(jx, jz)) return true;
            jx = ox + (Hash2(oz * 2.1f, ox * 1.7f) - 0.5f) * 2f * WildJitterM;
            jz = oz + (Hash2(ox * 2.3f, oz * 1.9f) - 0.5f) * 2f * WildJitterM;
            return Clear(jx, jz);
        }

        private bool Clear(float x, float z) =>
            !IsOnRoadOrSidewalk(x, z, TreeRoadPadM) && !_carparkRect.HasPoint(new Vector2(x, z)) && !_fields.InsideScaledBuilding(x, z, TreeBuildingClearM);

        private bool IsSegmentClearOfRoads(float x0, float z0, float x1, float z1, float padM = 1.90f) =>
            !IsOnRoadOrSidewalk(x0, z0, padM) && !IsOnRoadOrSidewalk(x1, z1, padM) && !IsOnRoadOrSidewalk((x0 + x1) * 0.5f, (z0 + z1) * 0.5f, padM);

        private bool IsOnRoadOrSidewalk(float x, float z, float padM = 1.90f)
        {
            if (_fields != null)
            {
                float d = _fields.RoadEdgeDist(x, z);
                if (d < padM) return true;
                if (d >= GodotStreetscapeFields.RoadFarM - 0.1f && padM <= 3.5f) return false;
            }
            var roads = _scene?.QueryPolylinesNear(x, z, 20f);
            if (roads == null) return false;
            for (var r = 0; r < roads.Count; r++) if (HitsRoadPolyline(roads[r], x, z, padM)) return true;
            return false;
        }

        private static bool HitsRoadPolyline(Zombera.World.Roads.RoadPolyline road, float x, float z, float padM)
        {
            var pts = road?.pointsXZ;
            if (pts == null || pts.Count < 2) return false;
            float lim = MathF.Max(1.0f, road.widthMeters * 0.5f) + padM, lim2 = lim * lim;
            for (var i = 1; i < pts.Count; i++)
            {
                float ax = pts[i - 1].x, az = pts[i - 1].y, ex = pts[i].x - ax, ez = pts[i].y - az;
                float t = Math.Clamp(((x - ax) * ex + (z - az) * ez) / MathF.Max(1e-6f, ex * ex + ez * ez), 0f, 1f);
                float dx = x - (ax + ex * t), dz = z - (az + ez * t);
                if (dx * dx + dz * dz < lim2) return true;
            }
            return false;
        }

        private static readonly (float End, float Lat)[] YardTreeSpots =
            { (-1f, -0.85f), (-1f, 0f), (-1f, 0.85f), (1f, -0.85f), (1f, 0f), (1f, 0.85f) };
        private static readonly float[] YardTreeDepths = { 2.8f, 4.0f, 5.2f, 6.4f };
        private static readonly float[] YardDeepDepths = { 2.8f, 5.6f, 8.8f, 12.2f };

        // R46-A2 (01 #2 eastern bend + 07 foreground): Lush varied 2-3 tree backyard clusters alternating wide asymmetric
        // broadleaf oaks and crisp conical pines (zero smooth stacked-oval eucalypts in residential yards!).
        private void AddResidentialYardTrees()
        {
            if (_scene?.Buildings == null || _ground == null || _fields == null) return;
            int hubIdx = GodotQaShotPlan.FindCutaway(_scene.Buildings, _focus);
            var hub = hubIdx < 0 ? _focus : new Vector2(_scene.Buildings[hubIdx].X, _scene.Buildings[hubIdx].Z);
            const float maxDist2 = 1150f * 1150f;
            foreach (var b in _scene.Buildings)
            {
                if (!IsDetachedResidentialHouse(b, hub, maxDist2)) continue;
                float d2 = (b.X - hub.X) * (b.X - hub.X) + (b.Z - hub.Y) * (b.Z - hub.Y);
                float hLot = Hash2(b.X * 0.37f, b.Z * 0.37f), pocket = ValueNoise(b.X, b.Z, 44f);
                if (d2 < 180f * 180f)
                {
                    if (hLot < 0.38f) EmitYardTreeCluster(b.X, b.Z, b.YawRad, b.Depth * 0.5f, b.Width * 0.5f, true, false, (int)(hLot * 997f));
                    continue;
                }
                bool deepYard = HasDeepRearLawn(b.X, b.Z, b.YawRad, b.Depth * 0.5f);
                if (deepYard && hLot < 0.76f)
                    EmitYardTreeCluster(b.X, b.Z, b.YawRad, b.Depth * 0.5f, b.Width * 0.5f, true, true, (int)(hLot * 997f));
                else if (!deepYard && pocket > 0.36f && hLot < 0.48f)
                    EmitYardTreeCluster(b.X, b.Z, b.YawRad, b.Depth * 0.5f, b.Width * 0.5f, hLot < 0.22f, false, (int)(hLot * 997f));
            }
        }

        private bool HasDeepRearLawn(float bx, float bz, float yaw, float halfD)
        {
            float c = MathF.Cos(yaw), s = MathF.Sin(yaw), d = halfD + 9.5f;
            for (int end = -1; end <= 1; end += 2)
            {
                float px = bx + c * (end * d), pz = bz + s * (end * d);
                if (_fields.RoadEdgeDist(px, pz) >= 4.2f && !_fields.InsideScaledBuilding(px, pz, TreeBuildingClearM)) return true;
            }
            return false;
        }

        private void EmitYardTreeCluster(float bx, float bz, float yaw, float halfD, float halfW, bool mature, bool deepYard, int lotSeed)
        {
            float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
            int maxTrees = (deepYard || mature) ? 2 + (lotSeed & 1) : 1 + (lotSeed & 1);
            var depths = deepYard ? YardDeepDepths : YardTreeDepths;
            float minSep2 = deepYard ? 24f : 34f;
            int startSpot = lotSeed % YardTreeSpots.Length, placed = 0;
            float lastX = 1e9f, lastZ = 1e9f;
            foreach (float depth in depths)
                for (var si = 0; si < YardTreeSpots.Length; si++)
                {
                    if (placed >= maxTrees) return;
                    var (end, lat) = YardTreeSpots[(startSpot + si) % YardTreeSpots.Length];
                    float outD = end * (halfD + depth), latW = lat * (halfW + (deepYard ? 3.2f : 1.2f));
                    float x = bx + c * outD - s * latW + (Hash2(bx + si, bz + depth) - 0.5f) * 2.2f;
                    float z = bz + s * outD + c * latW + (Hash2(bz - si, bx - depth) - 0.5f) * 2.2f;
                    if ((x - lastX) * (x - lastX) + (z - lastZ) * (z - lastZ) < minSep2) continue;
                    if (_fields.InsideScaledBuilding(x, z, TreeBuildingClearM) || IsOnRoadOrSidewalk(x, z, 2.35f) || _carparkRect.HasPoint(new Vector2(x, z))) continue;
                    EmitYardTree(x, z, mature, oak: ((lotSeed + placed) & 1) == 0 || placed == 2);
                    lastX = x; lastZ = z; placed++;
                }
        }

        // Alternates wide asymmetric broadleaf oak (sx 1.25..1.48, sy 0.74..0.96) and conical pine -> zero oval crowns in 07!
        private void EmitYardTree(float x, float z, bool mature, bool oak)
        {
            float hJit = Hash2(x * 0.53f, z * 0.61f), wJit = Hash2(x * 0.91f + 1.3f, z * 0.37f), zJit = Hash2(z * 0.77f + 2.9f, x * 0.43f);
            int proto = oak ? EnsureWildBroadleafProto() : EnsureWildPineProto();
            var p = _protos[proto];
            float sy = oak ? (mature ? 0.78f + 0.18f * hJit : 0.74f + 0.18f * hJit) : (mature ? 1.04f + 0.30f * hJit : 0.96f + 0.28f * hJit);
            float sx = oak ? 1.25f + 0.23f * wJit : 0.88f + 0.18f * wJit;
            float sz = oak ? 1.06f + 0.28f * zJit : 0.86f + 0.18f * zJit;
            if (sy * p.BaseH > OpenZoneMaxH) { float k = OpenZoneMaxH / (sy * p.BaseH); sx *= k; sy *= k; sz *= k; }
            AddProp(proto, x, _ground.Sample(x, z), z, Hash2(x * 1.1f, z * 1.7f) * (2f * MathF.PI), sx, sy, sz);
        }

        private void EmitWildTree(float jx, float jz, int proto, bool roadside, bool mature = false)
        {
            var p = _protos[proto];
            float sy = mature   ? 1.35f + Hash2(jx * 0.5f, jz * 0.5f) * 0.45f
                     : roadside ? 0.85f + Hash2(jx * 0.5f, jz * 0.5f) * 0.50f
                                : 0.58f + Hash2(jx * 0.5f, jz * 0.5f) * 1.06f;
            float sx = 0.72f + Hash2(jx * 0.9f + 1f, jz * 0.3f) * 0.63f, sz = 0.72f + Hash2(jx * 0.4f, jz * 0.8f + 3f) * 0.63f;
            if (sy * p.BaseH > OpenZoneMaxH) { float k = OpenZoneMaxH / (sy * p.BaseH); sx *= k; sy *= k; sz *= k; }
            AddProp(proto, jx, _ground.Sample(jx, jz), jz, Hash2(jx * 1.1f, jz * 1.7f) * (2f * MathF.PI), sx, sy, sz);
        }

        // R45-A2 (PERF + 06 #12): Strictly capped to 1-2 companions MAX (3.0..11.0m, 0.55x..1.65x, oak/eucalypt/pine).
        private void EmitGroveCompanions(float cx, float cz, int streetProto, int maxCompanions = 2)
        {
            int n = Math.Min(maxCompanions, 1 + (int)(Hash2(cx * 3.3f, cz * 2.7f) * maxCompanions));
            for (var i = 0; i < n; i++)
            {
                float ang = Hash2(cx * (1.3f + i), cz * (2.1f - i)) * (2f * MathF.PI);
                float rad = 3.0f + Hash2(cz * (0.9f + i), cx * (1.7f + i)) * 8.0f;
                float gx = cx + MathF.Cos(ang) * rad, gz = cz + MathF.Sin(ang) * rad;
                if (!Clear(gx, gz)) continue;
                int proto = GroveSpecies(gx, gz, streetProto);
                var p = _protos[proto];
                float h = 0.55f + Hash2(gx * 0.5f, gz * 0.5f) * 1.10f;
                float wx = 0.68f + Hash2(gx * 0.8f, gz * 0.6f) * 0.62f, wz = 0.68f + Hash2(gz * 0.7f, gx * 0.9f) * 0.62f;
                if (h * p.BaseH > OpenZoneMaxH) { float k = OpenZoneMaxH / (h * p.BaseH); wx *= k; wz *= k; h *= k; }
                AddProp(proto, gx, _ground.Sample(gx, gz), gz, Hash2(gx, gz) * (2f * MathF.PI), wx, h, wz);
            }
        }

        // Pine / broad oak / tall slender eucalypt / street tree mix so every bushland grove has varied natural silhouettes.
        private int GroveSpecies(float x, float z, int streetProto)
        {
            float s = Hash2(x * 2.2f, z * 1.4f);
            if (s < 0.34f) return EnsureWildPineProto();
            if (s < 0.64f) return EnsureWildBroadleafProto();
            if (s < 0.88f) return EnsureSlenderEucalyptProto();
            return streetProto;
        }

        // ~42% conical dark pine, ~33% rounded broadleaf, ~25% GLB street tree, in coherent ~48 m stands.
        private int WildSpeciesProto(float x, float z, int streetProto)
        {
            float s = ValueNoise(x, z, 48f);
            if (s < 0.42f) return EnsureWildPineProto();
            if (s < 0.75f) return EnsureWildBroadleafProto();
            return streetProto;
        }

        private static float ValueNoise(float x, float z, float wavelength)
        {
            float u = x / wavelength, v = z / wavelength, xi = MathF.Floor(u), zi = MathF.Floor(v);
            float fx = u - xi, fz = v - zi, sx = fx * fx * (3f - 2f * fx), sz = fz * fz * (3f - 2f * fz);
            float a = Hash2(xi, zi), b = Hash2(xi + 1f, zi), c = Hash2(xi, zi + 1f), d = Hash2(xi + 1f, zi + 1f);
            return a + (b - a) * sx + ((c + (d - c) * sx) - (a + (b - a) * sx)) * sz;
        }

        private void AddCars(List<RawItem> items)
        {
            foreach (var it in items)
            {
                var proto = ResolveVehicle(it.Prefab, it.X, it.Z);
                if (proto < 0) { Skip(it.Prefab); continue; }
                var yaw = it.Yaw * Deg;
                var roadside = _fields.RoadEdgeDist(it.X, it.Z) <= 0.01f;
                var blocked = CarBlocked(it.X, it.Z, yaw, 0.95f, 2.35f, roadside);
                if (blocked != null) { Skip(blocked); continue; }
                Skip(roadside ? "kept-car-roadside" : "kept-car-lot");
                if (!roadside) AddDriveway(it.X, it.Z);
                AddProp(proto, it.X, it.Y, it.Z, yaw, 1f, 1f, 1f);
            }
        }

        // 9-point OBB test (centre, corners, edge midpoints): clear of buildings, and off the footpath band.
        private string CarBlocked(float x, float z, float yaw, float hx, float hz, bool roadside)
        {
            var buildingClear = roadside ? 1.25f : 0.55f;
            var walkClear = roadside ? 2.45f : 2.10f;
            float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
            for (var i = -1; i <= 1; i++)
            for (var j = -1; j <= 1; j++)
            {
                float lx = i * hx, lz = j * hz;
                var wx = x + lx * c + lz * s;
                var wz = z - lx * s + lz * c;
                if (_fields.InsideBuilding(wx, wz, buildingClear)) return roadside ? "car-building-roadside" : "car-building-lot";
                var edge = _fields.RoadEdgeDist(wx, wz);
                if (roadside ? edge > 0f && edge < walkClear : edge < walkClear) return roadside ? "car-walk-roadside" : "car-walk-lot";
            }
            return null;
        }
    }
}
