using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Works out how much road run each bridge approach needs for its grade-limited ramp, and reports a
    ///     crossing whose ramp cannot fit before the next junction / polyline end / foreign corridor / portal.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Split out of <see cref="WaterCrossingScanner" /> so the scanner stays readable and under the file-size
    ///     limit. The rule itself is <see cref="BridgeRampRule" />; this class only measures the room the road has.
    ///     </para>
    ///     <para>
    ///     THE ROOM IS NOT JUST THE ROAD'S OWN POLYLINE. The v3 rule measured only the run along the crossing
    ///     road's own polyline, so a 45 m ramp could climb straight into a city pad, another road's corridor or a
    ///     tunnel portal. The run now stops at the first of those it meets, keeping the 5 m junction gap.
    ///     </para>
    ///     <para>
    ///     TWO CALLERS, ONE RULE. <see cref="Resolve" /> is the stage-25 scan, when no tunnel portal exists yet
    ///     (tunnels are resolved after the crossings), so it passes null. <see cref="BridgeRampReconciler" /> runs
    ///     after the corridor carve with the resolved tunnels, which is the first moment a portal can cap a ramp.
    ///     Both call <see cref="ResolveEnds" /> so the geometry and the log cannot disagree.
    ///     </para>
    /// </remarks>
    internal static class BridgeApproachPlanner
    {
        /// <summary>Clearance kept from another road's carriageway edge when its corridor caps a ramp.</summary>
        private const float ForeignRoadClearanceMeters = 2f;

        /// <summary>Step the ramp run is checked at, so a footprint between two polyline vertices is found.</summary>
        private const float ObstructionSampleMeters = 5f;

        /// <summary>Radius around a tunnel mouth that counts as reaching the portal (the aperture's width).</summary>
        private const float PortalGapMeters = 5f;

        /// <summary>A ramp run, plus what stopped it (null when the polyline end or a turn did).</summary>
        private readonly struct RampRun
        {
            public readonly float Meters;
            public readonly string CappedBy;
            public readonly float CappedAtMeters;

            public RampRun(float meters, string cappedBy, float cappedAtMeters)
            {
                Meters = meters;
                CappedBy = cappedBy;
                CappedAtMeters = cappedAtMeters;
            }
        }

        /// <summary>Stage-25 entry point: no portals exist yet, so only pads and foreign roads can cap.</summary>
        public static void Resolve(
            RoadNetworkRuntime roads,
            IReadOnlyList<CityFlattenPad> cityPads,
            RoadPolyline road,
            Vector2 entry,
            Vector2 exit,
            Vector2 direction,
            BridgeDeckSpan span,
            Vector2 entryApproach,
            Vector2 exitApproach,
            Func<Vector2, float> groundAt,
            float maxGrade,
            out float entryRampMeters,
            out float exitRampMeters)
        {
            ResolveEnds(
                roads, cityPads, null, road, entry, exit, direction, span.EntryWorldY, span.ExitWorldY,
                entryApproach, exitApproach, groundAt, maxGrade,
                out var entryFit, out var exitFit, out var entryCap, out var exitCap,
                out _, out _);
            entryRampMeters = entryFit.RampMeters;
            exitRampMeters = exitFit.RampMeters;

            if (!entryFit.Infeasible && !exitFit.Infeasible)
                return;

            Debug.LogWarning(
                $"[WaterCrossingScanner] bridge ramp on road {road.id} does not fit: entry needs " +
                $"{entryFit.RequiredMeters:F1} m / has {entryFit.AvailableMeters:F1} m" +
                $"{entryCap}, exit needs " +
                $"{exitFit.RequiredMeters:F1} m / has {exitFit.AvailableMeters:F1} m" +
                $"{exitCap}. " +
                $"Using {entryRampMeters:F1}/{exitRampMeters:F1} m ramps at " +
                $"{entryFit.Grade:P1}/{exitFit.Grade:P1}; the deck is NOT lowered below the clearance floor.");
        }

        /// <summary>
        ///     The shared, side-effect-free half: measures both runs and resolves both fits. The caller decides
        ///     what to log and where to store the ramps.
        /// </summary>
        public static void ResolveEnds(
            RoadNetworkRuntime roads,
            IReadOnlyList<CityFlattenPad> cityPads,
            IReadOnlyList<MountainTunnel> tunnels,
            RoadPolyline road,
            Vector2 entry,
            Vector2 exit,
            Vector2 direction,
            float entryDeckWorldY,
            float exitDeckWorldY,
            Vector2 entryApproach,
            Vector2 exitApproach,
            Func<Vector2, float> groundAt,
            float maxGrade,
            out BridgeRampFit entryFit,
            out BridgeRampFit exitFit,
            out string entryCap,
            out string exitCap,
            out Vector2 entryOutward,
            out Vector2 exitOutward)
        {
            // The available run is measured from the approach point the ramp actually starts at, not from the
            // waterline: the 15 m bank extension is part of the ramp, and charging it against the same run is the
            // difference between "fits" and "stops 15 m short".
            var entryRun = AvailableRunMeters(roads, cityPads, tunnels, road, entryApproach, -direction);
            var exitRun = AvailableRunMeters(roads, cityPads, tunnels, road, exitApproach, direction);
            entryOutward = OutwardDirection(road, entryApproach, -direction);
            exitOutward = OutwardDirection(road, exitApproach, direction);

            entryFit = BridgeRampRule.Resolve(
                entryDeckWorldY, maxGrade, entryRun.Meters, GroundSampler(entryApproach, entryOutward, groundAt));
            exitFit = BridgeRampRule.Resolve(
                exitDeckWorldY, maxGrade, exitRun.Meters, GroundSampler(exitApproach, exitOutward, groundAt));
            entryCap = DescribeCap(entryRun);
            exitCap = DescribeCap(exitRun);
        }

        /// <summary>Station-to-ground sampler along the line the ramp profile will be built on.</summary>
        private static Func<float, float> GroundSampler(Vector2 origin, Vector2 outward, Func<Vector2, float> groundAt) =>
            groundAt == null ? null : station => groundAt(origin + outward * station);

        /// <summary>
        ///     Unit direction along the road away from the bridge at <paramref name="from" />. The ramp follows the
        ///     road's actual line, not the chord between the two waterline points: on a curved polyline the two
        ///     differ, and a straight chord would leave the carriageway. The five measured seeds' 46 ends all sit on
        ///     2-point roads, where this equals the chord; the code does not assume it.
        /// </summary>
        private static Vector2 OutwardDirection(RoadPolyline road, Vector2 from, Vector2 fallback)
        {
            var points = road?.pointsXZ;
            if (points == null || points.Count < 2)
                return fallback;

            var best = 0;
            var bestDistance = float.MaxValue;
            for (var i = 1; i < points.Count; i++)
            {
                var distance = DistanceToSegment(from, points[i - 1], points[i]);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            var segment = points[best] - points[best - 1];
            if (segment.sqrMagnitude < 0.000001f)
                return fallback;
            segment = segment.normalized;
            return Vector2.Dot(segment, fallback) < 0f ? -segment : segment;
        }

        private static string DescribeCap(RampRun run) =>
            run.CappedBy == null ? string.Empty : $" (capped at {run.CappedAtMeters:F1} m by {run.CappedBy})";

        /// <summary>
        ///     Road run available for a ramp, walked along the polyline away from the crossing. Stops at the
        ///     polyline end, where the road turns back toward the bridge, the first city pad footprint, another
        ///     road's corridor or a tunnel portal; leaves <see cref="BridgeRampRule.JunctionGapMeters" /> at the
        ///     far end.
        /// </summary>
        private static RampRun AvailableRunMeters(
            RoadNetworkRuntime roads,
            IReadOnlyList<CityFlattenPad> cityPads,
            IReadOnlyList<MountainTunnel> tunnels,
            RoadPolyline road,
            Vector2 from,
            Vector2 outward)
        {
            var points = road.pointsXZ;
            if (points == null || points.Count < 2)
                return new RampRun(0f, null, 0f);

            var nearest = 0;
            var best = float.MaxValue;
            for (var i = 0; i < points.Count; i++)
            {
                var d = (points[i] - from).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    nearest = i;
                }
            }

            var forward = nearest + 1 < points.Count ? points[nearest + 1] - from : Vector2.zero;
            var backward = nearest > 0 ? points[nearest - 1] - from : Vector2.zero;
            var step = Vector2.Dot(forward, outward) >= Vector2.Dot(backward, outward) ? 1 : -1;

            var run = 0f;
            var previous = from;
            for (var i = nearest; i >= 0 && i < points.Count; i += step)
            {
                var leg = points[i] - previous;
                if (i != nearest && Vector2.Dot(leg, outward) <= 0f)
                    break;

                var legLength = leg.magnitude;
                // The ramp is a STRAIGHT run from the approach point, so the obstruction is tested on that ray at
                // the same distance the polyline gives - a footprint can sit between two polyline vertices.
                var steps = Mathf.Max(1, Mathf.CeilToInt(legLength / ObstructionSampleMeters));
                for (var s = 1; s <= steps; s++)
                {
                    var at = run + legLength * (s / (float)steps);
                    var blockedBy = ObstructionAt(roads, cityPads, tunnels, road, from + outward * at);
                    if (blockedBy != null)
                        return new RampRun(Gap(at), blockedBy, at);
                }

                run += legLength;
                previous = points[i];
            }

            return new RampRun(Gap(run), null, 0f);
        }

        private static float Gap(float run) =>
            run > BridgeRampRule.JunctionGapMeters ? run - BridgeRampRule.JunctionGapMeters : 0f;

        /// <summary>
        ///     What blocks the road at <paramref name="point" />, or null. City pads are real data at this stage
        ///     (the stage passes <c>Artifacts.CityPads</c>); other roads come from the same runtime this scan
        ///     walks; tunnel portals only exist for the post-carve re-resolve.
        /// </summary>
        private static string ObstructionAt(
            RoadNetworkRuntime roads,
            IReadOnlyList<CityFlattenPad> cityPads,
            IReadOnlyList<MountainTunnel> tunnels,
            RoadPolyline ownRoad,
            Vector2 point)
        {
            if (cityPads != null)
            {
                for (var i = 0; i < cityPads.Count; i++)
                {
                    var pad = cityPads[i];
                    if (pad != null && pad.PlateauBoundsXZ.Contains(point) &&
                        !IsOrganicBridgeOwnPad(ownRoad, pad))
                        return "city pad site " + pad.SiteIndex;
                }
            }

            var portal = PortalAt(tunnels, point);
            if (portal != null)
                return portal;

            if (roads?.Roads == null)
                return null;

            for (var r = 0; r < roads.Roads.Count; r++)
            {
                var other = roads.Roads[r];
                if (other == null || other == ownRoad || other.id == ownRoad.id)
                    continue;
                if (other.pointsXZ == null || other.pointsXZ.Count < 2)
                    continue;

                var clearance = Mathf.Max(1f, other.widthMeters * 0.5f) + ForeignRoadClearanceMeters;
                if (!BoundsNear(other.BoundsXZ, point, clearance))
                    continue;
                if (DistanceToPolyline(point, other.pointsXZ) <= clearance)
                    return "road " + other.id + " corridor";
            }

            return null;
        }

        internal static bool IsOrganicBridgeOwnPad(RoadPolyline road, CityFlattenPad pad) =>
            road?.isOrganicRiverBridge == true && road.pointsXZ is { Count: >= 2 } &&
            pad.PlateauBoundsXZ.Contains(road.pointsXZ[0]) &&
            pad.PlateauBoundsXZ.Contains(road.pointsXZ[^1]);

        /// <summary>The portal this point has reached, named by tunnel id, or null.</summary>
        private static string PortalAt(IReadOnlyList<MountainTunnel> tunnels, Vector2 point)
        {
            if (tunnels == null)
                return null;

            var radiusSq = PortalGapMeters * PortalGapMeters;
            for (var i = 0; i < tunnels.Count; i++)
            {
                var tunnel = tunnels[i];
                if ((point - tunnel.EntryXZ).sqrMagnitude <= radiusSq ||
                    (point - tunnel.ExitXZ).sqrMagnitude <= radiusSq)
                    return "tunnel portal T" + tunnel.StableId;
            }

            return null;
        }

        private static bool BoundsNear(Rect bounds, Vector2 point, float margin) =>
            point.x >= bounds.xMin - margin && point.x <= bounds.xMax + margin &&
            point.y >= bounds.yMin - margin && point.y <= bounds.yMax + margin;

        private static float DistanceToPolyline(Vector2 point, List<Vector2> points)
        {
            var best = float.MaxValue;
            for (var i = 1; i < points.Count; i++)
            {
                var distance = DistanceToSegment(point, points[i - 1], points[i]);
                if (distance < best)
                    best = distance;
            }

            return best;
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var lengthSq = delta.sqrMagnitude;
            if (lengthSq < 0.0001f)
                return Vector2.Distance(point, a);

            var t = Mathf.Clamp01(Vector2.Dot(point - a, delta) / lengthSq);
            return Vector2.Distance(point, a + delta * t);
        }
    }
}
