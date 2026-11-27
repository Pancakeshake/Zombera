using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     A10 round 1: a bore is only kept when real rock is over it. Coverage and grade tunnels are merged per
    ///     road, then a bore shorter than 150 m, without 25 m of rock over 80% of its length, or with another road
    ///     crossing or joining inside it is dropped, so the road takes a cut instead.
    /// </summary>
    public static partial class MountainTunnelScanner
    {
        public const float BoreMinCoverMeters = 25f;
        public const float BoreRequiredCoverFraction = 0.8f;
        public const float BoreMinLengthMeters = 150f;
        public const float BoreMergeGapMeters = 200f;

        private const float BoreJunctionClearanceMeters = 12f;
        private const float BorePortalMargin01 = 0.05f;

        /// <summary>Why each merged bore candidate was kept or dropped (offline diagnostics).</summary>
        public static readonly List<string> BoreReport = new();

        /// <summary>Highways where this pass kept or dropped a bore (the cuts it is responsible for).</summary>
        public static readonly HashSet<int> AffectedRoads = new();

        /// <summary>Cut spans left after a bore was rejected; the over-water gate checks these.</summary>
        public static readonly List<Vector2[]> CutSpans = new();

        /// <summary>Merged bore intervals per road, after the cover, length and crossing filters.</summary>
        public static List<MountainTunnel> ApplyBoreRules(
            RoadNetworkRuntime roads,
            LandformField landforms,
            IReadOnlyList<MountainTunnel> tunnels)
        {
            var result = new List<MountainTunnel>(tunnels.Count);
            BoreReport.Clear();
            AffectedRoads.Clear();
            CutSpans.Clear();
            for (var r = 0; r < roads.Roads.Count; r++)
            {
                var road = roads.Roads[r];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                AddRoadBores(roads, road, landforms, tunnels, result);
            }

            return result;
        }

        // R257e: name the road that dropped each bore, so a road change that costs a tunnel shows in the log.
        private static void LogBoreDrops()
        {
            foreach (var line in BoreReport)
            {
                if (line.Contains("dropped="))
                    System.Console.WriteLine("[W9] bore " + line);
            }
        }

        private static ulong HashBore(int roadId, Vector2 entry, Vector2 exit)
        {
            var hasher = new StableHash64();
            hasher.Append(0x424F5245UL);
            hasher.Append(roadId);
            hasher.Append(entry.x);
            hasher.Append(entry.y);
            hasher.Append(exit.x);
            hasher.Append(exit.y);
            return hasher.Finalize();
        }

        private static float BoreCoverFraction(LandformField landforms, MountainTunnel tunnel)
        {
            const int samples = 20;
            var covered = 0;
            for (var i = 0; i < samples; i++)
            {
                var t = Mathf.Lerp(BorePortalMargin01, 1f - BorePortalMargin01, i / (float)(samples - 1));
                var point = Vector2.Lerp(tunnel.EntryXZ, tunnel.ExitXZ, t);
                var deck = Mathf.Lerp(tunnel.EntryWorldY, tunnel.ExitWorldY, t);
                if (LandformFieldSampling.SampleBilinear(landforms, point.x, point.y) - deck >=
                    BoreMinCoverMeters)
                    covered++;
            }

            return covered / (float)samples;
        }

        private static float BorePeakCover(LandformField landforms, MountainTunnel tunnel)
        {
            var peak = 0f;
            for (var i = 0; i <= 20; i++)
            {
                var t = i / 20f;
                var point = Vector2.Lerp(tunnel.EntryXZ, tunnel.ExitXZ, t);
                var deck = Mathf.Lerp(tunnel.EntryWorldY, tunnel.ExitWorldY, t);
                peak = Mathf.Max(
                    peak, LandformFieldSampling.SampleBilinear(landforms, point.x, point.y) - deck);
            }

            return peak;
        }

        private static bool HasBoreConflict(
            RoadNetworkRuntime roads, int roadId, Vector2 entry, Vector2 exit, out int conflictRoadId)
        {
            conflictRoadId = -1;
            for (var r = 0; r < roads.Roads.Count; r++)
            {
                var road = roads.Roads[r];
                if (road == null || road.id == roadId || road.pointsXZ == null)
                    continue;
                conflictRoadId = road.id;
                var points = road.pointsXZ;
                for (var i = 0; i < points.Count; i++)
                {
                    if (IsInsideBore(entry, exit, points[i], 0f))
                        return true;
                    if (i == 0)
                        continue;
                    if (SegmentsCross(entry, exit, points[i - 1], points[i]))
                        return true;
                }
            }

            conflictRoadId = -1;
            return false;
        }

        private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var denom = (b.x - a.x) * (d.y - c.y) - (b.y - a.y) * (d.x - c.x);
            if (Mathf.Abs(denom) < 0.0001f)
                return false;
            var t = ((c.x - a.x) * (d.y - c.y) - (c.y - a.y) * (d.x - c.x)) / denom;
            var u = ((c.x - a.x) * (b.y - a.y) - (c.y - a.y) * (b.x - a.x)) / denom;
            if (t <= BorePortalMargin01 || t >= 1f - BorePortalMargin01)
                return false;
            return u >= 0f && u <= 1f && IsInsideBore(a, b, a + (b - a) * t, 0f);
        }

        private static bool IsInsideBore(Vector2 entry, Vector2 exit, Vector2 point, float clearance)
        {
            var ab = exit - entry;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq < 0.0001f)
                return false;
            var t = Vector2.Dot(point - entry, ab) / lengthSq;
            if (t <= BorePortalMargin01 || t >= 1f - BorePortalMargin01)
                return false;
            var closest = entry + ab * Mathf.Clamp01(t);
            return Vector2.Distance(point, closest) <=
                   Mathf.Max(BoreJunctionClearanceMeters, clearance);
        }
    }
}
