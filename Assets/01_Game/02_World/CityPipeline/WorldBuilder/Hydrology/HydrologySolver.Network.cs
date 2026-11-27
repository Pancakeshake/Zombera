using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Routes the flow-accumulation network and re-shapes each routed polyline into a river: trunk or
    ///     tributary, tapered width, estuary mouth, and a tributary cut back to its confluence.
    /// </summary>
    public static partial class HydrologySolver
    {
        /// <summary>
        ///     Extra cost per metre of deviation from a planned flow course. The profile's own lateral weight is
        ///     tuned for a loose authored hint; a flow network has already chosen the descent, so the router follows
        ///     it closely and only leaves it where pads or cliffs force a detour.
        /// </summary>
        private const float PlannedCourseLateralPenalty = 8f;

        /// <summary>
        ///     Routes the planned flow network. Trunks first, because a tributary is only kept when its parent
        ///     trunk routed: a tributary left running to the sea on its own would duplicate the trunk's channel.
        /// </summary>
        private static RiverPolyline[] RoutePlanned(
            LandformField field,
            HydrologyProfile profile,
            WorldMapBoundaryLayout layout,
            bool[] oceanMask,
            bool[] padCore,
            bool[] apron,
            RiverRouteShared shared,
            RiverNetworkPlan network,
            List<string> rejectedFeatures,
            IReadOnlyList<RiverPolyline> existing = null)
        {
            var routed = new List<RiverPolyline>(network.Rivers.Length);
            var byId = new Dictionary<ulong, RiverPolyline>(network.Rivers.Length + (existing?.Count ?? 0));
            if (existing != null)
            {
                for (var i = 0; i < existing.Count; i++)
                    if (existing[i] != null)
                        byId[existing[i].StableId] = existing[i];
            }

            foreach (var channel in network.Rivers)
            {
                if (channel.Kind == RiverKind.Tributary && !byId.ContainsKey(channel.ParentStableId))
                    continue;
                if (!TryRouteOne(
                        field, profile, layout, oceanMask, padCore, apron, channel.Course,
                        channel.StableId, channel.SystemStableId, channel.Kind,
                        "flow-accumulation descent", shared, channel, out var river, out var error))
                {
                    rejectedFeatures?.Add("planned river " + channel.StableId + " omitted (" + error + ")");
                    continue;
                }

                if (channel.Kind == RiverKind.Tributary && !TrimAtConfluence(river, channel))
                {
                    rejectedFeatures?.Add("planned tributary " + channel.StableId + " did not meet its trunk");
                    continue;
                }

                ApplyPlannedShape(river, profile, channel);
                byId[channel.StableId] = river;
                routed.Add(river);
            }

            return routed.ToArray();
        }

        /// <summary>
        ///     Cuts a routed tributary back to the point nearest its confluence. The router had to follow the
        ///     guide all the way to the sea to resolve a mouth; the extra tail is the trunk's own channel and must
        ///     not be carved twice.
        /// </summary>
        private static bool TrimAtConfluence(RiverPolyline river, PlannedRiverChannel channel)
        {
            var points = river.PointsXZ;
            if (points == null || points.Length < 8)
                return false;

            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = points.Length - 1; i >= 0; i--)
            {
                var distance = (points[i] - channel.ConfluenceXZ).sqrMagnitude;
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = i;
                if (bestDistance <= 1f)
                    break;
            }

            if (best < 9)
                return false;
            var keep = best + 1;
            if (keep >= river.PointsXZ.Length)
                keep = river.PointsXZ.Length - 1;
            Array.Resize(ref river.PointsXZ, keep);
            river.HasOceanMouth = false;
            river.OceanMouthXZ = default;
            if (river.InOceanAtPoint != null && river.InOceanAtPoint.Length > keep)
                Array.Resize(ref river.InOceanAtPoint, keep);
            river.HasConfluence = true;
            river.ConfluenceXZ = river.PointsXZ[keep - 1];
            return true;
        }

        private static void ApplyPlannedShape(RiverPolyline river, HydrologyProfile profile, PlannedRiverChannel channel)
        {
            var count = river.PointsXZ.Length;
            var trunk = channel.Kind == RiverKind.MainStem;
            river.StableId = channel.StableId;
            river.RiverSystemStableId = channel.SystemStableId;
            river.ParentRiverStableId = channel.ParentStableId;
            river.Kind = channel.Kind;
            river.FlowAccumulation = channel.FlowAccumulation;
            river.WidthMeters = RiverNetworkCourse.BuildWidths(profile, count, trunk);
            river.DepthMeters = RiverNetworkCourse.BuildDepths(profile, count, trunk);
            if (channel.Kind == RiverKind.Tributary)
            {
                river.HasConfluence = true;
                river.ConfluenceXZ = river.PointsXZ[count - 1];
            }
            else
            {
                river.HasConfluence = false;
                river.ConfluenceXZ = default;
            }
        }


        /// <summary>
        ///     Joins nearby rivers by trimming the shorter one's tail back onto the longer one. This makes a real
        ///     confluence from two channels the carve already produced, so it adds no new water and cannot raise the
        ///     water-issue count the way a new tributary carve does.
        /// </summary>
        private static void CreateConfluences(
            RiverPolyline[] rivers, LandformField field, IReadOnlyList<CityFlattenPad> pads,
            HydrologyProfile profile)
        {
            if (rivers == null || rivers.Length < 2)
                return;

            var longest = 0f;
            for (var i = 0; i < rivers.Length; i++)
                longest = Mathf.Max(longest, MeasureRiver(rivers[i]));

            var hits = new List<ConfluenceHit>();
            for (var child = 0; child < rivers.Length; child++)
            {
                var source = rivers[child];
                if (source?.PointsXZ == null || source.Kind != RiverKind.MainStem || source.PointsXZ.Length < 12)
                    continue;
                var sourceLength = MeasureRiver(source);
                if (sourceLength < MinConfluenceChildMeters || sourceLength >= longest - 1f)
                    continue;

                var start = Mathf.Max(3, source.PointsXZ.Length / 4);
                var best = new ConfluenceHit { Child = -1, Distance = float.MaxValue };
                for (var c = start; c < source.PointsXZ.Length - 1; c++)
                {
                    if (IsInsidePad(pads, source.PointsXZ[c]))
                        continue;
                    var childHeight = GroundAt(field, source.PointsXZ[c]);
                    for (var parent = 0; parent < rivers.Length; parent++)
                    {
                        if (parent == child || rivers[parent]?.PointsXZ == null || rivers[parent].PointsXZ.Length < 2)
                            continue;
                        var points = rivers[parent].PointsXZ;
                        for (var s = 0; s < points.Length - 1; s++)
                        {
                            var point = ClosestPointOnSegment(source.PointsXZ[c], points[s], points[s + 1], out _);
                            if (IsInsidePad(pads, point))
                                continue;
                            // A tributary must run downhill into its trunk; an uphill connector is a
                            // UphillOvershoot waiting to happen.
                            if (GroundAt(field, point) > childHeight + 1f)
                                continue;
                            var distance = Vector2.Distance(source.PointsXZ[c], point);
                            if (distance >= best.Distance)
                                continue;
                            best = new ConfluenceHit
                            {
                                Child = child,
                                Parent = parent,
                                ChildIndex = c,
                                Point = point,
                                Distance = distance
                            };
                        }
                    }
                }

                if (best.Child >= 0 && best.Distance <= ConfluenceSearchMeters)
                    hits.Add(best);
            }

            hits.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            var trimmed = new bool[rivers.Length];
            var created = 0;
            foreach (var hit in hits)
            {
                if (created >= MaxConfluences || trimmed[hit.Child] || hit.Parent < 0 || trimmed[hit.Parent])
                    continue;
                if (!TrimOntoParent(rivers[hit.Child], rivers[hit.Parent], hit, field, profile))
                    continue;
                trimmed[hit.Child] = true;
                created++;
            }
        }

        private readonly struct ConfluenceHit
        {
            public int Child { get; init; }
            public int Parent { get; init; }
            public int ChildIndex { get; init; }
            public Vector2 Point { get; init; }
            public float Distance { get; init; }
        }

        private static bool IsInsidePad(IReadOnlyList<CityFlattenPad> pads, Vector2 point)
        {
            if (pads == null)
                return false;
            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad != null && pad.HasSite && pad.PlateauBoundsXZ.Contains(point))
                    return true;
            }

            return false;
        }

        private static bool TrimOntoParent(
            RiverPolyline child, RiverPolyline parent, in ConfluenceHit hit,
            LandformField field, HydrologyProfile profile)
        {
            var keep = hit.ChildIndex + 1;
            if (keep < 10 || keep >= child.PointsXZ.Length)
                return false;

            var points = new List<Vector2>(child.PointsXZ.Length + 8);
            for (var i = 0; i < keep - 1; i++)
                points.Add(child.PointsXZ[i]);
            var from = child.PointsXZ[keep - 2];
            var gap = Vector2.Distance(from, hit.Point);
            if (gap <= 150f)
            {
                var steps = Mathf.Max(1, Mathf.CeilToInt(gap / field.CellSize));
                for (var s = 1; s < steps; s++)
                    points.Add(Vector2.Lerp(from, hit.Point, s / (float)steps));
            }
            points.Add(hit.Point);

            child.PointsXZ = points.ToArray();
            child.Kind = RiverKind.Tributary;
            child.ParentRiverStableId = parent.StableId;
            child.RiverSystemStableId = parent.RiverSystemStableId;
            child.HasOceanMouth = false;
            child.OceanMouthXZ = default;
            child.HasConfluence = true;
            child.ConfluenceXZ = hit.Point;
            child.WidthMeters = new float[points.Count];
            child.DepthMeters = new float[points.Count];
            for (var i = 0; i < points.Count; i++)
            {
                child.WidthMeters[i] = profile.RiverWidthMeters;
                child.DepthMeters[i] = profile.MaxRiverDepthMeters;
            }

            child.InOceanAtPoint = Array.Empty<bool>();
            return true;
        }

        private static Vector2 ClosestPointOnSegment(Vector2 point, Vector2 a, Vector2 b, out float t)
        {
            var segment = b - a;
            var lengthSq = segment.sqrMagnitude;
            t = lengthSq <= 0.0001f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, segment) / lengthSq);
            return a + t * segment;
        }

        private static float MeasureRiver(RiverPolyline river)
        {
            if (river?.PointsXZ == null)
                return 0f;
            var length = 0f;
            for (var i = 1; i < river.PointsXZ.Length; i++)
                length += Vector2.Distance(river.PointsXZ[i - 1], river.PointsXZ[i]);
            return length;
        }

        private const float ConfluenceSearchMeters = 700f;
        private const float MinConfluenceChildMeters = 1500f;
        private const int MaxConfluences = 5;

        /// <summary>
        ///     Removes a loop where a route enters a settlement pad, turns back through a cell it already used and
        ///     leaves again. That loop is the braid the review found; the rest of the in-pad course is preserved.
        /// </summary>
        private static void StraightenInsidePads(
            RiverPolyline river, LandformField field, bool[] padCore, HydrologyProfile profile)
        {
            var points = river.PointsXZ;
            if (points == null || points.Length < 3 || padCore == null)
                return;

            var clean = new List<Vector2>(points.Length);
            var oceanFlags = new List<bool>(points.Length);
            var changed = false;
            var i = 0;
            while (i < points.Length)
            {
                if (!IsPadPoint(field, padCore, points[i]))
                {
                    clean.Add(points[i]);
                    oceanFlags.Add(OceanFlag(river, i));
                    i++;
                    continue;
                }

                var start = i;
                while (i < points.Length && IsPadPoint(field, padCore, points[i]))
                    i++;

                var kept = new List<int>(i - start);
                var seen = new Dictionary<int, int>(i - start);
                for (var j = start; j < i; j++)
                {
                    var cell = PadCell(field, points[j]);
                    if (seen.TryGetValue(cell, out var first))
                    {
                        kept.RemoveRange(first + 1, kept.Count - (first + 1));
                        seen.Clear();
                        for (var k = 0; k < kept.Count; k++)
                            seen[PadCell(field, points[kept[k]])] = k;
                        changed = true;
                        continue;
                    }

                    seen[cell] = kept.Count;
                    kept.Add(j);
                }

                for (var k = 0; k < kept.Count; k++)
                {
                    clean.Add(points[kept[k]]);
                    oceanFlags.Add(OceanFlag(river, kept[k]));
                }
            }

            if (!changed)
                return;

            var trunk = river.Kind == RiverKind.MainStem;
            _ = trunk;
            river.PointsXZ = clean.ToArray();
            river.InOceanAtPoint = river.InOceanAtPoint != null && river.InOceanAtPoint.Length == points.Length
                ? oceanFlags.ToArray()
                : Array.Empty<bool>();
        }

        private static int PadCell(LandformField field, Vector2 point)
        {
            var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return -1;
            return z * field.Width + x;
        }


        private static bool IsPadPoint(LandformField field, bool[] padCore, Vector2 point)
        {
            var cell = PadCell(field, point);
            return cell >= 0 && cell < padCore.Length && padCore[cell];
        }

        private static bool OceanFlag(RiverPolyline river, int index) =>
            river.InOceanAtPoint != null && index < river.InOceanAtPoint.Length && river.InOceanAtPoint[index];
    }
}