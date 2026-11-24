#if UNITY_EDITOR
// Joins pitched-roof groups by plan hull contact and lifts stacked roofs, ported from kit_place.py.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private static List<List<string>> JoinGroups(
            Dictionary<string, List<RoofPart>> groups,
            Dictionary<string, List<List<double[]>>> tables)
        {
            var parent = new Dictionary<string, string>(groups.Count);
            foreach (var pair in groups) parent[pair.Key] = pair.Key;
            var pitched = JoinPitchedIds(groups);
            for (var i = 0; i < pitched.Count; i++)
            {
                var first = pitched[i];
                for (var j = i + 1; j < pitched.Count; j++)
                {
                    var second = pitched[j];
                    if (JoinFindRoot(parent, first) == JoinFindRoot(parent, second)) continue;
                    if (!JoinHullsMeet(tables[first], tables[second])) continue;
                    parent[JoinFindRoot(parent, first)] = JoinFindRoot(parent, second);
                }
            }
            var clusters = new Dictionary<string, List<string>>();
            foreach (var roofId in pitched)
                JoinAddCluster(clusters, JoinFindRoot(parent, roofId), roofId);
            return new List<List<string>>(clusters.Values);
        }

        private static List<string> JoinPitchedIds(Dictionary<string, List<RoofPart>> groups)
        {
            var pitched = new List<string>();
            foreach (var pair in groups)
                if (JoinHasPitched(pair.Value)) pitched.Add(pair.Key);
            return pitched;
        }

        private static bool JoinHasPitched(List<RoofPart> group)
        {
            foreach (var part in group)
                if (ROOF_SURFACE.Contains(part.Family ?? "") && PitchRise(part) > 1e-9)
                    return true;
            return false;
        }

        private static string JoinFindRoot(Dictionary<string, string> parent, string key)
        {
            while (parent[key] != key)
            {
                parent[key] = parent[parent[key]];
                key = parent[key];
            }
            return key;
        }

        private static bool JoinHullsMeet(List<List<double[]>> first, List<List<double[]>> second)
        {
            foreach (var a in first)
                foreach (var b in second)
                    if (HullsMeet(a, b)) return true;
            return false;
        }

        private static void JoinAddCluster(
            Dictionary<string, List<string>> clusters, string root, string roofId)
        {
            List<string> cluster;
            if (!clusters.TryGetValue(root, out cluster))
            {
                cluster = new List<string>();
                clusters[root] = cluster;
            }
            cluster.Add(roofId);
        }

        private static Dictionary<string, double> CrossingLifts(Dictionary<string, List<RoofPart>> groups)
        {
            var boxes = new Dictionary<string, List<(RoofPart Part, double[] Low, double[] High)>>();
            foreach (var pair in groups)
            {
                var rows = CrossingRows(pair.Value);
                if (rows.Count > 0) boxes[pair.Key] = rows;
            }
            var roofIds = new List<string>(boxes.Keys);
            var lifts = new Dictionary<string, double>();
            for (var i = 0; i < roofIds.Count; i++)
            {
                for (var j = i + 1; j < roofIds.Count; j++)
                {
                    var first = roofIds[i];
                    var second = roofIds[j];
                    var up = CrossingGap(boxes[first], boxes[second]);
                    var down = CrossingGap(boxes[second], boxes[first]);
                    var lift = Math.Min(up, down);
                    if (lift <= ROOF_CROSS_MIN) continue;
                    var key = up <= down ? first : second;
                    double previous;
                    if (!lifts.TryGetValue(key, out previous)) previous = 0.0;
                    lifts[key] = Math.Max(previous, lift + ROOF_CLEARANCE);
                }
            }
            return lifts;
        }

        private static List<(RoofPart Part, double[] Low, double[] High)> CrossingRows(List<RoofPart> group)
        {
            var rows = new List<(RoofPart Part, double[] Low, double[] High)>();
            foreach (var part in PitchedSurfaces(group))
            {
                var corners = Obb(part).Corners;
                var (low, high) = CrossingCornerBounds(corners);
                rows.Add((part, low, high));
            }
            return rows;
        }

        private static (double[] Low, double[] High) CrossingCornerBounds(double[][] corners)
        {
            var low = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
            var high = new[] { double.MinValue, double.MinValue, double.MinValue };
            foreach (var corner in corners)
                for (var i = 0; i < 3; i++)
                {
                    low[i] = Math.Min(low[i], corner[i]);
                    high[i] = Math.Max(high[i], corner[i]);
                }
            return (low, high);
        }

        private static double CrossingGap(
            List<(RoofPart Part, double[] Low, double[] High)> first,
            List<(RoofPart Part, double[] Low, double[] High)> second)
        {
            var best = 0.0;
            foreach (var a in first)
                foreach (var b in second)
                {
                    if (CrossingBoxesApart(a.Low, a.High, b.Low, b.High)) continue;
                    if (SatDepth(a.Part, b.Part) <= 1e-6) continue;
                    var gap = TrimGap(a.Part, new List<RoofPart> { b.Part });
                    best = Math.Max(best, gap);
                }
            return best;
        }

        private static bool CrossingBoxesApart(double[] lowA, double[] highA, double[] lowB, double[] highB)
        {
            for (var i = 0; i < 3; i++)
                if (highA[i] < lowB[i] || highB[i] < lowA[i]) return true;
            return false;
        }
    }
}
#endif
