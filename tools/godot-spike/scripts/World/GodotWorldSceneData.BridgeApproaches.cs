// Follow the exported road's open ends when a bridge needs a raised approach above water.
using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldSceneData
    {
        private readonly Dictionary<Vector2, List<Vector2>> _bankRoads = new();
        internal readonly Dictionary<Vector2, List<Vector3>> BankRamps = new();

        private void ReadBankRoads(JsonElement roads)
        {
            if (roads.ValueKind != JsonValueKind.Array || RoadBridges.Count == 0) return;
            var banks = new Dictionary<int, List<Vector2>>();
            foreach (var bridge in RoadBridges)
            {
                if (!banks.TryGetValue(bridge.RoadId, out var ends)) banks[bridge.RoadId] = ends = new();
                ends.Add(bridge.Start); ends.Add(bridge.End);
            }
            foreach (var r in roads.EnumerateArray())
            {
                if (!banks.TryGetValue(GetInt(r, "id"), out var ends) || !r.TryGetProperty("points", out var points)) continue;
                if (points.ValueKind != JsonValueKind.Array || points.GetArrayLength() < 2) continue;
                ReadBankRoad(points, ends, false);
                ReadBankRoad(points, ends, true);
            }
        }

        private void ReadBankRoad(JsonElement points, List<Vector2> ends, bool reverse)
        {
            int n = points.GetArrayLength(), first = reverse ? n - 1 : 0;
            if (!TryRoadXZ(points[first], out var anchor)) return;
            foreach (var end in ends)
            {
                if (anchor.DistanceSquaredTo(end) > 0.5f) continue;
                var path = BankApproachPoints(end, points, reverse);
                if (!_bankRoads.TryGetValue(end, out var existing) || existing.Count < path.Count) _bankRoads[end] = path;
            }
        }

        private static List<Vector2> BankApproachPoints(Vector2 bank, JsonElement points, bool reverse)
        {
            // Enumerate forward once; indexing large JSON point arrays repeatedly is quadratic.
            var ordered = new List<Vector2>(points.GetArrayLength());
            foreach (var p in points.EnumerateArray())
                if (TryRoadXZ(p, out var xz)) ordered.Add(xz);
            if (reverse) ordered.Reverse();
            var path = new List<Vector2> { bank };
            float travelled = 0;
            foreach (var p in ordered)
            {
                float step = path[^1].DistanceTo(p);
                if (step < 3f) continue;
                path.Add(p);
                travelled += step;
                if (travelled >= 360f) break;
            }
            return path;
        }

        private static bool TryRoadXZ(JsonElement p, out Vector2 point)
        {
            point = default;
            if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 3 || !TryCoordinate(p[0], out var x) || !TryCoordinate(p[2], out var z)) return false;
            point = new(x, z); return true;
        }

        private float WaterLevel(Vector2 p, GodotInlandWater water)
        {
            if (water?.TrySample(p, out float authored) == true) return authored;
            if (!IsWater(p.X, p.Y)) return float.NegativeInfinity;
            var level = WaterY(p.X, p.Y, float.NegativeInfinity);
            return float.IsFinite(level) && level > -1000 ? level : float.NegativeInfinity;
        }

        private RoadCrossing ClearWater(RoadCrossing grounded, WorldTerrainSampler terrain, GodotInlandWater water)
        {
            int samples = Math.Max(1, Mathf.CeilToInt(grounded.Start.DistanceTo(grounded.End) / 0.5f));
            var girder = (grounded.End - grounded.Start).Normalized().Orthogonal() * grounded.Width * 0.345f;
            float minimum = float.NegativeInfinity;
            for (int i = 0; i <= samples; i++)
            {
                var p = grounded.Start.Lerp(grounded.End, i / (float)samples);
                float surface = MathF.Max(WaterLevel(p, water), MathF.Max(WaterLevel(p + girder, water), WaterLevel(p - girder, water)));
                minimum = MathF.Max(minimum, surface + GodotCrossingMesh.GirderDepth + 0.90f);
            }
            var a = grounded.A; var b = grounded.B;
            a.Y = MathF.Max(a.Y, minimum); b.Y = MathF.Max(b.Y, minimum);
            var span = grounded with { A = a, B = b };
            BuildBankRamp(span.Start, a.Y, grounded.A.Y, terrain, water);
            BuildBankRamp(span.End, b.Y, grounded.B.Y, terrain, water);
            return span;
        }

        private void BuildBankRamp(Vector2 start, float deck, float ground, WorldTerrainSampler terrain, GodotInlandWater water)
        {
            if (deck < ground + 0.06f || !_bankRoads.TryGetValue(start, out var road) || road.Count < 2) return;
            var path = new List<Vector3> { new(start.X, deck, start.Y) };
            float reach = 0f;
            for (int i = 1; i < road.Count; i++) reach += road[i].DistanceTo(road[i - 1]);
            var end = road[^1];
            float endY = terrain.SampleSurfaceMax(end.X, end.Y) + 0.19f;
            float descent = MathF.Max(0.075f, (deck - endY) / MathF.Max(1f, reach));
            float distance = 0;
            for (int i = 1; i < road.Count; i++)
            {
                distance += road[i].DistanceTo(road[i - 1]);
                float roadY = terrain.SampleSurfaceMax(road[i].X, road[i].Y) + 0.19f;
                float y = MathF.Max(roadY, MathF.Max(deck - distance * descent, WaterLevel(road[i], water) + 0.28f));
                var next = new Vector3(road[i].X, y, road[i].Y);
                path.Add(next);
                if (y <= roadY + 0.03f) break;
            }
            BankRamps[start] = path;
        }

        private bool HasDryReturn(Vector3 bank, WorldTerrainSampler terrain, GodotInlandWater water)
        {
            var point = new Vector2(bank.X,bank.Z);
            if (!BankRamps.TryGetValue(point,out var path))
                return MathF.Abs(bank.Y - terrain.SampleSurfaceMax(bank.X,bank.Z) - 0.19f) < 0.08f;
            var tip = path[^1];
            if (IsOpenWater(new(tip.X,tip.Z),terrain,water)
                || MathF.Abs(tip.Y-terrain.SampleSurfaceMax(tip.X,tip.Z)-0.19f) > 0.08f) return false;
            for (int i=1;i<path.Count;i++)
            {
                var rise = path[i]-path[i-1];
                if (MathF.Abs(rise.Y) > 0.16f * new Vector2(rise.X,rise.Z).Length()) return false;
            }
            return true;
        }

        private void IndexRaisedApproach(RoadCrossing span,Vector2 bank)
        {
            if (!BankRamps.TryGetValue(bank,out var path)) return;
            for (int i=1;i<path.Count;i++) IndexBridge(span with { A=path[i-1],B=path[i],IsApproach=true });
        }
    }
}
