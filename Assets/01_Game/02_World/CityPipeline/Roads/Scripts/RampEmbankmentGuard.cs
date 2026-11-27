using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     What an embankment side run is not allowed to run into: another road's corridor, a city pad, a tunnel
    ///     portal or bore, and water.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE CAP IS MEASURED, NOT GUESSED. For each station the guard walks laterally from the carriageway edge
    ///     in <see cref="CapStepMeters" /> steps until it finds a protected cell. That distance is the side run the
    ///     slope has to meet natural ground in; the stamper then re-grades the whole side over it and reports the
    ///     resulting slope and what it hit. Cells inside a claim are never written.
    ///     </para>
    ///     <para>
    ///     This is stage-27 data, not a static: the stage builds it from the same artifacts the stamp runs on, so a
    ///     replay rebuilds it and a domain reload cannot leave a stale mask behind.
    ///     </para>
    /// </remarks>
    public sealed class RampEmbankmentGuard
    {
        public IReadOnlyList<CityFlattenPad> Pads { get; }
        public RoadNetworkRuntime Roads { get; }
        public IReadOnlyList<MountainTunnel> Tunnels { get; }
        public HydrologyPlan Hydrology { get; }
        public float PortalGapMeters { get; }
        public float ForeignRoadClearanceMeters { get; }
        public float CapStepMeters { get; }
        private readonly Dictionary<int, RoadPolyline> _organicBridges = new();
        // RoadPolyline.BoundsXZ walks every point on each call; IsProtected runs per cap step and per ramp cell.
        private readonly Dictionary<RoadPolyline, Rect> _roadBounds = new();

        /// <summary>Caps per ramp end, kept for the stage: the stamper asks again for every tile the end overlaps.</summary>
        public readonly Dictionary<(ulong, int, bool), (float[], float[], string[], string[])> CapMemo = new();

        public RampEmbankmentGuard(
            IReadOnlyList<CityFlattenPad> pads,
            RoadNetworkRuntime roads,
            IReadOnlyList<MountainTunnel> tunnels,
            HydrologyPlan hydrology,
            float portalGapMeters = 5f,
            float foreignRoadClearanceMeters = 2f,
            float capStepMeters = 2f)
        {
            Pads = pads;
            Roads = roads;
            Tunnels = tunnels;
            Hydrology = hydrology;
            PortalGapMeters = Mathf.Max(1f, portalGapMeters);
            ForeignRoadClearanceMeters = Mathf.Max(0f, foreignRoadClearanceMeters);
            CapStepMeters = Mathf.Max(1f, capStepMeters);
            if (roads != null)
                foreach (var road in roads.Roads)
                    if (road?.isOrganicRiverBridge == true)
                        _organicBridges[road.id] = road;
        }

        /// <summary>
        ///     Walks outward from the carriageway edge and returns the lateral distance to the first claim, or
        ///     <paramref name="maxLateralMeters" /> when none is found.
        /// </summary>
        public bool TryFindCap(
            Vector2 centrelineXZ,
            Vector2 lateralDir,
            float crestHalfWidthMeters,
            float maxLateralMeters,
            int ownRoadId,
            out float capLateralMeters,
            out string obstacle)
        {
            capLateralMeters = maxLateralMeters;
            obstacle = null;
            var start = Mathf.Max(0.5f, crestHalfWidthMeters);
            if (maxLateralMeters <= start)
                return false;

            for (var run = start; run <= maxLateralMeters + 0.001f; run += CapStepMeters)
            {
                var at = centrelineXZ + lateralDir * run;
                if (!IsProtected(at, ownRoadId, out var what))
                    continue;

                capLateralMeters = run;
                obstacle = what;
                return true;
            }

            return false;
        }

        /// <summary>True when this world point belongs to a claim the embankment must not raise.</summary>
        public bool IsProtected(Vector2 worldXZ, int ownRoadId, out string what) =>
            IsProtected(worldXZ, ownRoadId, includeWater: true, out what);

        /// <summary>
        ///     Same test, optionally ignoring water. The CARRIAGEWAY ignores it: the approach point is 15 m outside
        ///     the scanned waterline, and the 16 m hydrology raster can still label that cell River - refusing the
        ///     roadbed there would leave the joint 11 m below its own deck. The SIDE SLOPE keeps the water cap, so
        ///     no embankment is pushed into the channel.
        /// </summary>
        public bool IsProtected(Vector2 worldXZ, int ownRoadId, bool includeWater, out string what)
        {
            what = null;
            if (includeWater && IsWater(worldXZ))
            {
                what = "water";
                return true;
            }

            if (Pads != null)
            {
                _organicBridges.TryGetValue(ownRoadId, out var bridge);
                for (var i = 0; i < Pads.Count; i++)
                {
                    var pad = Pads[i];
                    if (pad != null && pad.PlateauBoundsXZ.Contains(worldXZ) &&
                        !BridgeApproachPlanner.IsOrganicBridgeOwnPad(bridge, pad))
                    {
                        what = "city pad site " + pad.SiteIndex;
                        return true;
                    }
                }
            }

            if (Tunnels != null)
            {
                var portalSq = PortalGapMeters * PortalGapMeters;
                for (var i = 0; i < Tunnels.Count; i++)
                {
                    var tunnel = Tunnels[i];
                    if ((worldXZ - tunnel.EntryXZ).sqrMagnitude <= portalSq ||
                        (worldXZ - tunnel.ExitXZ).sqrMagnitude <= portalSq)
                    {
                        what = "tunnel portal T" + tunnel.StableId;
                        return true;
                    }

                    if (tunnel.IsInCoreCarveSkip(worldXZ, 0f))
                    {
                        what = "tunnel bore T" + tunnel.StableId;
                        return true;
                    }
                }
            }

            if (!TryOtherRoadAt(worldXZ, ownRoadId, out var roadId))
                return false;

            what = "road " + roadId;
            return true;
        }

        /// <summary>True when the hydrology raster calls this cell water (coarse, 16 m in the current profile).</summary>
        public bool IsWater(Vector2 worldXZ)
        {
            var plan = Hydrology;
            if (plan == null || plan.WaterClass == null || plan.WaterClass.Length == 0)
                return false;

            var x = Mathf.FloorToInt((worldXZ.x - plan.OriginXZ.x) / plan.CellSizeMeters);
            var z = Mathf.FloorToInt((worldXZ.y - plan.OriginXZ.y) / plan.CellSizeMeters);
            if (x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                return false;

            return plan.WaterClass[plan.Index(x, z)] != WorldWaterClass.None;
        }

        private bool TryOtherRoadAt(Vector2 worldXZ, int ownRoadId, out int roadId)
        {
            roadId = 0;
            var roads = Roads?.Roads;
            if (roads == null)
                return false;

            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road == null || road.id == ownRoadId)
                    continue;
                if (road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var clearance = Mathf.Max(1f, road.widthMeters * 0.5f) + ForeignRoadClearanceMeters;
                if (!_roadBounds.TryGetValue(road, out var bounds))
                    _roadBounds[road] = bounds = road.BoundsXZ;
                if (!BoundsNear(bounds, worldXZ, clearance))
                    continue;
                if (DistanceToPolyline(worldXZ, road.pointsXZ) > clearance)
                    continue;

                roadId = road.id;
                return true;
            }

            return false;
        }

        private static bool BoundsNear(Rect bounds, Vector2 point, float margin) =>
            point.x >= bounds.xMin - margin && point.x <= bounds.xMax + margin &&
            point.y >= bounds.yMin - margin && point.y <= bounds.yMax + margin;

        private static float DistanceToPolyline(Vector2 point, IReadOnlyList<Vector2> points)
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

        /// <summary>The obstacle name with any site/tunnel suffix kept, for the one-line stage report.</summary>
        public static string Describe(string obstacle) => string.IsNullOrEmpty(obstacle) ? "none" : obstacle;
    }
}
