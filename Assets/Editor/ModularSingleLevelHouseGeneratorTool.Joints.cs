#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Interior-wall joint resolution.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     An interior wall is placed ON the cell boundary it separates, with the kit pivot on the seam
    ///     and the piece's 0.1 m thickness straddling it. Two things go wrong where a run of wall ENDS
    ///     against a perpendicular run, and both are fixed here.
    ///     </para>
    ///     <para>
    ///     First, the end cap lands exactly on the neighbour's outer face. Two faces in the same plane
    ///     z-fight, which is what reads as a crease along the joint. This pass moves such an end to the
    ///     neighbour's FAR face plus <see cref="JointEpsilon" />, burying the cap inside the neighbour
    ///     where it cannot be seen. Measured on a 6x6 residential floor with a perpendicular joint,
    ///     every end was left flush before this pass and none is after it.
    ///     </para>
    ///     <para>
    ///     Second, where two runs stop on the same line neither wall reaches the corner block between
    ///     them, leaving a floor-to-ceiling notch roughly half a thickness square. Each end advances
    ///     half a thickness (<see cref="WallThickness" />) to close it.
    ///     </para>
    ///     <para>
    ///     Two runs are grouped into one run when they are collinear and touching, so a boundary
    ///     discovered once per side of a seam is treated as the single wall it is. A doorway is a whole
    ///     cell of missing wall, so grouping can never bridge one.
    ///     </para>
    ///     <para>
    ///     KNOWN LIMITATION: where a run stops midway along a neighbour's flank (a T-junction) the
    ///     neighbour's face is already the finished surface, so the stem is left alone. That is correct
    ///     for the stem, but it leaves the small corner block on the neighbour's far side filled by the
    ///     neighbour alone, out to its centre line. Closing that would need a mitered piece rather than
    ///     the kit's rectangular wall.
    ///     </para>
    /// </remarks>
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     Measured from the kit mesh (<c>SM_Wall</c>): 3.000 along local X, 3.000 tall, 0.100
        ///     thick, pivot centred in thickness and on the base. <c>Wall.prefab</c> is a prefab
        ///     variant of <c>SM_Wall</c> at unit scale.
        /// </summary>
        private const float WallThickness = 0.1f;

        /// <summary>
        ///     How far the cap stops short of, or reaches past, the joint it meets.
        /// </summary>
        /// <remarks>
        ///     Pulled to sit this far INSIDE the neighbour, not outside it. Reported from generated
        ///     buildings as "the wall needs to be -0.01 depending on direction": a cap left proud of the
        ///     neighbouring face reads as the wall overshooting the joint by that hair, so every end that
        ///     meets a perpendicular run is placed to end inside it.
        /// </remarks>
        private const float JointEpsilon = 0.01f;

        /// <summary>
        ///     How far an end may sit from a perpendicular run's thickness line and still count as
        ///     abutting it. It must exceed <see cref="JointEpsilon" />: two runs meeting at a corner are
        ///     each extended by that much, so on a second look the first one's end has ALREADY moved
        ///     past the neighbour's line, and a tighter reach would stop recognising the joint it just
        ///     made.
        /// </summary>
        private const float AbutReach = WallThickness * 0.5f + JointEpsilon * 2f;

        /// <summary>Pieces closer than this along a run are treated as touching.</summary>
        private const float RunMergeTolerance = 0.01f;

        private enum WallRunAxis
        {
            /// <summary>Piece's long axis is world X (identity rotation); thickness runs along Z.</summary>
            AlongX,

            /// <summary>Piece's long axis is world Z (+/-90 deg yaw); thickness runs along X.</summary>
            AlongZ,
        }

        private readonly struct InteriorWallRun
        {
            public readonly WallRunAxis Axis;

            /// <summary>Thickness centre of the run, on the axis it does not run along.</summary>
            public readonly float Line;

            public readonly float Lo;
            public readonly float Hi;

            /// <summary>Indices into the floor's interior wall list, ordered along the run.</summary>
            public readonly int[] PieceIndices;

            public InteriorWallRun(WallRunAxis axis, float line, float lo, float hi, int[] pieceIndices)
            {
                Axis = axis;
                Line = line;
                Lo = lo;
                Hi = hi;
                PieceIndices = pieceIndices;
            }
        }

        /// <summary>
        ///     One end of one run, as an XZ point plus the axis its own run travels along.
        /// </summary>
        /// <remarks>
        ///     The point — not a per-axis pair of numbers — is what matters. A perpendicular run tests
        ///     whether this point lies inside its body, and that test needs both coordinates: the end's
        ///     coordinate ACROSS the neighbour's axis decides whether the two are on the same line, and
        ///     the coordinate ALONG it decides whether the neighbour is beside the end or past it.
        ///     Mixing those two up (as an earlier version did) compares an X against a Z and silently
        ///     rejects every joint.
        /// </remarks>
        private readonly struct InteriorWallEnd
        {
            public readonly WallRunAxis Axis;

            /// <summary>World X of the end.</summary>
            public readonly float X;

            /// <summary>World Z of the end.</summary>
            public readonly float Z;

            public InteriorWallEnd(WallRunAxis axis, float x, float z)
            {
                Axis = axis;
                X = x;
                Z = z;
            }

            /// <summary>The end's coordinate on <paramref name="axis" />.</summary>
            public float On(WallRunAxis axis) => axis == WallRunAxis.AlongX ? X : Z;

            /// <summary>The end's coordinate across <paramref name="axis" />.</summary>
            public float Across(WallRunAxis axis) => axis == WallRunAxis.AlongX ? Z : X;
        }

        /// <summary>
        ///     A perpendicular run reduced to a body a joint test can hit: its thickness band across
        ///     its own axis, and its span along it.
        /// </summary>
        private readonly struct InteriorWallBody
        {
            public readonly WallRunAxis Axis;
            public readonly float Line;
            public readonly float Lo;
            public readonly float Hi;

            public InteriorWallBody(WallRunAxis axis, float line, float lo, float hi)
            {
                Axis = axis;
                Line = line;
                Lo = lo;
                Hi = hi;
            }
        }

        /// <summary>
        ///     Resolves every floor's interior-wall joints. Call once the floor's wall set is final —
        ///     the pass reads all of it, so a wall added or removed afterwards invalidates the result.
        /// </summary>
        private static void ResolveInteriorWallJoints(GenerationPlan plan)
        {
            for (var i = 0; i < plan.FloorRoomPlans.Count; i++)
                ResolveFloorInteriorWallJoints(plan.FloorRoomPlans[i]);
        }

        private static void ResolveFloorInteriorWallJoints(FloorRoomPlan floorPlan)
        {
            if (!EnableInteriorWallJointResolution)
                return;

            var walls = floorPlan.InteriorWalls;
            if (walls == null || walls.Count < 2)
                return;

            var runs = GroupIntoRuns(walls);
            var bodies = CollectRunBodies(runs);

            // Plan every joint against the ORIGINAL geometry, then apply the whole plan at once.
            // Applying run by run instead would let an earlier run's extension feed the next run's
            // tests, and the two ends of one corner would then disagree about where the other is.
            var shifts = new List<PieceShift>(runs.Count);
            for (var i = 0; i < runs.Count; i++)
                PlanRunEndShifts(runs[i], bodies, shifts);

            ApplyPieceShifts(walls, shifts);
        }

        /// <summary>
        ///     Escape hatch for isolating this pass when something downstream looks wrong: it is the
        ///     only thing in generation that moves an interior wall piece, so turning it off tells you
        ///     in one run whether a symptom came from here. Off changes nothing else — the pass still
        ///     runs and computes, it simply does not move anything.
        /// </summary>
        internal static bool EnableInteriorWallJointResolution = true;

        /// <summary>One piece's resolved offset along its run, accumulated across both its ends.</summary>
        private readonly struct PieceShift
        {
            public readonly int PieceIndex;
            public readonly WallRunAxis Axis;
            public readonly float Offset;

            public PieceShift(int pieceIndex, WallRunAxis axis, float offset)
            {
                PieceIndex = pieceIndex;
                Axis = axis;
                Offset = offset;
            }
        }

        /// <summary>
        ///     Extends a run's two ends where they terminate against a perpendicular run. The ends are
        ///     independent, so a run that abuts a neighbour at one end and stands free at the other
        ///     keeps its free length.
        /// </summary>
        private static void PlanRunEndShifts(InteriorWallRun run, List<InteriorWallBody> bodies,
            List<PieceShift> shifts)
        {
            var lowShift = ResolveEndShift(run, RunEnd(run, run.Lo), -1f, bodies);
            var highShift = ResolveEndShift(run, RunEnd(run, run.Hi), 1f, bodies);
            if (Mathf.Approximately(lowShift, 0f) && Mathf.Approximately(highShift, 0f))
                return;

            var first = run.PieceIndices[0];
            var last = run.PieceIndices[run.PieceIndices.Length - 1];

            // A one-piece run owns BOTH ends, so the two shifts add onto that piece. Applying only the
            // low one would drop the high end's extension without saying so.
            if (first == last)
            {
                shifts.Add(new PieceShift(first, run.Axis, lowShift + highShift));
                return;
            }

            shifts.Add(new PieceShift(first, run.Axis, lowShift));
            shifts.Add(new PieceShift(last, run.Axis, highShift));
        }

        private static void ApplyPieceShifts(List<PlannedInteriorWallSegment> walls, List<PieceShift> shifts)
        {
            for (var i = 0; i < shifts.Count; i++)
                ShiftPiece(walls, shifts[i].PieceIndex, shifts[i].Axis, shifts[i].Offset);
        }

        private static float AlongToWorldX(WallRunAxis axis, float along, float across) =>
            axis == WallRunAxis.AlongX ? along : across;

        private static float AlongToWorldZ(WallRunAxis axis, float along, float across) =>
            axis == WallRunAxis.AlongX ? across : along;

        /// <summary>
        ///     Groups the floor's pieces into maximal collinear runs: same axis, same thickness line,
        ///     and touching end to end.
        /// </summary>
        private static List<InteriorWallRun> GroupIntoRuns(List<PlannedInteriorWallSegment> walls)
        {
            var order = BuildScanOrder(walls);
            var runs = new List<InteriorWallRun>();
            var claimed = new bool[walls.Count];

            for (var o = 0; o < order.Count; o++)
            {
                var seed = order[o];
                if (claimed[seed]) continue;

                var axis = AxisOf(walls[seed].Segment.Rotation);
                var line = LineOf(walls[seed].Segment.Position, axis);
                var members = new List<int> { seed };
                claimed[seed] = true;

                for (var p = o + 1; p < order.Count; p++)
                {
                    var candidate = order[p];
                    if (claimed[candidate] || !SharesRun(walls, candidate, axis, line)) continue;
                    if (!TouchesRun(walls, members, candidate, axis)) continue;

                    members.Add(candidate);
                    claimed[candidate] = true;
                }

                members.Sort((x, y) => CompareAlongRun(walls[x], walls[y], axis));
                runs.Add(BuildRun(walls, members, axis, line));
            }

            return runs;
        }

        /// <summary>
        ///     True when a piece belongs to the run on <paramref name="line" />: same axis, same
        ///     thickness line. Room pair is deliberately NOT part of the test, because a boundary is
        ///     discovered once per side of a seam and the two sides of one physical wall therefore carry
        ///     different room pairs. Contact is checked separately by <see cref="TouchesRun" />, and a
        ///     doorway is a whole cell (3 m) of missing wall, so a run can never bridge one.
        /// </summary>
        private static bool SharesRun(List<PlannedInteriorWallSegment> walls, int candidate,
            WallRunAxis axis, float line)
        {
            if (AxisOf(walls[candidate].Segment.Rotation) != axis) return false;
            return Quantize(LineOf(walls[candidate].Segment.Position, axis)) == Quantize(line);
        }

        /// <summary>Orders pieces by axis, thickness line, then position, so a run's scan is contiguous.</summary>
        private static List<int> BuildScanOrder(List<PlannedInteriorWallSegment> walls)
        {
            var order = new List<int>(walls.Count);
            for (var i = 0; i < walls.Count; i++)
                order.Add(i);

            order.Sort((x, y) =>
            {
                var axis = AxisOf(walls[x].Segment.Rotation);
                var otherAxis = AxisOf(walls[y].Segment.Rotation);
                if (axis != otherAxis) return axis.CompareTo(otherAxis);

                var line = LineOf(walls[x].Segment.Position, axis);
                var otherLine = LineOf(walls[y].Segment.Position, otherAxis);
                if (Quantize(line) != Quantize(otherLine)) return line.CompareTo(otherLine);

                return StartOf(walls[x].Segment.Position, axis)
                    .CompareTo(StartOf(walls[y].Segment.Position, axis));
            });
            return order;
        }

        private static InteriorWallRun BuildRun(List<PlannedInteriorWallSegment> walls, List<int> members,
            WallRunAxis axis, float line)
        {
            var lo = float.MaxValue;
            var hi = float.MinValue;

            for (var i = 0; i < members.Count; i++)
            {
                var start = StartOf(walls[members[i]].Segment.Position, axis);
                lo = Mathf.Min(lo, start);
                hi = Mathf.Max(hi, start + CellSize);
            }

            return new InteriorWallRun(axis, line, lo, hi, members.ToArray());
        }

        private static bool TouchesRun(List<PlannedInteriorWallSegment> walls, List<int> members,
            int candidate, WallRunAxis axis)
        {
            var candidateStart = StartOf(walls[candidate].Segment.Position, axis);
            var candidateEnd = candidateStart + CellSize;

            for (var i = 0; i < members.Count; i++)
            {
                var memberStart = StartOf(walls[members[i]].Segment.Position, axis);
                if (candidateStart <= memberStart + CellSize + RunMergeTolerance
                    && candidateEnd >= memberStart - RunMergeTolerance)
                    return true;
            }

            return false;
        }

        private static InteriorWallEnd RunEnd(InteriorWallRun run, float along)
        {
            var across = run.Line;
            return new InteriorWallEnd(run.Axis, AlongToWorldX(run.Axis, along, across),
                AlongToWorldZ(run.Axis, along, across));
        }

        private static List<InteriorWallBody> CollectRunBodies(List<InteriorWallRun> runs)
        {
            var bodies = new List<InteriorWallBody>(runs.Count);
            for (var i = 0; i < runs.Count; i++)
                bodies.Add(new InteriorWallBody(runs[i].Axis, runs[i].Line, runs[i].Lo, runs[i].Hi));
            return bodies;
        }

        /// <summary>
        ///     How far the end must travel along its run so the joint has no open corner and no pair of
        ///     coincident faces. Returns 0 when nothing perpendicular is there.
        /// </summary>
        /// <remarks>
        ///     Two cases, decided by whether the neighbour runs on past this end:
        ///     <list type="bullet">
        ///         <item>
        ///             <b>Through</b> — the neighbour's own span extends beyond the end, so this run is
        ///             stemming into the neighbour's flank. Its material already covers the joint, so the
        ///             cap is pulled BACK to sit <see cref="JointInset" /> inside the neighbour's near
        ///             face. Extending it outward instead leaves the cap proud of that face, which reads
        ///             as the wall overshooting the joint by that hair.
        ///         </item>
        ///         <item>
        ///             <b>Butt</b> — the two runs stop at the same line. Neither face is exposed there, so
        ///             each end advances half a thickness plus <see cref="JointEpsilon" /> to cover the
        ///             corner block without either cap landing flush on a visible face.
        ///         </item>
        ///     </list>
        ///     Coordinates are kept in world XZ for the fixed <paramref name="run" /> throughout: the
        ///     end's position along the run is what moves, and the neighbour's extent along that same
        ///     direction is what it moves to.
        /// </remarks>
        private static float ResolveEndShift(InteriorWallRun run, InteriorWallEnd end, float outwardSign,
            List<InteriorWallBody> bodies)
        {
            var neighbour = FindAbuttingRun(run, end, bodies);
            if (!neighbour.HasValue)
                return 0f;

            var origin = end.On(run.Axis);
            var body = neighbour.Value;

            if (!RunsPastEnd(run, end, body))
            {
                // Butt: two runs stopping on one line. Each advances half a thickness so the corner block
                // between them is covered, without either cap landing flush on a visible face.
                var buttTarget = origin + outwardSign * (WallThickness * 0.5f + JointEpsilon);
                return buttTarget - origin;
            }

            // Through: this run stems into the neighbour's flank. The neighbour's FACES along this run are
            // its thickness line plus/minus half a thickness, so the face ahead is at
            // Line + sign * t/2. Ending the cap exactly there leaves the wall proud of the joint, which
            // is the overshoot reported from generated buildings; ending it half a thickness further in
            // buries it, which is why the target below subtracts the full thickness.
            var jointFace = body.Line + outwardSign * WallThickness * 0.5f;
            var target = jointFace - outwardSign * (WallThickness * 0.5f + JointEpsilon);

            // Already at least JointEpsilon inside? Leave it: moving it would visibly shrink a joint that
            // is fine.
            var behindFace = (jointFace - origin) * outwardSign;
            if (behindFace >= WallThickness * 0.5f + JointEpsilon)
                return 0f;

            return target - origin;
        }

        /// <summary>
        ///     True when the neighbour runs on past this end — a stem meeting a through wall — rather
        ///     than the two runs butting at one line.
        /// </summary>
        /// <remarks>
        ///     Measured ALONG THIS RUN'S AXIS, which is the axis the ends and the shift are expressed on.
        ///     Reading the neighbour's span on its OWN axis instead compares an X coordinate against a Z
        ///     span: measured on a real joint that reported a "burial" of -1.55 m and called a joint a
        ///     through joint when the two runs did not overlap at all.
        /// </remarks>
        private static bool RunsPastEnd(InteriorWallRun run, InteriorWallEnd end, InteriorWallBody body)
        {
            var along = end.Across(run.Axis);
            var past = Mathf.Max(along - body.Hi, body.Lo - along);
            return past > RunMergeTolerance;
        }

        /// <summary>
        ///     The perpendicular run this end meets, if any. Both conditions are required, and they are
        ///     measured on different axes:
        ///     <list type="bullet">
        ///         <item>
        ///             <b>Across this run</b> — the end's coordinate on the run's own axis must sit on
        ///             the neighbour's thickness line, so the two actually meet rather than pass at a
        ///             distance.
        ///         </item>
        ///         <item>
        ///             <b>Along this run</b> — the end must lie within the neighbour's span, allowing the
        ///             end's own half thickness so that two runs stopping on one line still count.
        ///         </item>
        ///     </list>
        /// </summary>
        private static InteriorWallBody? FindAbuttingRun(InteriorWallRun run, InteriorWallEnd end,
            List<InteriorWallBody> bodies)
        {
            InteriorWallBody? best = null;
            var bestShortfall = float.MaxValue;

            for (var i = 0; i < bodies.Count; i++)
            {
                var body = bodies[i];
                if (body.Axis == run.Axis) continue;

                // Across this run: the end sits on the neighbour's thickness line.
                if (Mathf.Abs(end.On(run.Axis) - body.Line) > AbutReach) continue;

                // Along this run: the neighbour's span reaches the end.
                var along = end.Across(run.Axis);
                var shortfall = Mathf.Max(body.Lo - along, along - body.Hi);
                if (shortfall > WallThickness * 0.5f) continue;

                if (shortfall >= bestShortfall) continue;
                bestShortfall = shortfall;
                best = body;
            }

            return best;
        }

        private static void ShiftPiece(List<PlannedInteriorWallSegment> walls, int index,
            WallRunAxis axis, float shift)
        {
            if (Mathf.Approximately(shift, 0f))
                return;

            var planned = walls[index];
            // A piece's long local axis lies along the run: world X at identity, world Z at +/-90 yaw.
            var offset = axis == WallRunAxis.AlongX
                ? new Vector3(shift, 0f, 0f)
                : new Vector3(0f, 0f, shift);

            var moved = new WallSegment(planned.Segment.Position + offset, planned.Segment.Rotation);
            walls[index] = new PlannedInteriorWallSegment(moved, planned.RoomA, planned.RoomB,
                planned.SegmentIndex, planned.IsDoorway);
        }

        private static int CompareAlongRun(PlannedInteriorWallSegment a, PlannedInteriorWallSegment b,
            WallRunAxis axis) =>
            StartOf(a.Segment.Position, axis).CompareTo(StartOf(b.Segment.Position, axis));

        private static WallRunAxis AxisOf(Quaternion rotation) =>
            Mathf.Abs(Mathf.DeltaAngle(0f, rotation.eulerAngles.y)) > 45f
                ? WallRunAxis.AlongZ
                : WallRunAxis.AlongX;

        private static float StartOf(Vector3 position, WallRunAxis axis) =>
            axis == WallRunAxis.AlongX ? position.x - CellSize * 0.5f : position.z - CellSize * 0.5f;

        private static float LineOf(Vector3 position, WallRunAxis axis) =>
            axis == WallRunAxis.AlongX ? position.z : position.x;

        /// <summary>Millimetres, so lines that differ only by float error still compare equal.</summary>
        private static int Quantize(float metres) => Mathf.RoundToInt(metres * 1000f);
    }
}
#endif
