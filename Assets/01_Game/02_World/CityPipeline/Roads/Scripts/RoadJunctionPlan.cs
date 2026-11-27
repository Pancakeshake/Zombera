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
        private const float ObliqueArmSeamOverlapMeters = 0.2f;

        private readonly Dictionary<long, float> _trimByRoadEnd = new();
        private readonly List<RoadJunctionFill> _fills = new();
        private readonly List<RoadJunctionFill> _joinFills = new();
        private readonly List<RoadJunctionFill> _obliqueFills = new();

        /// <summary>The paved polygons, one per junction that had enough arms to be one.</summary>
        public IReadOnlyList<RoadJunctionFill> Fills => _fills;

        /// <summary>Fills that pave a highway join, for the sidewalk clipper.</summary>
        public IReadOnlyList<RoadJunctionFill> JoinFills => _joinFills;

        /// <summary>Fills where an oblique terminal meets an existing city crossing.</summary>
        public IReadOnlyList<RoadJunctionFill> ObliqueFills => _obliqueFills;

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
            if (roads == null || roads.Count == 0)
                return plan;

            var junctions = JunctionRegistry.Detect(roads);
            for (var j = 0; j < junctions.Count; j++)
                plan.SolveOne(junctions[j], roads, settings);

            plan.AppendTurnaroundFills(roads);

            // The crossing cutter must know which terminal touches are joins: a joined highway terminal
            // is trimmed by this plan, not cut by the crossing test, and a join already inside an existing
            // paved mouth must not cut the city road a second time. The fills carry the kind/material the
            // cutter reads; ordinary junction fills are ignored because they are not highway-dominant.
            RoadCrossingCutter.SetActiveJoinFills(plan._fills);
            return plan;
        }

        private void AppendTurnaroundFills(IReadOnlyList<RoadPolyline> roads)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road == null || road.turnaroundRadiusMeters <= road.widthMeters * 0.5f ||
                    road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var centre = road.pointsXZ[^1];
                var towardStem = road.pointsXZ[^2] - centre;
                var halfWidth = road.widthMeters * 0.5f;
                var radius = road.turnaroundRadiusMeters;
                var cut = Mathf.Sqrt(radius * radius - halfWidth * halfWidth);
                if (towardStem.sqrMagnitude <= (cut + 0.1f) * (cut + 0.1f))
                    continue;

                _trimByRoadEnd[Key(i, atEnd: true)] = cut;
                var outline = BuildTurnaroundOutline(centre, towardStem.normalized, radius, halfWidth);
                _fills.Add(new RoadJunctionFill(centre, outline, JunctionKind.Corner,
                    road.roadClass, halfWidth, towardStem.normalized));
            }
        }

        private static List<Vector2> BuildTurnaroundOutline(
            Vector2 centre, Vector2 towardStem, float radius, float halfWidth)
        {
            const int segments = 20;
            var angle = Mathf.Asin(halfWidth / radius);
            var side = new Vector2(-towardStem.y, towardStem.x);
            var outline = new List<Vector2>(segments + 1);
            for (var i = 0; i <= segments; i++)
            {
                var t = Mathf.Lerp(angle, 2f * Mathf.PI - angle, i / (float)segments);
                outline.Add(centre + radius * (towardStem * Mathf.Cos(t) + side * Mathf.Sin(t)));
            }
            return outline;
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

            // The junction's own paving has to look like the roads it joins, and a junction joins roads that
            // do NOT all share a material: measured on the bench, the local-street sheet
            // (rough_asphalt_66_44) has mean albedo luma 0.183 against the arterial sheet's 0.241, and its
            // ARM green - the smoothness - is 0.252 against 0.521. A junction paved with one fixed material
            // is therefore 32% brighter and twice as shiny as the local streets it meets, which is the grey
            // patch. So the dominant arm is resolved HERE, where the arms are known, and carried on the fill.
            var dominant = ResolveDominantArm(approaches, arms, roads, junction.RoadWidthMeters * 0.5f);
            if (HasCampTrackTerminal(arms, roads))
                dominant.RoadClass = RoadClass.Highway;
            var fill = new RoadJunctionFill(
                junction.PositionXZ,
                polygon,
                junction.Kind,
                dominant.RoadClass,
                dominant.HalfWidthMeters,
                dominant.ApproachDir,
                junction.HasTerminalJoin);
            _fills.Add(fill);
            if (fill.IsHighwayJoin)
                _joinFills.Add(fill);
            if (junction.ReachAlongOutward && !fill.IsHighwayJoin)
                AppendObliqueSidewalkCuts(junction, approaches, arms);

            for (var i = 0; i < approaches.Length && i < arms.Length; i++)
            {
                var arm = arms[i];
                if (!arm.IsValid)
                {
                    // Explicit city through-arms are deliberately unattributed; counting them would
                    // report a join as a junction with broken arms.
                    if (junction.Arms == null)
                        UnattributedArms++;
                    continue;
                }

                float trim;
                if (arm.TerminalJoin || junction.ReachAlongOutward)
                {
                    // A joined terminal can sit inside the mouth; measure from the terminal itself.
                    var points = roads[arm.RoadIndex].pointsXZ;
                    var endpoint = arm.AtEnd ? points[^1] : points[0];
                    trim = RoadJunctionGeometry.ResolveTerminalTrimDistance(
                        endpoint, -approaches[i].ApproachDir, polygon);
                    if (!arm.TerminalJoin)
                        trim = Mathf.Max(0f, trim - ObliqueArmSeamOverlapMeters);
                }
                else
                {
                    // NOTE: casting from the junction centre and casting from `centre + ApproachDir * reach`
                    // were both tried and MEASURED IDENTICAL on the bench (mean gap 1.2903 m, worst 5.2827 m,
                    // asphalt verts unchanged at 3166). The displaced origin was therefore not the cause of
                    // the short highway stub. The displacement is kept because it matches the polygon's own
                    // frame, but do not "fix" it again expecting a change - the cause is elsewhere.
                    var reach = ReachAlongArm(junction.PositionXZ, roads[arm.RoadIndex], arm.AtEnd);
                    var centre = junction.PositionXZ + approaches[i].ApproachDir * reach;
                    trim = RoadJunctionGeometry.ResolveTrimDistance(centre, approaches, i, polygon);
                }

                // A road can border two junctions at one endpoint; the further cut wins.
                var key = Key(arm.RoadIndex, arm.AtEnd);
                _trimByRoadEnd.TryGetValue(key, out var existing);
                _trimByRoadEnd[key] = Mathf.Max(existing, trim);
            }
        }

        private void AppendObliqueSidewalkCuts(JunctionRecord junction, JunctionApproach[] approaches, JunctionArm[] arms)
        {
            for (var i = 0; i < arms.Length; i++)
            {
                if (!arms[i].IsValid)
                    continue;

                var approach = approaches[i];
                var outward = -approach.ApproachDir;
                var side = new Vector2(-outward.y, outward.x) * approach.RoadHalfWidth;
                var origin = junction.PositionXZ;
                var end = origin + outward * (approach.RoadHalfWidth * 2f);
                var outline = new[] { origin - side, end - side, end + side, origin + side };
                _obliqueFills.Add(new RoadJunctionFill(origin, outline, junction.Kind));
            }
        }

        /// <summary>
        ///     The arm whose road owns the junction's paving: the widest one, since that is the road a driver
        ///     reads the surface as belonging to, and it is the same call the junction polygon makes when it
        ///     hulls the arm corridors.
        /// </summary>
        /// <remarks>
        ///     Width is read from each arm's OWN polyline rather than from the approach, because
        ///     <see cref="JunctionApproach.RoadHalfWidth" /> is the junction's width applied to every arm -
        ///     measured on the bench it is 5.000 for all four arms of a junction, including the two arterial
        ///     arms whose roads are 10.000 wide. Ranking on that would pick an arbitrary arm and undo the
        ///     material match this exists for.
        /// </remarks>
        private static (RoadClass RoadClass, float HalfWidthMeters, Vector2 ApproachDir) ResolveDominantArm(
            JunctionApproach[] approaches,
            JunctionArm[] arms,
            IReadOnlyList<RoadPolyline> roads,
            float fallbackHalfWidth)
        {
            var bestClass = RoadClass.Local;
            var bestHalfWidth = fallbackHalfWidth;
            var bestDir = Vector2.right;
            var best = -1f;

            var count = Mathf.Min(approaches?.Length ?? 0, arms?.Length ?? 0);
            for (var i = 0; i < count; i++)
            {
                var arm = arms[i];
                var halfWidth = ResolveArmHalfWidth(arm, roads, fallbackHalfWidth);
                var armClass = ResolveArmClass(arm, roads);
                // A highway arm is the road a driver reads a highway join's surface as belonging to, and
                // it is also the marker the crossing cutter uses to recognise a join fill. Prefer it on a
                // width tie: an augmented X's existing arms inherit the junction's fallback width, which
                // can equal the highway's, and without this the fill would keep the city material and the
                // cutter would miss the join.
                var preferHighway = armClass == RoadClass.Highway && bestClass != RoadClass.Highway;
                if (halfWidth < best - 0.001f)
                    continue;
                if (halfWidth <= best + 0.001f && !preferHighway)
                    continue;

                best = halfWidth;
                bestHalfWidth = halfWidth;
                bestClass = armClass;
                bestDir = approaches[i].ApproachDir;
            }

            return (bestClass, bestHalfWidth, bestDir);
        }

        private static float ResolveArmHalfWidth(JunctionArm arm, IReadOnlyList<RoadPolyline> roads,
            float fallback)
        {
            if (!arm.IsValid || roads == null || arm.RoadIndex >= roads.Count)
                return fallback;

            var width = roads[arm.RoadIndex]?.widthMeters ?? 0f;
            return width > 0.01f ? width * 0.5f : fallback;
        }

        private static RoadClass ResolveArmClass(JunctionArm arm, IReadOnlyList<RoadPolyline> roads)
        {
            if (!arm.IsValid || roads == null || arm.RoadIndex >= roads.Count)
                return RoadClass.Local;

            return roads[arm.RoadIndex]?.roadClass ?? RoadClass.Local;
        }

        private static bool HasCampTrackTerminal(IReadOnlyList<JunctionArm> arms, IReadOnlyList<RoadPolyline> roads)
        {
            foreach (var arm in arms)
            {
                if (arm.IsValid && arm.TerminalJoin && roads[arm.RoadIndex]?.isDirtTrack == true)
                    return true;
            }
            return false;
        }

        /// <summary>
        ///     How far the junction centre sits from the arm's road endpoint.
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

    /// <summary>One junction's paving: its outline, where it is, and which road it belongs to.</summary>
    public sealed class RoadJunctionFill
    {
        public RoadJunctionFill(
            Vector2 centreXZ,
            IReadOnlyList<Vector2> outline,
            JunctionKind kind,
            RoadClass dominantRoadClass = RoadClass.Local,
            float dominantHalfWidthMeters = 5f,
            Vector2 dominantApproachDir = default,
            bool isHighwayJoin = false)
        {
            CentreXZ = centreXZ;
            Outline = outline;
            Kind = kind;
            DominantRoadClass = dominantRoadClass;
            DominantHalfWidthMeters = Mathf.Max(0.5f, dominantHalfWidthMeters);
            IsHighwayJoin = isHighwayJoin;
            _axis = dominantApproachDir.sqrMagnitude > 0.0001f ? dominantApproachDir.normalized : Vector2.right;
            _acrossNormal = new Vector2(-_axis.y, _axis.x);
        }

        public Vector2 CentreXZ { get; }
        public IReadOnlyList<Vector2> Outline { get; }
        public JunctionKind Kind { get; }

        /// <summary>
        ///     True when this fill paves a highway join (or an existing junction that gained a highway
        ///     arm). The block sidewalk clipper stops the near band at these outlines.
        /// </summary>
        public bool IsHighwayJoin { get; }

        /// <summary>
        ///     Road class of the widest arm, so the fill can be paved with the same material that road uses.
        /// </summary>
        public RoadClass DominantRoadClass { get; }

        /// <summary>Half width of the widest arm's carriageway, in metres.</summary>
        public float DominantHalfWidthMeters { get; }

        private readonly Vector2 _axis;
        private readonly Vector2 _acrossNormal;

        /// <summary>
        ///     Fan-triangulates the outline around its centre. The outline is convex by construction
        ///     (<see cref="RoadJunctionGeometry.TryBuildPolygon"/> hulls the arm corridors), so a centre
        ///     fan cannot produce a fold.
        /// </summary>
        public void Triangulate(List<Vector3> verts, List<Vector2> uvs, List<int> tris, float y, float tile)
        {
            var uv1 = new List<Vector3>(Outline.Count + 1);
            Triangulate(verts, uvs, uv1, tris, y, tile);
        }

        /// <summary>
        ///     As <see cref="Triangulate(List{Vector3}, List{Vector2}, List{int}, float, float)"/>, but also
        ///     writes TEXCOORD1 — <c>float3(acrossSigned, alongMeters, halfWidthMeters)</c>.
        /// </summary>
        /// <remarks>
        ///     WHY THE FILL NOW CARRIES A ROAD-RELATIVE CHANNEL. Every road-class material sets
        ///     <c>_AcrossUv = 1</c>, and the shader uses that flag as the gate for ALL road-relative
        ///     features: without uv1 the wheel tracks, the kerb edge dirt and the centre line all resolve
        ///     off a zeroed channel, which piles them onto the centreline. That is exactly the hazard the
        ///     junction emitter warns about. Giving the fill a real uv1 removes the hazard at the source: the
        ///     junction is paved with its dominant road's own material, and now also carries that road's
        ///     across/along frame, so the wheel tracks run INTO the junction and the kerb dirt runs around
        ///     its rim instead of stopping dead at the seam.
        ///     <para>
        ///         The frame is the dominant arm's: <c>axis</c> runs with the traffic, <c>acrossNormal</c> is
        ///         perpendicular to it. <c>across</c> is signed lateral offset over the dominant half width,
        ///         clamped to ±1 to match the strips' contract (-1 at the left kerb, +1 at the right).
        ///     </para>
        /// </remarks>
        public void Triangulate(
            List<Vector3> verts,
            List<Vector2> uvs,
            List<Vector3> uv1,
            List<int> tris,
            float y,
            float tile) =>
            Triangulate(verts, uvs, uv1, tris, _ => y, tile);

        /// <summary>
        ///     As the flat-height overload, but every vertex takes <paramref name="heightAt" /> at its own
        ///     XZ, so the fill follows the ground it spans exactly the way the arm strips do.
        /// </summary>
        /// <remarks>
        ///     A fill sampled once at its centre is flat over its whole polygon. Where that centre sits lower
        ///     than the rim - a junction on a cross-slope, or one whose arms were carved to a level bed - the
        ///     flat fill sinks below the terrain at its edges; measured -2.24 m on seed 1 at (1890, 6711).
        ///     Sampling per vertex keeps the rim on the arms' surface and removes the sink without needing a
        ///     single height for a polygon that is not flat underneath.
        /// </remarks>
        public void Triangulate(
            List<Vector3> verts,
            List<Vector2> uvs,
            List<Vector3> uv1,
            List<int> tris,
            System.Func<Vector2, float> heightAt,
            float tile)
        {
            if (heightAt == null)
                return;

            var count = Outline.Count;
            var centreIndex = verts.Count;

            verts.Add(new Vector3(CentreXZ.x, heightAt(CentreXZ), CentreXZ.y));
            uvs.Add(new Vector2(CentreXZ.x / tile, CentreXZ.y / tile));
            uv1.Add(new Vector3(0f, 0f, DominantHalfWidthMeters));

            for (var i = 0; i < count; i++)
            {
                var p = Outline[i];
                verts.Add(new Vector3(p.x, heightAt(p), p.y));
                uvs.Add(new Vector2(p.x / tile, p.y / tile));
                uv1.Add(ResolveUv1(p));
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

        private Vector3 ResolveUv1(Vector2 pointXZ)
        {
            var offset = pointXZ - CentreXZ;
            var lateral = Vector2.Dot(offset, _acrossNormal);
            var along = Vector2.Dot(offset, _axis);
            var across = Mathf.Clamp(lateral / DominantHalfWidthMeters, -1f, 1f);
            return new Vector3(across, along, DominantHalfWidthMeters);
        }
    }
}
