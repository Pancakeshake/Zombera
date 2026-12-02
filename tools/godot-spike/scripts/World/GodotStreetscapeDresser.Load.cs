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
        private const float TreeRoadPadM = 2.95f;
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

        // 02: carry the street into the descending distance. Staggered roadside shade trees on open verges (no building
        // within 14 m) near the densest town cluster, so the canopy no longer drops away past the last shop.
        private void EmitDownhillRoadsideCanopy()
        {
            int hubIdx = GodotQaShotPlan.FindCutaway(_scene.Buildings, _focus);
            var hub = hubIdx < 0 ? _focus : new Vector2(_scene.Buildings[hubIdx].X, _scene.Buildings[hubIdx].Z);
            const float reachM = 350f, cellM = 16f;
            int cells = (int)(reachM / cellM);
            for (var ci = -cells; ci <= cells; ci++)
            for (var cj = -cells; cj <= cells; cj++)
            {
                float cx = hub.X + ci * cellM, cz = hub.Y + cj * cellM;
                if (Hash2(cx * 0.13f + 2.7f, cz * 0.11f - 1.3f) > 0.68f) continue; // rhythmic 10-18 m view gaps
                if (TryRoadsideVergePoint(cx, cz, cellM, out float tx, out float tz)) EmitRoadsideCanopyTree(tx, tz);
            }
        }

        // First point in the cell sitting on the outer road verge: RoadEdgeDist in [pad+1.2, ~5 m) (it saturates at 5.1,
        // so this band is the footpath edge), with no building within 14 m. One tree per 16 m cell keeps the verge open.
        private bool TryRoadsideVergePoint(float cx, float cz, float cellM, out float tx, out float tz)
        {
            const float lo = TreeRoadPadM + 1.2f, hi = 5.0f, step = 4f;
            for (float ox = 0f; ox < cellM; ox += step)
            for (float oz = 0f; oz < cellM; oz += step)
            {
                tx = cx + ox; tz = cz + oz;
                float d = _fields.RoadEdgeDist(tx, tz);
                if (d >= lo && d < hi && !_fields.InsideBuilding(tx, tz, 14f)) return true;
            }
            tx = tz = 0f;
            return false;
        }

        // Mature dark-green verge tree: broadleaf/pine mix, 1.05..1.55x height, 1.0..1.35x crown, seated on terrain.
        private void EmitRoadsideCanopyTree(float tx, float tz)
        {
            int proto = Hash2(tx * 1.7f, tz * 2.3f) < 0.5f ? EnsureWildBroadleafProto() : EnsureWildPineProto();
            var p = _protos[proto];
            float sy = 1.05f + Hash2(tx * 0.5f, tz * 0.5f) * 0.50f;
            float w = 1.00f + Hash2(tx * 0.9f + 1f, tz * 0.3f) * 0.35f;
            if (sy * p.BaseH > OpenZoneMaxH) { float k = OpenZoneMaxH / (sy * p.BaseH); w *= k; sy *= k; }
            AddProp(proto, tx, _ground.Sample(tx, tz), tz, Hash2(tx * 1.1f, tz * 1.7f) * (2f * MathF.PI), w, sy, w);
        }

        // Placement Y comes from the viewer's terrain; re-seat on the rendered terrain so trees and hedges never float.
        // shortcut: props on bridge decks drop to the ground below, fine while no placement file puts props on bridges.
        private RawFile[] Seat(RawFile[] files)
        {
            foreach (var f in files)
            {
                for (var i = 0; i < f.Items.Count; i++)
                {
                    var it = f.Items[i];
                    it.Y = SeatY(it.X, it.Y, it.Z);
                    f.Items[i] = it;
                }
                foreach (var line in f.Lines)
                    for (var k = 0; k < line.Points.Length; k++)
                        line.Points[k].Y = SeatY(line.Points[k].X, line.Points[k].Y, line.Points[k].Z);
            }
            return files;
        }

        private float SeatY(float x, float y, float z)
        {
            var g = _ground.Sample(x, z);
            if (MathF.Abs(g - y) > 1f) Skip(g < y ? "seat-was-floating" : "seat-was-sunk");
            return g;
        }

        private static RawFile[] ParseMany(string dir, string pattern)
        {
            var files = Directory.GetFiles(dir, pattern);
            Array.Sort(files, StringComparer.Ordinal);
            var result = new RawFile[files.Length];
            Parallel.For(0, files.Length, i => result[i] = ParseFile(files[i]));
            return result;
        }

        private static RawFile ParseFile(string path)
        {
            var file = new RawFile();
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            if (root.TryGetProperty("items", out var items))
                foreach (var e in items.EnumerateArray()) file.Items.Add(ParseItem(e));
            if (root.TryGetProperty("polylines", out var lines))
                foreach (var e in lines.EnumerateArray()) file.Lines.Add(ParseLine(e));
            return file;
        }

        private static RawItem ParseItem(JsonElement e) => new()
        {
            Prefab = Str(e, "prefab") ?? Str(e, "kind") ?? "",
            X = F(e, "x", 0), Y = F(e, "y", 0), Z = F(e, "z", 0), Yaw = F(e, "yaw", 0),
            Sx = F(e, "sx", 1), Sy = F(e, "sy", 1), Sz = F(e, "sz", 1),
        };

        private static RawLine ParseLine(JsonElement e)
        {
            var pts = new List<Vector3>();
            if (e.TryGetProperty("points", out var arr))
                foreach (var p in arr.EnumerateArray())
                    if (p.GetArrayLength() >= 3) pts.Add(new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle()));
            return new RawLine { Prefab = Str(e, "prefab") ?? Str(e, "kind") ?? "", Piece = F(e, "piece", 3f), Points = pts.ToArray() };
        }

        private static string Str(JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static float F(JsonElement e, string key, float fallback) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : fallback;

        private void AddPlain(List<RawItem> items)
        {
            foreach (var it in items)
            {
                var proto = Resolve(it.Prefab);
                if (proto < 0) { Skip(it.Prefab); continue; }
                AddProp(proto, it.X, it.Y, it.Z, it.Yaw * Deg, it.Sx, it.Sy, it.Sz);
                // shortcut: light sits above the post, not at the curved arm's tip; fine for pooled night fill light.
                if (_protos[proto].Name.Contains("StreetLamp", StringComparison.Ordinal))
                    LampHeads.Add(new Vector3(it.X, it.Y + _protos[proto].BaseH * it.Sy * 0.95f, it.Z));
            }
        }

        // Lamp head positions for the Forward+ director's night light pool.
        public List<Vector3> LampHeads { get; } = new();

        private void AddVegetation(List<RawItem> items, bool residential)
        {
            foreach (var it in items)
            {
                var proto = Resolve(it.Prefab);
                if (proto < 0) { Skip(it.Prefab); continue; }
                var p = _protos[proto];
                if (p.IsTree && (!residential || _fields.NearestLowBuildingH(it.X, it.Z, 28f, 12f) < 0)) { AddWildTree(it, proto); continue; }
                if (p.IsTree && _fields.RoadEdgeDist(it.X, it.Z) < TreeRoadPadM) { Skip(residential ? "tree-road-pad-city" : "tree-road-pad-wild"); continue; }
                if (p.IsTree && _carparkRect.HasPoint(new Vector2(it.X, it.Z))) { Skip("tree-carpark"); continue; }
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

        // R43-A2 (06 #13): Break diagonal hillside bands by scattering open-slope roadside trees +/-24m, skipping ~42%
        // of single trees into clear meadows, and replacing surviving slope trees with tight 2-4 tree bushland groves!
        private void AddWildTree(RawItem it, int streetProto)
        {
            bool open = _fields.RoadEdgeDist(it.X, it.Z) >= RoadSatM;
            float dFocus2 = (it.X - _focus.X) * (it.X - _focus.X) + (it.Z - _focus.Y) * (it.Z - _focus.Y);
            float jx, jz;
            if (open) { if (!OpenHillSeat(it.X, it.Z, out jx, out jz)) { Skip("wild-jitter-road"); return; } }
            else
            {
                if (_fields.NearestLowBuildingH(it.X, it.Z, 40f, 12f) < 0)
                {
                    if (!FeatheredKeep(WarpedClearingMask(it.X, it.Z), it.X * 2.9f + 5.1f, it.Z * 3.7f - 2.4f)) { Skip("wild-clearing-road"); return; }
                    if (dFocus2 > 220f * 220f && Hash2(it.X * 4.1f - 1.3f, it.Z * 3.3f + 2.7f) < 0.42f) { Skip("wild-slope-gap"); return; }
                    jx = it.X + (Hash2(it.X * 1.7f, it.Z * 0.9f) - 0.5f) * 48f;
                    jz = it.Z + (Hash2(it.Z * 1.3f, it.X * 2.1f) - 0.5f) * 48f;
                }
                else RoadsideJitter(it.X, it.Z, out jx, out jz);
            }
            if (!SeatClear(ref jx, ref jz, it.X, it.Z)) { Skip("wild-jitter-blocked"); return; }
            bool openSeated = _fields.RoadEdgeDist(jx, jz) >= RoadSatM;
            float mask = WarpedClearingMask(jx, jz);
            if (openSeated && !FeatheredKeep(mask, jx * 3.1f - 4.2f, jz * 2.6f + 7.7f)) { Skip("wild-clearing"); return; }
            if (openSeated && dFocus2 > 220f * 220f && Hash2(jx * 2.7f + 3.1f, jz * 1.9f - 4.3f) < 0.40f) { Skip("wild-slope-gap"); return; }
            EmitWildTree(jx, jz, WildSpeciesProto(jx, jz, streetProto), roadside: !openSeated);
            if (openSeated && (mask > 0.46f || dFocus2 > 220f * 220f)) EmitGroveCompanions(jx, jz, streetProto);
        }

        // Uniform-disk polar offset (angle, sqrt radius over 0..34 m) fills the row gaps evenly instead of clustering on
        // the square grid lines; 5 golden-angle retries each land a fresh sector so trees never re-form the contour rows.
        private bool OpenHillSeat(float x, float z, out float jx, out float jz)
        {
            float baseAng = Hash2(x * 1.3f, z * 0.7f) * (2f * MathF.PI);
            for (int i = 0; i < 5; i++)
            {
                float rad = 6f + MathF.Sqrt(Hash2(x * 1.9f + i * 4.1f, z * 1.1f - i * 2.3f)) * (OpenHillJitterM - 6f);
                float ang = baseAng + i * 2.39996323f; // golden angle: each retry lands a fresh sector, never the grid row
                jx = x + MathF.Cos(ang) * rad;
                jz = z + MathF.Sin(ang) * rad;
                if (Clear(jx, jz)) return true;
            }
            jx = x; jz = z;
            return false;
        }

        private void RoadsideJitter(float x, float z, out float jx, out float jz)
        {
            jx = x + (Hash2(x * 1.3f, z * 0.7f) - 0.5f) * 2f * RoadsideJitterM;
            jz = z + (Hash2(z * 1.9f + 4.1f, x * 1.1f - 2.3f) - 0.5f) * 2f * RoadsideJitterM;
        }

        // Smooth feathered taper over the clearing mask (smoothstep 0.24..0.68) with a 0.06 low floor so clearings read as
        // clean grassy meadows between organic bushland clusters instead of evenly-dotted lone hillside trees (06 #13).
        private static bool FeatheredKeep(float mask, float hx, float hz)
        {
            float keepProb = Mathf.Clamp((mask - 0.24f) / 0.44f, 0f, 1f);
            keepProb = MathF.Max(keepProb * keepProb * (3f - 2f * keepProb), 0.06f);
            return Hash2(hx, hz) <= keepProb;
        }

        // Domain-warped two-octave mask (90 m warp, rotated 70 m + 32 m octaves) so clearings undulate as organic
        // meadows instead of parallel contour bands (06). Returns ~[0,1).
        private float WarpedClearingMask(float x, float z)
        {
            float wx = x + (ValueNoise(x, z, 110f) - 0.5f) * 60f;
            float wz = z + (ValueNoise(z + 120f, x - 80f, 110f) - 0.5f) * 60f;
            const float c = 0.843f, s = 0.537f;  // ~32.5 deg: non-axis-aligned so bands can't align to the row grid
            float rx = wx * c - wz * s, rz = wx * s + wz * c;
            // dominant ~170 m band -> 85-150 m cross-slope meadows; the finer octave only varies their width
            float m = ValueNoise(rx, rz, 170f) * 0.70f + ValueNoise(rz + 50f, rx - 30f, 70f) * 0.30f;
            // Two non-axis-aligned rotated octaves (+37 deg, -58 deg) break the right-ridge diagonal strips (06 #9) into
            // varied-width organic groves stepping out into the central gap.
            const float ca = 0.7986f, sa = 0.6018f;   // +37 deg
            float ax = wx * ca - wz * sa, az = wx * sa + wz * ca;
            const float cb = 0.5299f, sb = -0.8480f;  // -58 deg
            float bx = wx * cb - wz * sb, bz = wx * sb + wz * cb;
            float ripple = (ValueNoise(ax, az, 95f) - 0.5f) * 0.22f + (ValueNoise(bx, bz, 55f) - 0.5f) * 0.16f;
            // Isotropic domain-warped lobe, not a directional sine plane-wave (the old cwave struck two
            // parallel diagonal ribbons up the right ridge, 06 #10): clearings now carve irregular cross-slope
            // patches of varied width that break both bands and bridge the central open gap (06 #9/#11).
            float cwave = ValueNoise(wx + ripple * 170f, wz - (m - 0.5f) * 130f, 92f);
            float crossBand = cwave * cwave;  // squared, still [0,1]: budget-neutral clearings, now warped so they never align into a stripe
            return Mathf.Clamp((m + ripple) * crossBand, 0f, 1f);
        }

        // Keep a jittered point off roads/carparks/buildings; try one alternate offset before giving up.
        private bool SeatClear(ref float jx, ref float jz, float ox, float oz)
        {
            if (Clear(jx, jz)) return true;
            jx = ox + (Hash2(oz * 2.1f, ox * 1.7f) - 0.5f) * 2f * WildJitterM;
            jz = oz + (Hash2(ox * 2.3f, oz * 1.9f) - 0.5f) * 2f * WildJitterM;
            return Clear(jx, jz);
        }

        private bool Clear(float x, float z) =>
            _fields.RoadEdgeDist(x, z) >= TreeRoadPadM && !_carparkRect.HasPoint(new Vector2(x, z)) && !_fields.InsideBuilding(x, z, 0.5f);

        // Both depth-ends (road-facing end is dropped by the RoadEdgeDist filter) x three lateral fractions
        // = rear-boundary + rear-corner candidate spots.
        private static readonly (float End, float Lat)[] YardTreeSpots =
            { (-1f, -0.85f), (-1f, 0f), (-1f, 0.85f), (1f, -0.85f), (1f, 0f), (1f, 0.85f) };
        // Rear-yard depth rings past the lot edge (halfD + 1.6..5.2 m): multiple rings so 4-6 trees still land
        // in every fenced backyard when the nearest ring clips a building or road (01 Defect #1 SE block).
        private static readonly float[] YardTreeDepths = { 1.6f, 2.8f, 4.0f, 5.2f };

        // R43-A2 (01 #3 & 06): Extended to 1150m so outer residential lots inside 01's right-hand road bend get mature
        // multi-species backyard clusters while keeping ~52% open lawns and wide height/species contrast (0.72x..1.58x).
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
                if (d2 < 220f * 220f)
                {
                    if (hLot < 0.38f) EmitYardTreeCluster(b.X, b.Z, b.YawRad, b.Depth * 0.5f, b.Width * 0.5f, mature: true, (int)(hLot * 997f));
                }
                else if (pocket > 0.34f && hLot < 0.54f)
                {
                    EmitYardTreeCluster(b.X, b.Z, b.YawRad, b.Depth * 0.5f, b.Width * 0.5f, mature: hLot < 0.24f, (int)(hLot * 997f));
                }
            }
        }

        private void EmitYardTreeCluster(float bx, float bz, float yaw, float halfD, float halfW, bool mature, int lotSeed)
        {
            float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
            int maxTrees = mature ? 2 + (lotSeed & 1) : 1 + (lotSeed & 1);
            int startSpot = lotSeed % YardTreeSpots.Length;
            float lastX = 1e9f, lastZ = 1e9f;
            int placed = 0;
            foreach (float depth in YardTreeDepths)
                for (var si = 0; si < YardTreeSpots.Length; si++)
                {
                    if (placed >= maxTrees) return;
                    var (end, lat) = YardTreeSpots[(startSpot + si) % YardTreeSpots.Length];
                    float outD = end * (halfD + depth), latW = lat * (halfW + 1.2f);
                    float x = bx + c * outD - s * latW + (Hash2(bx + si, bz + depth) - 0.5f) * 1.4f;
                    float z = bz + s * outD + c * latW + (Hash2(bz - si, bx - depth) - 0.5f) * 1.4f;
                    if ((x - lastX) * (x - lastX) + (z - lastZ) * (z - lastZ) < 27f) continue; // >= 5.2m spacing inside yard
                    if (_fields.InsideBuilding(x, z, 1.3f) || _fields.RoadEdgeDist(x, z) < 1.3f || _carparkRect.HasPoint(new Vector2(x, z))) continue;
                    EmitYardTree(x, z, mature);
                    lastX = x; lastZ = z; placed++;
                }
        }

        // Mixes compact 0.72x ornamental broadleaves, tall 1.48x slender eucalypts, and varied conical pines.
        private void EmitYardTree(float x, float z, bool mature)
        {
            float sp = Hash2(x * 1.37f + 2.1f, z * 1.73f - 1.4f);
            float hJit = Hash2(x * 0.53f, z * 0.61f), wJit = Hash2(x * 0.91f + 1.3f, z * 0.37f), zJit = Hash2(z * 0.77f + 2.9f, x * 0.43f);
            int proto = sp < 0.36f ? EnsureWildBroadleafProto() : sp < 0.74f ? EnsureSlenderEucalyptProto() : EnsureWildPineProto();
            var p = _protos[proto];
            float sy = sp < 0.36f ? (mature ? 0.86f + 0.30f * hJit : 0.72f + 0.28f * hJit)
                     : sp < 0.74f ? (mature ? 1.18f + 0.38f * hJit : 1.02f + 0.46f * hJit)
                                  : (mature ? 0.96f + 0.44f * hJit : 0.78f + 0.42f * hJit);
            float sx = sp < 0.36f ? 0.92f + 0.36f * wJit : sp < 0.74f ? 0.64f + 0.26f * wJit : 0.74f + 0.28f * wJit;
            float sz = sp < 0.36f ? 0.88f + 0.34f * zJit : sp < 0.74f ? 0.62f + 0.26f * zJit : 0.74f + 0.28f * zJit;
            if (sy * p.BaseH > OpenZoneMaxH) { float k = OpenZoneMaxH / (sy * p.BaseH); sx *= k; sy *= k; sz *= k; }
            AddProp(proto, x, _ground.Sample(x, z), z, Hash2(x * 1.1f, z * 1.7f) * (2f * MathF.PI), sx, sy, sz);
        }

        private void EmitWildTree(float jx, float jz, int proto, bool roadside, bool mature = false)
        {
            var p = _protos[proto];
            float sy = mature   ? 1.35f + Hash2(jx * 0.5f, jz * 0.5f) * 0.45f   // 1.35x..1.80x mature yard shade tree
                     : roadside ? 0.85f + Hash2(jx * 0.5f, jz * 0.5f) * 0.50f   // 0.85x..1.35x staggered roadside canopy
                                : 0.62f + Hash2(jx * 0.5f, jz * 0.5f) * 1.03f;  // 0.62x..1.65x hillside height
            float sx = 0.72f + Hash2(jx * 0.9f + 1f, jz * 0.3f) * 0.63f;        // 0.72x..1.35x crown
            float sz = 0.72f + Hash2(jx * 0.4f, jz * 0.8f + 3f) * 0.63f;
            if (sy * p.BaseH > OpenZoneMaxH) { float k = OpenZoneMaxH / (sy * p.BaseH); sx *= k; sy *= k; sz *= k; }
            AddProp(proto, jx, _ground.Sample(jx, jz), jz, Hash2(jx * 1.1f, jz * 1.7f) * (2f * MathF.PI), sx, sy, sz);
        }

        // R43-A2 (06 #13): Tight organic 2-4 tree multi-scale bushland grove (3.8..11.5m radius, 0.62x..1.58x, oak/eucalypt/pine).
        private void EmitGroveCompanions(float cx, float cz, int streetProto)
        {
            int n = 2 + (int)(Hash2(cx * 3.3f, cz * 2.7f) * 3f); // 2..4 companions
            for (var i = 0; i < n; i++)
            {
                float ang = Hash2(cx * (1.3f + i), cz * (2.1f - i)) * (2f * MathF.PI);
                float rad = 3.8f + Hash2(cz * (0.9f + i), cx * (1.7f + i)) * 7.7f; // tight 3.8..11.5m natural bushland pocket
                float gx = cx + MathF.Cos(ang) * rad, gz = cz + MathF.Sin(ang) * rad;
                if (!Clear(gx, gz)) continue;
                int proto = GroveSpecies(gx, gz, streetProto);
                var p = _protos[proto];
                float h = 0.62f + Hash2(gx * 0.5f, gz * 0.5f) * 0.96f; // 0.62x..1.58x
                float wx = 0.72f + Hash2(gx * 0.8f, gz * 0.6f) * 0.58f, wz = 0.72f + Hash2(gz * 0.7f, gx * 0.9f) * 0.58f;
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
