using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // A bridge is only the part of a street that is over the river, plus a landing at each end that
    // meets a street. Every later pass treats a flagged street as a deck (no grading, no frontage),
    // so the dry street that carries the bridge must not carry the flag.
    public static partial class CityStreetFirstLayout
    {
        private const float BridgeLandingMeters = 24f;
        private const float BridgeMinDryMeters = 12f;

        /// <summary>
        ///     Split a straight street line at its wet run: the river run plus a landing of at most
        ///     <see cref="BridgeLandingMeters" /> on each side is the bridge, the rest are streets. A
        ///     landing snaps to a street node on the line within that reach; a dry part shorter than
        ///     <see cref="BridgeMinDryMeters" /> joins the bridge; a dry part is returned only where no
        ///     street already runs along it.
        /// </summary>
        public static List<(Vector2 A, Vector2 B, bool Bridge)> SplitBridgeSpan(Vector2 a, Vector2 b,
            Func<Vector2, bool> wet, IReadOnlyList<RoadPolyline> streets)
        {
            var parts = new List<(Vector2 A, Vector2 B, bool Bridge)>(3);
            var length = Vector2.Distance(a, b);
            if (length < 1f)
            {
                parts.Add((a, b, false));
                return parts;
            }

            var steps = Mathf.Max(1, Mathf.CeilToInt(length / 4f));
            var first = -1;
            var last = -1;
            for (var s = 0; s <= steps; s++)
            {
                if (!wet(Vector2.Lerp(a, b, s / (float)steps)))
                    continue;
                if (first < 0)
                    first = s;
                last = s;
            }

            if (first < 0)
            {
                parts.Add((a, b, false));
                return parts;
            }

            var run = length / steps;
            var from = Mathf.Max(0f, first * run - BridgeLandingMeters);
            var to = Mathf.Min(length, last * run + BridgeLandingMeters);
            from = SnapLanding(a, b, length, from, first * run, true, streets);
            to = SnapLanding(a, b, length, to, last * run, false, streets);
            if (from < BridgeMinDryMeters)
                from = 0f;
            if (length - to < BridgeMinDryMeters)
                to = length;
            AddPart(parts, a, b, length, 0f, from, false, streets);
            AddPart(parts, a, b, length, from, to, true, streets);
            AddPart(parts, a, b, length, to, length, false, streets);
            return parts;
        }

        /// <summary>
        ///     The river band as the river polyline draws it, which is wider than the water raster at
        ///     the bank: a landing inside it still reads as over the river.
        /// </summary>
        public static bool InRiverBand(HydrologyPlan plan, Vector2 point)
        {
            var rivers = plan?.Rivers;
            if (rivers == null)
                return false;
            for (var r = 0; r < rivers.Length; r++)
            {
                var points = rivers[r].PointsXZ;
                var widths = rivers[r].WidthMeters;
                for (var i = 1; i < points.Length; i++)
                {
                    var half = Mathf.Max(i < widths.Length ? widths[i] : 8f, 8f) * 0.5f;
                    if (SegmentReach(point, points[i - 1], points[i]) <= half)
                        return true;
                }
            }

            return false;
        }

        private static float SegmentReach(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return Vector2.Distance(point, a + delta * t);
        }

        /// <summary>Two decks with the same two ends are one bridge, whichever group asked for it.</summary>
        public static bool DuplicateBridge(IReadOnlyList<RoadPolyline> roads, IReadOnlyList<RoadPolyline> extra,
            Vector2 a, Vector2 b) =>
            SameEnds(roads, a, b) || extra != null && SameEnds(extra, a, b);

        private static bool SameEnds(IReadOnlyList<RoadPolyline> roads, Vector2 a, Vector2 b)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (!road.isOrganicRiverBridge || road.pointsXZ.Count < 2)
                    continue;
                var first = road.pointsXZ[0];
                var last = road.pointsXZ[road.pointsXZ.Count - 1];
                if (Vector2.Distance(first, a) <= 1f && Vector2.Distance(last, b) <= 1f ||
                    Vector2.Distance(first, b) <= 1f && Vector2.Distance(last, a) <= 1f)
                    return true;
            }

            return false;
        }

        private static void AddPart(List<(Vector2 A, Vector2 B, bool Bridge)> parts, Vector2 a, Vector2 b,
            float length, float from, float to, bool bridge, IReadOnlyList<RoadPolyline> streets)
        {
            if (to - from < 0.5f)
                return;
            if (bridge || streets == null)
                parts.Add((PointAt(a, b, length, from), PointAt(a, b, length, to), bridge));
            else
                AddDryRuns(parts, a, b, length, from, to, streets);
        }

        private static Vector2 PointAt(Vector2 a, Vector2 b, float length, float along) =>
            along <= 0f ? a : along >= length ? b : a + (b - a) * (along / length);

        /// <summary>
        ///     A dry part is a street only where no street already runs along it. Two samples in a
        ///     row on a street are a street along the line; one alone is a cross street.
        /// </summary>
        private static void AddDryRuns(List<(Vector2 A, Vector2 B, bool Bridge)> parts, Vector2 a, Vector2 b,
            float length, float from, float to, IReadOnlyList<RoadPolyline> streets)
        {
            var steps = Mathf.Max(1, Mathf.CeilToInt((to - from) / 4f));
            Vector2 At(int s) => PointAt(a, b, length, s == steps ? to : from + (to - from) * s / steps);
            var open = -1;
            var on = NearStreet(At(0), streets);
            for (var s = 1; s <= steps; s++)
            {
                var next = NearStreet(At(s), streets);
                if (!on || !next)
                    open = open < 0 ? s - 1 : open;
                else if (open >= 0)
                {
                    parts.Add((At(open), At(s - 1), false));
                    open = -1;
                }

                on = next;
            }

            if (open >= 0)
                parts.Add((At(open), At(steps), false));
        }

        /// <summary>A deck with an end that no other street reaches leads nowhere: remove it.</summary>
        public static void DropDeadEndBridges(List<RoadPolyline> roads)
        {
            for (var r = roads.Count - 1; r >= 0; r--)
            {
                var road = roads[r];
                if (!road.isOrganicRiverBridge || road.pointsXZ.Count < 2)
                    continue;
                roads.RemoveAt(r);
                if (NearStreet(road.pointsXZ[0], roads) &&
                    NearStreet(road.pointsXZ[road.pointsXZ.Count - 1], roads))
                    roads.Insert(r, road);
            }
        }

        private static bool NearStreet(Vector2 point, IReadOnlyList<RoadPolyline> streets)
        {
            for (var r = 0; r < streets.Count; r++)
            {
                var points = streets[r].pointsXZ;
                for (var i = 1; i < points.Count; i++)
                {
                    var delta = points[i] - points[i - 1];
                    var length = delta.sqrMagnitude;
                    var t = length <= 1e-6f
                        ? 0f
                        : Mathf.Clamp01(Vector2.Dot(point - points[i - 1], delta) / length);
                    if (Vector2.Distance(point, points[i - 1] + delta * t) <= 1f)
                        return true;
                }
            }

            return false;
        }

        /// <summary>The landing ends on a street node on the line when one is within its reach.</summary>
        private static float SnapLanding(Vector2 a, Vector2 b, float length, float raw, float wetEdge,
            bool before, IReadOnlyList<RoadPolyline> streets)
        {
            if (streets == null)
                return raw;
            var found = false;
            var best = raw;
            for (var r = 0; r < streets.Count; r++)
            {
                var points = streets[r].pointsXZ;
                for (var i = 0; i < points.Count; i++)
                {
                    var along = Vector2.Dot(points[i] - a, b - a) / length;
                    if (before ? along < raw || along >= wetEdge : along <= wetEdge || along > raw)
                        continue;
                    if (Vector2.Distance(points[i], a + (b - a) * (along / length)) > 1f)
                        continue;
                    if (!found || (before ? along > best : along < best))
                    {
                        found = true;
                        best = along;
                    }
                }
            }

            return best;
        }
    }
}
