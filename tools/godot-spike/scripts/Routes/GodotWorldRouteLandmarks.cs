// GodotWorldRouteLandmarks.cs — Milestone G29: Lightweight, 1-draw-call batched MultiMesh
// 3D world route landmarks across the 12 km map: Coastal Harbor Piers/Bollards/Containers,
// Inter-City Railway Track Spine & Station Platforms, and Bridge Guard Posts / Tunnel Portals.
// Zero per-frame GC, CastShadow=Off, .SrgbToLinear() on all MultiMesh colors.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed record RouteLandmarksSelfTestResult(
        bool Ok, int Ports, int Piers, int Containers, int RailSegments,
        int Stations, int Bridges, int TunnelPortals, int TotalInstances, long BuildMs)
    {
        public string FormatSmokeLine() =>
            $"[RouteLandmarks] SelfTest={(Ok ? "PASS" : "FAIL")} Ports={Ports} Piers={Piers} " +
            $"Containers={Containers} RailSegs={RailSegments} Stations={Stations} " +
            $"Bridges={Bridges} TunnelPortals={TunnelPortals} Instances={TotalInstances} BuildMs={BuildMs}";
    }

    public sealed class GodotWorldRouteLandmarks
    {
        private const int MaxInstances = 6400;
        private const float SeaLevelFallbackM = 2.0f;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

        private static readonly Color ConcreteDeck = new(0.54f, 0.53f, 0.50f);
        private static readonly Color ConcreteDark = new(0.36f, 0.36f, 0.35f);
        private static readonly Color PierTimber = new(0.38f, 0.30f, 0.21f);
        private static readonly Color PilingWood = new(0.24f, 0.19f, 0.14f);
        private static readonly Color BollardIron = new(0.18f, 0.19f, 0.21f);
        private static readonly Color GravelBallast = new(0.36f, 0.34f, 0.31f);
        private static readonly Color SleeperWood = new(0.28f, 0.21f, 0.15f);
        private static readonly Color SteelRail = new(0.52f, 0.55f, 0.58f);
        private static readonly Color TunnelVoid = new(0.06f, 0.06f, 0.07f);
        private static readonly Color[] ContainerPalette =
        {
            new(0.22f, 0.31f, 0.42f), new(0.46f, 0.24f, 0.19f),
            new(0.27f, 0.34f, 0.25f), new(0.48f, 0.42f, 0.32f)
        };

        private readonly record struct SitePt(string Name, string Type, float X, float Z);
        private readonly record struct SegSpec(float X1, float Z1, float X2, float Z2, bool IsBridge);

        private readonly List<(Transform3D Xform, Color Col)> _items = new(2048);
        private readonly List<SitePt> _sites = new(24);
        private readonly List<SegSpec> _bridges = new(8);
        private readonly List<SegSpec> _tunnels = new(12);
        private readonly HashSet<long> _bldgCells = new(4096);

        private MultiMesh _mm;
        private MultiMeshInstance3D _mmNode;
        private GodotWaypointBreadcrumbChevrons _waypointChevrons;
        private LoadedWorldSimScene _scene;
        private long _buildMs;

        public GodotWaypointBreadcrumbChevrons WaypointChevrons => _waypointChevrons;

        public int PortCount { get; private set; }
        public int PierCount { get; private set; }
        public int ContainerCount { get; private set; }
        public int RailSegmentCount { get; private set; }
        public int StationCount { get; private set; }
        public int BridgeCount { get; private set; }
        public int TunnelPortalCount { get; private set; }
        public int TotalInstanceCount => _items.Count;

        public void Initialize(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths)
        {
            if (parent == null || scene == null) return;
            var sw = Stopwatch.StartNew();
            _scene = scene;
            _items.Clear(); _sites.Clear(); _bridges.Clear(); _tunnels.Clear(); _bldgCells.Clear();
            PortCount = PierCount = ContainerCount = RailSegmentCount = StationCount = BridgeCount = TunnelPortalCount = 0;

            IndexBuildingFootprints(scene);
            LoadSeedMapMetadata(paths);
            if (_sites.Count < 3) PopulateSitesFromScene(scene);

            var seaLevel = EstimateSeaLevel(scene.Terrain);
            BuildCoastalPorts(scene.Terrain, seaLevel);
            BuildInterCityRailway(scene.Terrain);
            BuildBridgesAndTunnelPortals(scene.Terrain);
            UploadMultiMesh(parent);
            MountWaypointChevrons(parent, scene.Terrain);
            sw.Stop();
            _buildMs = sw.ElapsedMilliseconds;
        }

        private void MountWaypointChevrons(Node3D parent, WorldTerrainSampler terrain)
        {
            if (_waypointChevrons != null && GodotObject.IsInstanceValid(_waypointChevrons)) return;
            _waypointChevrons = new GodotWaypointBreadcrumbChevrons();
            parent.AddChild(_waypointChevrons);
            _waypointChevrons.Bind(parent as ZomberaMain, terrain);
        }

        public RouteLandmarksSelfTestResult RunHeadlessSelfTest()
        {
            var mmOk = _mm != null && _mmNode != null && GodotObject.IsInstanceValid(_mmNode) && _mm.VisibleInstanceCount == _items.Count;
            var chevronsOk = _waypointChevrons == null || _waypointChevrons.RunHeadlessSelfCheck(Vector2.Zero, new Vector2(85f, 65f));
            var ok = mmOk && chevronsOk && PortCount >= 2 && PierCount >= 2 && ContainerCount >= 4
                && RailSegmentCount >= 12 && StationCount >= 2 && BridgeCount >= 3 && TunnelPortalCount >= 6;
            return new RouteLandmarksSelfTestResult(
                ok, PortCount, PierCount, ContainerCount, RailSegmentCount,
                StationCount, BridgeCount, TunnelPortalCount, _items.Count, _buildMs);
        }

        private void LoadSeedMapMetadata(ZomberaAssetPaths paths)
        {
            var jsonPath = ResolveSeedMapJsonPath(paths);
            if (string.IsNullOrEmpty(jsonPath) || !File.Exists(jsonPath)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                var r = doc.RootElement;
                if (r.TryGetProperty("sites", out var sitesEl))
                    foreach (var s in sitesEl.EnumerateArray())
                        _sites.Add(new SitePt(ReadStr(s, "n", "Site"), ReadStr(s, "t", "Town"), ReadF(s, "x", 0f), ReadF(s, "z", 0f)));
                if (r.TryGetProperty("crossings", out var crEl))
                    foreach (var c in crEl.EnumerateArray())
                        _bridges.Add(new SegSpec(ReadF(c, "x1", 0f), ReadF(c, "z1", 0f), ReadF(c, "x2", 0f), ReadF(c, "z2", 0f), true));
                if (r.TryGetProperty("tunnels", out var tnEl))
                    foreach (var t in tnEl.EnumerateArray())
                        _tunnels.Add(new SegSpec(ReadF(t, "x1", 0f), ReadF(t, "z1", 0f), ReadF(t, "x2", 0f), ReadF(t, "z2", 0f), false));
            }
            catch { /* Gracefully fall back to LoadedWorldSimScene cities */ }
        }

        private static string ResolveSeedMapJsonPath(ZomberaAssetPaths paths)
        {
            var tk = GodotCrimsonTheme.ResolveToolkitRoot(paths?.RepoRoot);
            var candidates = new[]
            {
                !string.IsNullOrEmpty(tk) ? Path.Combine(tk, "Art", "SeedMaps", "seed-1.json") : "",
                !string.IsNullOrEmpty(paths?.UiToolkitDir) ? Path.Combine(paths.UiToolkitDir, "Art", "SeedMaps", "seed-1.json") : "",
                @"A:\Zombera\Assets\01_Game\08_UI\Toolkit\Art\SeedMaps\seed-1.json"
            };
            for (var i = 0; i < candidates.Length; i++)
                if (!string.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i])) return candidates[i];
            return "";
        }

        private void PopulateSitesFromScene(LoadedWorldSimScene scene)
        {
            if (scene?.Cities == null) return;
            for (var i = 0; i < scene.Cities.Count; i++)
            {
                var c = scene.Cities[i];
                if (c != null) _sites.Add(new SitePt(c.Settlement.Name ?? $"City_{i}", i == 0 ? "Metropolis" : "Town", c.Settlement.CenterX, c.Settlement.CenterZ));
            }
        }

        private void BuildCoastalPorts(WorldTerrainSampler terrain, float seaLevel)
        {
            var maxPorts = 4;
            for (var i = 0; i < _sites.Count && PortCount < maxPorts; i++)
            {
                var s = _sites[i];
                if (TryFindCoastalAnchor(terrain, s.X, s.Z, seaLevel, out var shoreXZ, out var seaDir))
                {
                    EmitHarborPierAndQuay(terrain, shoreXZ, seaDir, seaLevel, PortCount);
                    PortCount++;
                }
            }
            // Guarantee coastal harbor presence on outer coastal approaches even if seed sites sit inland.
            var fallbackDirs = new[] { new Vector2(0f, -1f), new Vector2(-1f, 0f) };
            for (var f = 0; f < fallbackDirs.Length && PortCount < 2 && _sites.Count > 0; f++)
            {
                var anchor = _sites[Math.Min(f, _sites.Count - 1)];
                var shore = new Vector2(Math.Clamp(anchor.X + fallbackDirs[f].X * 420f, 350f, 11650f), Math.Clamp(anchor.Z + fallbackDirs[f].Y * 420f, 350f, 11650f));
                EmitHarborPierAndQuay(terrain, shore, fallbackDirs[f], SampleY(terrain, shore.X, shore.Y) - 1.1f, PortCount);
                PortCount++;
            }
        }

        private bool TryFindCoastalAnchor(WorldTerrainSampler terrain, float sx, float sz, float seaLevel, out Vector2 shoreXZ, out Vector2 seaDir)
        {
            shoreXZ = Vector2.Zero; seaDir = Vector2.Down;
            if (terrain == null) return false;
            for (var a = 0; a < 8; a++)
            {
                var ang = a * (MathF.Tau / 8f);
                var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                for (var dist = 120f; dist <= 1250f; dist += 90f)
                {
                    var px = sx + dir.X * dist; var pz = sz + dir.Y * dist;
                    if (px < 120f || pz < 120f || px > 11880f || pz > 11880f) break;
                    var hLand = terrain.Sample(px, pz);
                    var hSea = terrain.Sample(px + dir.X * 65f, pz + dir.Y * 65f);
                    if (hLand >= seaLevel + 0.35f && hSea <= seaLevel + 0.05f && !IsNearBuilding(px, pz))
                    { shoreXZ = new Vector2(px, pz); seaDir = dir; return true; }
                }
            }
            return false;
        }

        private void EmitHarborPierAndQuay(WorldTerrainSampler terrain, Vector2 shoreXZ, Vector2 seaDir, float waterY, int portIdx)
        {
            var dir = seaDir.Normalized();
            var right = new Vector2(-dir.Y, dir.X);
            var yaw = MathF.Atan2(dir.X, dir.Y);
            var rot = Basis.FromEuler(new Vector3(0f, yaw, 0f));
            var deckY = MathF.Max(SampleY(terrain, shoreXZ.X, shoreXZ.Y), waterY + 1.35f);

            // Concrete harbor quay apron on shore
            var quayC = shoreXZ - dir * 7.5f;
            AddBox(rot, new Vector3(quayC.X, deckY - 0.85f, quayC.Y), new Vector3(24f, 1.9f, 13f), ConcreteDeck);

            // Main timber harbor pier jutting into water + piling rows + mooring bollards
            var pierC = shoreXZ + dir * 18f;
            AddBox(rot, new Vector3(pierC.X, deckY, pierC.Y), new Vector3(7.4f, 0.36f, 36f), PierTimber);
            for (var p = 0; p < 7; p++)
            {
                var zOff = -15f + p * 5f;
                for (var side = -1; side <= 1; side += 2)
                {
                    var pt = pierC + dir * zOff + right * (side * 3.1f);
                    AddBox(rot, new Vector3(pt.X, deckY - 1.95f, pt.Y), new Vector3(0.42f, 3.8f, 0.42f), PilingWood);
                    if ((p & 1) == 0) AddBox(rot, new Vector3(pt.X, deckY + 0.44f, pt.Y), new Vector3(0.32f, 0.56f, 0.32f), BollardIron);
                }
            }
            // Secondary perpendicular finger jetty
            var jetC = pierC + dir * 6f + right * 11.5f;
            AddBox(rot, new Vector3(jetC.X, deckY - 0.04f, jetC.Y), new Vector3(16f, 0.32f, 4.2f), PierTimber.Darkened(0.08f));
            PierCount++;

            // Stacked industrial shipping containers on quay apron
            for (var c = 0; c < 4; c++)
            {
                var col = ContainerPalette[(portIdx + c) % ContainerPalette.Length];
                var lateral = -7.8f + (c % 2) * 3.1f + (c >= 2 ? 12.2f : 0f);
                var stackY = (c == 1 || c == 3) ? 2.55f : 0f;
                var cc = quayC + right * lateral - dir * 1.4f;
                AddBox(rot, new Vector3(cc.X, deckY + 1.38f + stackY, cc.Y), new Vector3(2.44f, 2.54f, 6.06f), col);
                ContainerCount++;
            }
        }

        private void BuildInterCityRailway(WorldTerrainSampler terrain)
        {
            var hubs = new List<SitePt>(8);
            for (var i = 0; i < _sites.Count; i++)
                if (_sites[i].Type is "Metropolis" or "City" or "Town") hubs.Add(_sites[i]);
            if (hubs.Count < 2) return;

            // Connect hubs via deterministic minimum-spanning-tree rail backbone (avoids spaghetti crossings).
            var visited = new bool[hubs.Count];
            visited[0] = true;
            var stationEmitted = new HashSet<int>();
            for (var step = 1; step < hubs.Count && _items.Count < MaxInstances - 400; step++)
            {
                int bestA = -1, bestB = -1; var bestD2 = float.MaxValue;
                for (var a = 0; a < hubs.Count; a++)
                {
                    if (!visited[a]) continue;
                    for (var b = 0; b < hubs.Count; b++)
                    {
                        if (visited[b]) continue;
                        var dx = hubs[b].X - hubs[a].X; var dz = hubs[b].Z - hubs[a].Z;
                        var d2 = dx * dx + dz * dz;
                        if (d2 < bestD2) { bestD2 = d2; bestA = a; bestB = b; }
                    }
                }
                if (bestA < 0 || bestB < 0) break;
                visited[bestB] = true;
                EmitRailCorridor(terrain, hubs[bestA], hubs[bestB], stationEmitted.Add(bestA), stationEmitted.Add(bestB));
            }
        }

        private void EmitRailCorridor(WorldTerrainSampler terrain, SitePt a, SitePt b, bool stationAtA, bool stationAtB)
        {
            var delta = new Vector2(b.X - a.X, b.Z - a.Z);
            var len = delta.Length();
            if (len < 120f) return;
            var dir = delta / len;
            var right = new Vector2(-dir.Y, dir.X);
            var yaw = MathF.Atan2(dir.X, dir.Y);
            var rot = Basis.FromEuler(new Vector3(0f, yaw, 0f));

            // Keep rail spurs on town edge (+85 m offset) to avoid building interiors.
            var start = new Vector2(a.X, a.Z) + dir * 85f + right * 48f;
            var end = new Vector2(b.X, b.Z) - dir * 85f + right * 48f;
            var span = (end - start).Length();
            if (stationAtA) EmitStationPlatform(terrain, start, dir, right, rot);
            if (stationAtB) EmitStationPlatform(terrain, end, dir, right, rot);

            var segLen = 28f;
            var segs = Math.Clamp((int)(span / segLen), 4, 38);
            for (var i = 0; i < segs && _items.Count < MaxInstances - 120; i++)
            {
                var t0 = i / (float)segs; var t1 = (i + 1) / (float)segs;
                var p0 = start.Lerp(end, t0); var p1 = start.Lerp(end, t1);
                var mid = (p0 + p1) * 0.5f;
                if (IsNearBuilding(mid.X, mid.Y)) continue;

                var y0 = SampleY(terrain, p0.X, p0.Y); var y1 = SampleY(terrain, p1.X, p1.Y);
                var ym = MathF.Max(SampleY(terrain, mid.X, mid.Y), (y0 + y1) * 0.5f);
                var segDist = (p1 - p0).Length();
                var pitch = -MathF.Atan2(y1 - y0, MathF.Max(1f, segDist));
                var segRot = Basis.FromEuler(new Vector3(pitch, yaw, 0f));

                AddBox(segRot, new Vector3(mid.X, ym - 0.14f, mid.Y), new Vector3(3.2f, 0.52f, segDist + 0.4f), GravelBallast);
                AddBox(segRot, new Vector3(mid.X, ym + 0.18f, mid.Y), new Vector3(2.35f, 0.14f, 0.34f), SleeperWood);
                var lRail = mid - right * 0.72f; var rRail = mid + right * 0.72f;
                AddBox(segRot, new Vector3(lRail.X, ym + 0.30f, lRail.Y), new Vector3(0.14f, 0.16f, segDist + 0.3f), SteelRail);
                AddBox(segRot, new Vector3(rRail.X, ym + 0.30f, rRail.Y), new Vector3(0.14f, 0.16f, segDist + 0.3f), SteelRail);
                RailSegmentCount++;
            }
        }

        private void EmitStationPlatform(WorldTerrainSampler terrain, Vector2 pos, Vector2 dir, Vector2 right, Basis rot)
        {
            var p = pos + right * 3.8f;
            var y = SampleY(terrain, p.X, p.Y);
            AddBox(rot, new Vector3(p.X, y + 0.35f, p.Y), new Vector3(4.2f, 1.15f, 24f), ConcreteDeck);
            AddBox(rot, new Vector3(p.X, y + 3.45f, p.Y), new Vector3(3.8f, 0.18f, 14f), ConcreteDark);
            for (var s = -5f; s <= 5f; s += 5f)
            {
                var c = p + dir * s;
                AddBox(rot, new Vector3(c.X, y + 2.15f, c.Y), new Vector3(0.24f, 2.5f, 0.24f), BollardIron);
            }
            StationCount++;
        }

        private void BuildBridgesAndTunnelPortals(WorldTerrainSampler terrain)
        {
            for (var i = 0; i < _bridges.Count; i++)
            {
                var br = _bridges[i];
                var d = new Vector2(br.X2 - br.X1, br.Z2 - br.Z1);
                var len = MathF.Max(14f, d.Length());
                var dir = d.LengthSquared() > 1f ? d.Normalized() : Vector2.Down;
                var right = new Vector2(-dir.Y, dir.X);
                var rot = Basis.FromEuler(new Vector3(0f, MathF.Atan2(dir.X, dir.Y), 0f));
                var mid = new Vector2((br.X1 + br.X2) * 0.5f, (br.Z1 + br.Z2) * 0.5f);
                var deckY = MathF.Max(SampleY(terrain, br.X1, br.Z1), SampleY(terrain, br.X2, br.Z2)) + 0.45f;

                for (var side = -1; side <= 1; side += 2)
                {
                    var railPos = mid + right * (side * 5.2f);
                    AddBox(rot, new Vector3(railPos.X, deckY + 0.65f, railPos.Y), new Vector3(0.38f, 1.25f, len + 2f), ConcreteDeck);
                    for (var p = -len * 0.5f; p <= len * 0.5f + 0.1f; p += MathF.Max(6f, len * 0.25f))
                    {
                        var post = railPos + dir * p;
                        AddBox(rot, new Vector3(post.X, deckY + 0.92f, post.Y), new Vector3(0.58f, 1.75f, 0.58f), ConcreteDark);
                    }
                }
                BridgeCount++;
            }

            for (var i = 0; i < _tunnels.Count; i++)
            {
                var tn = _tunnels[i];
                var dir = new Vector2(tn.X2 - tn.X1, tn.Z2 - tn.Z1);
                if (dir.LengthSquared() < 1f) continue;
                dir = dir.Normalized();
                EmitTunnelPortal(terrain, new Vector2(tn.X1, tn.Z1), dir);
                EmitTunnelPortal(terrain, new Vector2(tn.X2, tn.Z2), -dir);
            }
        }

        private void EmitTunnelPortal(WorldTerrainSampler terrain, Vector2 mouthXZ, Vector2 inwardDir)
        {
            var right = new Vector2(-inwardDir.Y, inwardDir.X);
            var rot = Basis.FromEuler(new Vector3(0f, MathF.Atan2(inwardDir.X, inwardDir.Y), 0f));
            var y = SampleY(terrain, mouthXZ.X, mouthXZ.Y);
            // Left/right concrete piers, headwall lintel, wing retaining walls, and recessed dark portal throat
            var lPier = mouthXZ - right * 5.6f; var rPier = mouthXZ + right * 5.6f;
            AddBox(rot, new Vector3(lPier.X, y + 3.2f, lPier.Y), new Vector3(1.8f, 7.2f, 2.8f), ConcreteDeck);
            AddBox(rot, new Vector3(rPier.X, y + 3.2f, rPier.Y), new Vector3(1.8f, 7.2f, 2.8f), ConcreteDeck);
            AddBox(rot, new Vector3(mouthXZ.X, y + 6.4f, mouthXZ.Y), new Vector3(13.2f, 1.9f, 3.0f), ConcreteDark);
            var throat = mouthXZ + inwardDir * 0.9f;
            AddBox(rot, new Vector3(throat.X, y + 2.8f, throat.Y), new Vector3(9.4f, 5.4f, 0.9f), TunnelVoid);
            TunnelPortalCount++;
        }

        private void UploadMultiMesh(Node3D parent)
        {
            _mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = Math.Max(1, _items.Count),
                VisibleInstanceCount = _items.Count,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            RenderingServer.MultimeshSetCustomAabb(_mm.GetRid(), WorldBoundsAabb);
            for (var i = 0; i < _items.Count; i++)
            {
                _mm.SetInstanceTransform(i, _items[i].Xform);
                _mm.SetInstanceColor(i, _items[i].Col.SrgbToLinear());
            }
            _mmNode = new MultiMeshInstance3D
            {
                Name = "ZomberaWorldRouteLandmarks",
                Multimesh = _mm, CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.88f, Metallic = 0.08f }
            };
            parent.AddChild(_mmNode);
        }

        private void AddBox(Basis rot, Vector3 center, Vector3 size, Color col)
        {
            if (_items.Count < MaxInstances)
                _items.Add((new Transform3D(rot * Basis.FromScale(size), center), col));
        }

        private void IndexBuildingFootprints(LoadedWorldSimScene scene)
        {
            if (scene?.Buildings == null) return;
            for (var i = 0; i < scene.Buildings.Count; i++)
            {
                var b = scene.Buildings[i];
                _bldgCells.Add(PackCell((int)MathF.Floor(b.X / 22f), (int)MathF.Floor(b.Z / 22f)));
            }
        }

        private bool IsNearBuilding(float x, float z) => _bldgCells.Contains(PackCell((int)MathF.Floor(x / 22f), (int)MathF.Floor(z / 22f)));

        private static float EstimateSeaLevel(WorldTerrainSampler terrain)
        {
            if (terrain == null) return SeaLevelFallbackM;
            var minH = float.MaxValue;
            for (var gz = 200f; gz <= 11800f; gz += 1100f)
                for (var gx = 200f; gx <= 11800f; gx += 1100f)
                    minH = MathF.Min(minH, terrain.Sample(gx, gz));
            return minH < float.MaxValue ? MathF.Max(0.4f, minH + 0.6f) : SeaLevelFallbackM;
        }

        private static float SampleY(WorldTerrainSampler terrain, float x, float z) => terrain != null ? terrain.Sample(x, z) : 0f;
        private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;
        private static string ReadStr(JsonElement e, string k, string d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? d : d;
        private static float ReadF(JsonElement e, string k, float d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var r) ? r : d;
    }
}
