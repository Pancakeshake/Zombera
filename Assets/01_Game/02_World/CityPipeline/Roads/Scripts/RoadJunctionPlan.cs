using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Where a junction is and how much of each approach road must be cut back to meet it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS EXISTS AT ALL. Roads are swept from whole polylines, so where two cross they are
    ///         laid on top of each other. Measured on the junction bench: every asphalt vertex sat at
    ///         y = 0.1300 with a Y-extent of 0.0000, so two crossing strips were EXACTLY coplanar - they
    ///         z-fight, and each one's painted centre line runs straight through the intersection.
    ///     </para>
    ///     <para>
    ///         SCOPE, AND WHAT WAS TRIED AND REVERTED. This trims the END of an approach road. That is
    ///         the correct and sufficient treatment for a road that terminates at a junction, which is
    ///         what a T junction stem does, and it is what this class is for.
    ///     </para>
    ///     <para>
    ///         An attempt to ALSO cut roads that pass straight through a junction - splitting each one
    ///         into arms at the crossing - was written and then REVERTED: it corrupted the curved roads
    ///         at the city edge. The reason is worth keeping. Splitting a polyline at an arbitrary
    ///         arc-length breaks the correspondence between the outer and inner edge runs that
    ///         <see cref="RoadMeshBuilder.BuildBeveledBandMeshBetweenPolylines"/> and the kerb/edge
    ///         offsetting rely on, and a curve is exactly where that correspondence is load-bearing.
    ///         Doing this properly means splitting the ordered polyline BEFORE any edge offsetting is
    ///         derived from it, not inserting sampled points into an already-offset run.
    ///     </para>
    /// </remarks>
    public sealed class RoadJunctionPlan
    {
        /// <summary>How far a road endpoint may sit from a junction centre and still belong to it.</summary>
        private const float EndpointMatchMeters = 6f;

        private readonly Dictionary<long, float> _trimByRoadEnd = new();
        private readonly List<RoadJunctionFill> _fills = new();

        /// <summary>The paved polygons, one per junction that had enough arms to be one.</summary>
        public IReadOnlyList<RoadJunctionFill> Fills => _fills;

        /// <summary>Junctions that produced a polygon, for logging.</summary>
        public int SolvedJunctions => _fills.Count;

        /// <summary>Arms that could not be attributed to a road endpoint, for logging.</summary>
        public int UnattributedArms { get; private set; }

        /// <summary>
        ///     How far the given end of the given polyline is cut back. Zero when this road end is not
        ///     at a junction.
        /// </summary>
        public float TrimDistance(int roadIndex, bool atEnd) =>
            _trimByRoadEnd.TryGetValue(Key(roadIndex, atEnd), out var trim) ? trim : 0f;

        /// <summary>
        ///     Detects the junctions among <paramref name="roads"/> and works out every arm's trim.
        ///     Returns a plan with no fills when there is nothing to solve, so callers need not null-check.
        /// </summary>
        public static RoadJunctionPlan Build(IReadOnlyList<RoadPolyline> roads, RoadNetworkSettings settings)
        {
            var plan = new RoadJunctionPlan();
            if (roads == null || roads.Count < 2)
                return plan;

            var junctions = JunctionRegistry.Detect(roads);
            for (var j = 0; j < junctions.Count; j++)
                plan.SolveOne(junctions[j], roads, settings);

            return plan;
        }

        private void SolveOne(
            JunctionRecord junction,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings)
        {
            // Corner junctions are two arms meeting at a bend: there is no crossing surface to pave, and
            // RoadJunctionGeometry refuses fewer than three arms anyway.
            if (junction.Kind == JunctionKind.Corner)
                return;

            if (!JunctionApproachUtility.TryGetArms(junction, roads, settings, out var approaches, out var arms))
                return;

            var polygon = RoadJunctionGeometry.TryBuildPolygon(junction.PositionXZ, approaches);
            if (polygon == null || polygon.Count < 3)
                return;

            _fills.Add(new RoadJunctionFill(junction.PositionXZ, polygon, junction.Kind));

            for (var i = 0; i < approaches.Length && i < arms.Length; i++)
            {
                var arm = arms[i];
                if (!arm.IsValid)
                {
                    UnattributedArms++;
                    continue;
                }

                // The junction names its own road width; trimming by the arm's own half-width cannot
                // leave the arm overlapping the surface it was meant to clear.
                var reach = ReachAlongArm(junction.PositionXZ, roads[arm.RoadIndex], arm.AtEnd);
                var centre = junction.PositionXZ + approaches[i].ApproachDir * reach;
                var trim = RoadJunctionGeometry.ResolveTrimDistance(centre, approaches, i, polygon);

                // A road can border two junctions at one endpoint; the further cut wins.
                var key = Key(arm.RoadIndex, arm.AtEnd);
                _trimByRoadEnd.TryGetValue(key, out var existing);
                _trimByRoadEnd[key] = Mathf.Max(existing, trim);
            }
        }

        /// <summary>
        ///     How far the junction centre sits from the arm's road endpoint. The trim distances the
        ///     polygon reports are measured from the junction centre, while the polyline is shortened
        ///     from its endpoint, so the two have to be put on the same origin.
        /// </summary>
        private static float ReachAlongArm(Vector2 junctionPos, RoadPolyline road, bool atEnd)
        {
            var points = road?.pointsXZ;
            if (points == null || points.Count < 2)
                return 0f;

            var endpoint = atEnd ? points[^1] : points[0];
            return Vector2.Distance(junctionPos, endpoint);
        }

        private static long Key(int roadIndex, bool atEnd) => ((long)roadIndex << 1) | (atEnd ? 1L : 0L);
    }

    /// <summary>One junction's paving: its outline and where it is.</summary>
    public sealed class RoadJunctionFill
    {
        public RoadJunctionFill(Vector2 centreXZ, IReadOnlyList<Vector2> outline, JunctionKind kind)
        {
            CentreXZ = centreXZ;
            Outline = outline;
            Kind = kind;
        }

        public Vector2 CentreXZ { get; }
        public IReadOnlyList<Vector2> Outline { get; }
        public JunctionKind Kind { get; }

        /// <summary>
        ///     Fan-triangulates the outline around its centre. The outline is convex by construction
        ///     (<see cref="RoadJunctionGeometry.TryBuildPolygon"/> hulls the arm corridors), so a centre
        ///     fan cannot produce a fold.
        /// </summary>
        public void Triangulate(List<Vector3> verts, List<Vector2> uvs, List<int> tris, float y, float tile)
        {
            var count = Outline.Count;
            var centreIndex = verts.Count;

            verts.Add(new Vector3(CentreXZ.x, y, CentreXZ.y));
            uvs.Add(new Vector2(CentreXZ.x / tile, CentreXZ.y / tile));

            for (var i = 0; i < count; i++)
            {
                var p = Outline[i];
                verts.Add(new Vector3(p.x, y, p.y));
                uvs.Add(new Vector2(p.x / tile, p.y / tile));
            }

            for (var i = 0; i < count; i++)
            {
                var a = centreIndex + 1 + i;
                var b = centreIndex + 1 + (i + 1) % count;
                // Wound so the face points up, matching the strip windings it abuts.
                tris.Add(centreIndex);
                tris.Add(b);
                tris.Add(a);
            }
        }
    }
}
