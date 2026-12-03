// Fit structural spans to the conditioned carriageways and the water and rock that are actually rendered.
using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldSceneData
    {
        private readonly List<RoadCrossing> _tunnelCuts = new();
        private readonly List<RoadCrossing> _openCuts = new();

        private bool TouchesApproach(LoadedWorldSimScene scene, Vector2 bank, Vector2 outward, float width)
        {
            var roads = scene.QueryPolylinesNear(bank.X, bank.Y, 55f);
            float limit = Mathf.Clamp(width * 0.3f, 1.6f, 3.4f);
            return NearAlignedRoad(roads, bank, outward, limit) && NearAlignedRoad(roads, bank + outward * 8f, outward, limit)
                && NearAlignedRoad(roads, bank + outward * 17f, outward, limit + 0.7f);
        }

        private static bool NearAlignedRoad(List<RoadPolyline> roads, Vector2 point, Vector2 axis, float maxOffset)
        {
            foreach (var road in roads)
            {
                var pts = road.pointsXZ;
                for (int i = 1; i < pts.Count; i++)
                {
                    var a = new Vector2(pts[i - 1].x, pts[i - 1].y);
                    var b = new Vector2(pts[i].x, pts[i].y);
                    var delta = b - a;
                    float len2 = delta.LengthSquared();
                    if (len2 < 0.04f || Mathf.Abs(delta.Dot(axis)) < 0.68f * Mathf.Sqrt(len2)) continue;
                    float t = Mathf.Clamp((point - a).Dot(delta) / len2, 0, 1);
                    if (point.DistanceSquaredTo(a + t * delta) <= maxOffset * maxOffset) return true;
                }
            }
            return false;
        }

        private bool HasApproaches(LoadedWorldSimScene scene, RoadCrossing s)
        {
            var axis = (s.End - s.Start).Normalized();
            return TouchesApproach(scene, s.Start, -axis, s.Width) && TouchesApproach(scene, s.End, axis, s.Width);
        }

        private bool IsOpenWater(Vector2 p, WorldTerrainSampler terrain, GodotInlandWater water)
        {
            float bed = terrain.Sample(p.X, p.Y);
            if (water.TrySample(p, out var y)) return y >= bed - 0.12f;
            return IsWater(p.X, p.Y) && WaterY(p.X, p.Y, float.NegativeInfinity) >= bed - 0.10f;
        }

        private bool HasChannel(RoadCrossing s, WorldTerrainSampler terrain, GodotInlandWater water)
        {
            var axis = (s.End - s.Start).Normalized(); var side = axis.Orthogonal();
            float wetWidth = MathF.Max(4f, s.Width * 0.56f);
            for (int i = 1; i < 10; i++)
            {
                var p = s.Start.Lerp(s.End, i / 10f);
                if (IsOpenWater(p, terrain, water) && IsOpenWater(p + side * wetWidth, terrain, water)
                    && IsOpenWater(p - side * wetWidth, terrain, water)) return true;
            }
            return false;
        }

        private void FitBridgeNetwork(LoadedWorldSimScene scene, GodotInlandWater water)
        {
            RoadBridges.RemoveAll(s => !HasApproaches(scene, s) || !HasChannel(s, scene.Terrain, water));
            if (scene.Polylines == null) return;
            foreach (var road in scene.Polylines)
            {
                if (road.isDirtTrack || road.widthMeters < 5f || road.pointsXZ.Count < 2) continue;
                FindChannelOnRoad(road, scene, water);
            }
        }

        private void FindChannelOnRoad(RoadPolyline road, LoadedWorldSimScene scene, GodotInlandWater water)
        {
            var pts = road.pointsXZ;
            Vector2? bank = null; bool wet = false;
            for (int i = 1; i < pts.Count; i++)
            {
                var a = new Vector2(pts[i - 1].x, pts[i - 1].y); var b = new Vector2(pts[i].x, pts[i].y);
                int steps = Math.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / 4f));
                for (int k = i == 1 ? 0 : 1; k <= steps; k++)
                {
                    var p = a.Lerp(b, k / (float)steps);
                    if (IsOpenWater(p, scene.Terrain, water)) { wet = true; continue; }
                    if (wet && bank.HasValue) TryAddRiverBridge(road, bank.Value, p, scene, water);
                    wet = false; bank = p;
                }
            }
        }

        private void TryAddRiverBridge(RoadPolyline road, Vector2 a, Vector2 b, LoadedWorldSimScene scene, GodotInlandWater water)
        {
            float length = a.DistanceTo(b);
            if (length < 7f || length > 145f) return;
            var mid = a.Lerp(b, 0.5f);
            foreach (var existing in RoadBridges)
                if (existing.Start.Lerp(existing.End, 0.5f).DistanceTo(mid) < MathF.Max(8f, road.widthMeters)) return;
            var span = new RoadCrossing(new(a.X, 0, a.Y), new(b.X, 0, b.Y), road.widthMeters, road.id,
                DoubleYellow: road.roadClass is RoadClass.Highway or RoadClass.Arterial);
            var roads = new List<RoadPolyline> { road };
            var axis = (b - a) / length;
            if (!NearAlignedRoad(roads, mid, axis, 1.3f) || !HasApproaches(scene, span) || !HasChannel(span, scene.Terrain, water)) return;
            float grade = MathF.Abs(scene.Terrain.Sample(a.X, a.Y) - scene.Terrain.Sample(b.X, b.Y)) / length;
            if (grade > 0.14f) return;
            RoadBridges.Add(span);
            _bankRoads[a] = ConditionedApproach(road, a, -axis);
            _bankRoads[b] = ConditionedApproach(road, b, axis);
        }

        private static List<Vector2> ConditionedApproach(RoadPolyline road, Vector2 bank, Vector2 outward)
        {
            var points = road.pointsXZ;
            int closest = 0;
            var best = float.PositiveInfinity;
            for (int i = 0; i < points.Count; i++)
            {
                var point = new Vector2(points[i].x, points[i].y);
                float distance = point.DistanceSquaredTo(bank);
                if (distance >= best) continue;
                closest = i; best = distance;
            }
            var after = points[Math.Min(points.Count - 1, closest + 1)];
            var before = points[Math.Max(0, closest - 1)];
            int step = new Vector2(after.x - before.x, after.y - before.y).Dot(outward) >= 0f ? 1 : -1;
            var path = new List<Vector2> { bank };
            for (int i = closest; i >= 0 && i < points.Count; i += step)
            {
                var point = new Vector2(points[i].x, points[i].y);
                if ((point - bank).Dot(outward) <= 0f || point.DistanceSquaredTo(path[^1]) < 4f) continue;
                path.Add(point);
                if (point.DistanceSquaredTo(bank) > 360f * 360f) break;
            }
            return path;
        }

        private void FitTunnelNetwork(LoadedWorldSimScene scene)
        {
            _tunnelCuts.Clear();
            _openCuts.Clear();
            scene.TunnelTrafficLinks.Clear();
            for (int i = RoadTunnels.Count - 1; i >= 0; i--)
            {
                var raw = RoadTunnels[i];
                var span = GroundBanks(raw, scene.Terrain);
                if (!HasApproaches(scene, span) || !TryCoveredPortal(span, scene.Terrain, false, out var a)
                    || !TryCoveredPortal(span, scene.Terrain, true, out var b))
                { RoadTunnels.RemoveAt(i); continue; }
                var fitted = span with { A = a, B = b };
                RoadTunnels[i] = fitted;
                _tunnelCuts.Add(span);
                AddTunnelTrafficLink(scene, span);
                IndexCutApproach(fitted.Start, a, span.A, span);
                IndexCutApproach(fitted.End, b, span.B, span);
            }
        }

        private static void AddTunnelTrafficLink(LoadedWorldSimScene scene, RoadCrossing span)
        {
            int segments = Math.Max(1, Mathf.CeilToInt(span.Start.DistanceTo(span.End) / 16f));
            var link = new RoadPolyline
            {
                id = int.MinValue + scene.TunnelTrafficLinks.Count,
                roadClass = RoadClass.Highway,
                widthMeters = span.Width,
                pointsXZ = new List<UnityEngine.Vector2>(segments + 1),
                profileY = new List<float>(segments + 1)
            };
            for (int k = 0; k <= segments; k++)
            {
                var p = span.A.Lerp(span.B, k / (float)segments);
                link.pointsXZ.Add(new(p.X, p.Z)); link.profileY.Add(p.Y);
            }
            scene.TunnelTrafficLinks.Add(link);
        }

        private void IndexCutApproach(Vector2 key, Vector3 collar, Vector3 road, RoadCrossing span)
        {
            BankRamps[key] = new List<Vector3> { collar, road };
            var cutting = span with { A = collar, B = road, IsApproach = true };
            _openCuts.Add(cutting);
            IndexBridge(cutting);
        }

        private static bool TryCoveredPortal(RoadCrossing span, WorldTerrainSampler terrain, bool reverse, out Vector3 result)
        {
            var a = reverse ? span.B : span.A; var b = reverse ? span.A : span.B;
            var axis = (span.End - span.Start).Normalized();
            var side = axis.Orthogonal() * span.Width * 0.47f;
            float length = span.Start.DistanceTo(span.End);
            for (float s = 2f; s <= MathF.Min(100f, length * 0.33f); s += 2f)
            {
                var p = a.Lerp(b, s / length);
                float center = terrain.Sample(p.X, p.Z) - p.Y;
                float left = terrain.Sample(p.X + side.X, p.Z + side.Y) - p.Y;
                float right = terrain.Sample(p.X - side.X, p.Z - side.Y) - p.Y;
                if (center < 5.9f || MathF.Min(left, right) < 2.6f) continue;
                result = p; return true;
            }
            result = default; return false;
        }
    }
}
