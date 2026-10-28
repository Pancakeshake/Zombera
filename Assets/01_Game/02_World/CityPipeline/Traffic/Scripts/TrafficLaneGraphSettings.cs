using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Which <see cref="RoadClass" /> values contribute vehicle lanes. <see cref="RoadPolyline" /> has
    ///     no road-type field, so this is the road-type filter the builder applies.
    /// </summary>
    [System.Flags]
    public enum TrafficRoadClassFilter
    {
        None = 0,
        Highway = 1 << 0,
        Arterial = 1 << 1,
        Local = 1 << 2,
        All = Highway | Arterial | Local
    }

    /// <summary>
    ///     Tuning for <see cref="TrafficLaneGraphBuilder" />. Plain C# rather than a ScriptableObject so the
    ///     builder and its EditMode tests need no asset; a scene system can copy these values onto a
    ///     serialized asset later.
    /// </summary>
    public sealed class TrafficLaneGraphSettings
    {
        /// <summary>Design lane width used to derive lane count when the polyline carries no lane count.</summary>
        public float LaneWidthMeters = 3f;

        /// <summary>Width used when a polyline's <see cref="RoadPolyline.widthMeters" /> is not positive.</summary>
        public float DefaultRoadWidthMeters = 6f;

        /// <summary>
        ///     Roads whose derived lane count is below this are not vehicle roads (a one-lane road cannot
        ///     carry both directions). This replaces the unusable <c>supportsVehicles</c> flag, which is
        ///     false on every runtime polyline.
        /// </summary>
        public int MinimumLaneCount = 2;

        /// <summary>Road-type filter; <see cref="RoadClass" /> is the only type information a polyline has.</summary>
        public TrafficRoadClassFilter RoadClassFilter = TrafficRoadClassFilter.All;

        /// <summary>
        ///     True = drive on the LEFT of the centreline (UK/Japan/Australia convention). False = right.
        /// </summary>
        public bool LeftHandTraffic = true;

        /// <summary>
        ///     Endpoints within this distance weld to one node. The live city's real endpoint gaps are all
        ///     <= 0.25 m, so 0.5 m joins every genuine pair without creating junctions across a 0.5-1.4 m gap.
        /// </summary>
        public float WeldRadiusMeters = 0.5f;

        /// <summary>
        ///     When true, a pre-pass splits polylines at T junctions (an endpoint within
        ///     <see cref="JunctionSplitToleranceMeters" /> of another road's interior) and X junctions
        ///     (two road interiors crossing) before lane generation, so both become ordinary welded nodes.
        /// </summary>
        public bool SplitAtJunctions = true;

        /// <summary>
        ///     How close a road endpoint must be to another road's interior to count as a T junction. Defaults
        ///     to the weld radius: a wider tolerance would invent junctions across a 0.5-1.4 m gap, which the
        ///     architect's weld-radius decision explicitly forbids.
        /// </summary>
        public float JunctionSplitToleranceMeters = 0.5f;

        /// <summary>
        ///     A road whose endpoints match another road's (in either direction) and whose every point lies
        ///     within this distance of that road's polyline is a duplicate and is dropped before welding.
        /// </summary>
        public float DuplicateToleranceMeters = 0.75f;

        /// <summary>Y assigned to every lane point; polylines store XZ only.</summary>
        public float SurfaceHeightMeters;

        /// <summary>Lanes shorter than this are discarded rather than producing a zero-length edge.</summary>
        public float MinimumLaneLengthMeters = 0.25f;

        /// <summary>
        ///     When true (the game default) every vehicle road is built in both directions and each lane
        ///     records its twin. False builds a one-way graph (only the forward lane), which is how a road
        ///     with no opposite lane is represented; a player-blocked car then has nowhere to turn round.
        /// </summary>
        public bool BuildOppositeDirectionLanes = true;

        /// <summary>
        ///     Length over which a lane merges from its junction node into its offset lane centre. Each lane
        ///     therefore starts and ends exactly ON the road endpoint (the welded node), so any two lanes
        ///     that share a node have a zero connector gap no matter which way they turn. Without this, a
        ///     right turn leaves the incoming lane end a full lane width from the outgoing lane start and
        ///     the motion model's 1.5 m connector limit strands the lane.
        /// </summary>
        public float JunctionMergeLengthMeters = 5f;

        /// <summary>
        ///     When true (the game default), a lane starts and ends exactly on its welded node and merges
        ///     into the offset lane over <see cref="JunctionMergeLengthMeters" />. False reproduces the old
        ///     offset-endpoint geometry; the offline harness builds that once as the before/after control.
        /// </summary>
        public bool LaneEndsAtJunctionNodes = true;

        /// <summary>Turn angles at or below this are classified as straight.</summary>
        public float StraightAngleDegrees = 30f;

        /// <summary>Turn angles at or above this are U-turns; they are dropped at junctions of degree 3+.</summary>
        public float UTurnAngleDegrees = 150f;

        /// <summary>How close a node must be to a supplied <see cref="JunctionRecord" /> to use its arms.</summary>
        public float JunctionMatchRadiusMeters = 2.5f;

        /// <summary>Uniform-grid cell size for nearest-lane queries.</summary>
        public float SpatialHashCellSizeMeters = 12f;

        /// <summary>Maximum grid rings a nearest-lane query expands through before giving up.</summary>
        public int SpatialHashQueryRings = 8;

        /// <summary>
        ///     Optional pre-derived junctions (for example <c>JunctionRegistry.Detect(CachedPolylines)</c>).
        ///     When present, each welded node near a record uses
        ///     <see cref="JunctionApproachUtility.TryGetArms" /> for its outgoing arm directions; otherwise
        ///     the node's incident road tangents are used.
        /// </summary>
        public IReadOnlyList<JunctionRecord> JunctionRecords;

        public bool IncludesRoadClass(RoadClass roadClass)
        {
            return (RoadClassFilter & ToFilter(roadClass)) != TrafficRoadClassFilter.None;
        }

        public float ResolveRoadWidth(RoadPolyline road)
        {
            if (road != null && road.widthMeters > 0f) return road.widthMeters;
            return Mathf.Max(0.5f, DefaultRoadWidthMeters);
        }

        /// <summary>
        ///     Derives lane count exactly as <c>PolylineRoadGraphBuilder</c> does (rounded width / lane width),
        ///     because <see cref="RoadPolyline" /> exposes width rather than a lane count.
        /// </summary>
        public int ResolveLaneCount(float widthMeters)
        {
            var laneWidth = Mathf.Max(0.5f, LaneWidthMeters);
            return Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(0f, widthMeters) / laneWidth));
        }

        private static TrafficRoadClassFilter ToFilter(RoadClass roadClass)
        {
            return roadClass switch
            {
                RoadClass.Highway => TrafficRoadClassFilter.Highway,
                RoadClass.Arterial => TrafficRoadClassFilter.Arterial,
                _ => TrafficRoadClassFilter.Local
            };
        }
    }
}
