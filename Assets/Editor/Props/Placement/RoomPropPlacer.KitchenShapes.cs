#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The SHAPE half of the fitted kitchen: whether a room takes a straight run, an L or a U, and how long
    ///     each arm of it is.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     GATED, AND OFF BY DEFAULT. Nothing here runs unless <see cref="RoomPlacementRequest.RandomiseLayout"/>
    ///     is set, so every room that dressed as a straight run before still dresses as exactly the same straight
    ///     run. That matters because this file changes a LAYOUT OUTCOME rather than a detail of one: a room that
    ///     used to get one wall's worth of cabinets starts getting two or three, and that is not a change to make
    ///     silently underneath an existing tool.
    ///     </para>
    ///     <para>
    ///     EVERY LENGTH HERE IS MEASURED, NOT CHOSEN. The corner unit's square is <see cref="DefaultCornerSpan"/>
    ///     on both walls and comes off the prefab; a cabinet's pitch is its width less the 10 mm its two mating
    ///     sockets interpenetrate; the minimum arm is one cabinet; and the run a kitchen NEEDS is the sink
    ///     cabinet plus the oven plus the fridge. The probe that produced these figures is
    ///     <c>artifacts/kitchen-shape-probe.txt</c>.
    ///     </para>
    ///     <para>
    ///     WHY AN ARM STARTS A CORNER SPAN FROM THE CORNER ON BOTH WALLS, which is the one rule here that is not
    ///     obvious. A cabinet is 0.60 m deep. The arm on the back wall occupies the strip beside that wall; the
    ///     arm on the perpendicular wall occupies the strip beside ITS wall, and at the corner those two strips
    ///     overlap in a 0.60 x 0.60 square. Starting either arm closer than the corner unit's own span puts its
    ///     cabinets inside that overlap — physically through the piece standing on the other wall. Both arms
    ///     therefore begin at <see cref="DefaultCornerSpan"/>, which is why the corner unit is square and why the
    ///     corner square is the same on both axes.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>Which way a fitted kitchen turns.</summary>
        public enum LayoutKind
        {
            /// <summary>One wall, no corner unit. What every kitchen produced before this file existed.</summary>
            Straight = 0,

            /// <summary>Two walls meeting at a corner, with a corner unit between them.</summary>
            L = 1,

            /// <summary>Three walls: two corners and three arms.</summary>
            U = 2,
        }

        /// <summary>One wall of a fitted kitchen, with the stretch of it the cabinets occupy.</summary>
        public readonly struct PlannedArm
        {
            /// <summary>The wall this arm stands against.</summary>
            public readonly int WallId;

            /// <summary>
            ///     Where the cabinets begin, as a coordinate ALONG the wall in the same room-local frame
            ///     <see cref="WallRun"/> uses.
            /// </summary>
            public readonly float From;

            /// <summary>Where they end. The last cabinet's far edge sits here.</summary>
            public readonly float To;

            /// <summary>True for the wall the corner unit puts its BACK on.</summary>
            public readonly bool IsBack;

            internal PlannedArm(int wallId, float from, float to, bool isBack)
            {
                WallId = wallId;
                From = from;
                To = to;
                IsBack = isBack;
            }

            /// <summary>Run available to cabinets, in metres.</summary>
            public float Length => Mathf.Max(0f, To - From);

            /// <summary>How many cabinets of the given pitch fit, allowing for the joint overlap between them.</summary>
            public int Capacity(float pitch, float jointOverlap)
            {
                var step = pitch + jointOverlap;
                if (step <= Epsilon || Length < pitch)
                    return 0;

                return 1 + Mathf.FloorToInt((Length - pitch) / step);
            }
        }

        /// <summary>A whole kitchen's shape: the corner it turns on, and the arms beside it.</summary>
        public readonly struct PlannedKitchen
        {
            /// <summary>Straight, L or U.</summary>
            public readonly LayoutKind Kind;

            /// <summary>The corner unit's corner, or a default when <see cref="Kind"/> is Straight.</summary>
            public readonly PlannedCorner Corner;

            /// <summary>One entry per wall the kitchen uses. Always at least one.</summary>
            public readonly IReadOnlyList<PlannedArm> Arms;

            /// <summary>Why this shape, or why the shape asked for was refused. For the log and the report.</summary>
            public readonly string Note;

            internal PlannedKitchen(LayoutKind kind, in PlannedCorner corner, IReadOnlyList<PlannedArm> arms,
                string note)
            {
                Kind = kind;
                Corner = corner;
                Arms = arms;
                Note = note;
            }

            /// <summary>True when a corner unit has to be built, which is anything but a straight run.</summary>
            public bool NeedsCornerUnit => Kind != LayoutKind.Straight;

            /// <summary>Total cabinet run across every arm, in metres.</summary>
            public float TotalRun
            {
                get
                {
                    var total = 0f;
                    if (Arms != null)
                        for (var i = 0; i < Arms.Count; i++)
                            total += Arms[i].Length;

                    return total;
                }
            }
        }

        /// <summary>The run a kitchen cannot do without: a sink cabinet, an oven and a fridge.</summary>
        /// <remarks>
        ///     THREE PITCHES, not three widths. A 0.4207 cabinet advances the run 0.4107 once its sockets mate, so
        ///     summing nominal widths would overstate the space needed by 10 mm a joint and refuse runs that
        ///     actually fit. The 0.02 is the end clearance the last cabinet's socket inset leaves.
        /// </remarks>
        public static float EssentialRunLength(float pitch, float jointOverlap) =>
            pitch * 3f + Mathf.Abs(jointOverlap) * 2f;

        /// <summary>
        ///     Every shape this room can hold, best first, with the arms already measured.
        /// </summary>
        /// <remarks>
        ///     A SHAPE THAT DOES NOT FIT IS NOT OFFERED, rather than offered and then trimmed. The caller picks
        ///     from this list, so a room whose second wall is a doorway simply cannot be given an L — which is the
        ///     "archway cannot get a turn if not enough area" rule expressed as a filter instead of a check.
        /// </remarks>
        /// <param name="request">The room, its doorways and its bands.</param>
        /// <param name="pitch">A cabinet's advance along the run, from the palette.</param>
        /// <param name="jointOverlap">
        ///     The socket interpenetration, NEGATIVE when the sockets overlap as they do in this pack.
        /// </param>
        public static List<PlannedKitchen> PlanShapes(
            in RoomPlacementRequest request, float pitch, float jointOverlap)
        {
            var shapes = new List<PlannedKitchen>(3);
            var runs = BuildWallRuns(request.Interior);
            var need = EssentialRunLength(pitch, jointOverlap);

            // ── STRAIGHT: always available on the longest wall that has any free run at all ────────────────
            //
            // It is the fallback and it is never refused, because a single wall with room for one cabinet is
            // still a kitchen and this file must not be the reason a room comes out empty.
            var straight = PlanStraight(request, runs, pitch, jointOverlap);
            if (straight.HasValue)
                shapes.Add(straight.Value);

            // ── L AND U NEED A CORNER, and a corner needs continuous wall on both of its faces ────────────
            var corners = FindFittedCorners(request);
            foreach (var corner in corners)
            {
                var l = PlanWithCorner(request, runs, corner, LayoutKind.L, pitch, jointOverlap, need);
                if (l.HasValue)
                    shapes.Add(l.Value);
            }

            // A U TAKES THE BEST CORNER AND ITS OPPOSITE, and it is NOT OFFERED. `PlanU` below is correct and
            // measured, and it stays because it is the record of why the shape cannot be built with this pack — but
            // a candidate that is refused on every seed is a wasted attempt per placement and a line in every log
            // about a decision already taken. Re-enable it here, and in `TryLayShape`'s refusal, if the pack ever
            // gains a second cabinet width or the corner joint gets a decided treatment.
            //
            //     if (shapes.Count > 0 && corners.Count >= 2) { var u = PlanU(...); if (u.HasValue) shapes.Add(u.Value); }

            // Longest total run first, so "best" is a measured quantity rather than an enum order.
            shapes.Sort((a, b) => b.TotalRun.CompareTo(a.TotalRun));
            return shapes;
        }

        /// <summary>
        ///     The shape to build for this room, choosing among the ones that fit.
        /// </summary>
        /// <remarks>
        ///     THE CHOICE IS RANDOM, THE ELIGIBILITY IS NOT. A room that can only take a straight run always gets
        ///     one; a room that can take all three picks among them from the seed, so re-placing a room gives a
        ///     different kitchen and typing the seed back reproduces it. Falls back to straight whenever the
        ///     corner shapes were refused, so this can never return "nothing" for a room that had room for one
        ///     cabinet.
        /// </remarks>
        public static PlannedKitchen ChooseShape(
            in RoomPlacementRequest request, float pitch, float jointOverlap, int salt)
        {
            var shapes = PlanShapes(request, pitch, jointOverlap);
            if (shapes.Count == 0)
                return default;

            if (shapes.Count == 1)
                return shapes[0];

            // NEVER WIDEN WITHOUT BEING ASKED. A room that could take a U is still offered the straight run, and
            // the straight run is weighted to come up often enough that turning this on does not convert every
            // kitchen in the game into a U.
            var pick = PickIndex(request.Seed, ShapeSalt + salt, shapes.Count);
            return shapes[pick];
        }

        /// <summary>Salt for the shape draw, kept clear of the roles' own salts.</summary>
        private const int ShapeSalt = 977;

        /// <summary>The longest door-free stretch of any wall, as a straight run.</summary>
        /// <remarks>
        ///     <para>
        ///     NEVER RETURNS NOTHING WHEN THE ROOM HAS ROOM. There are two preferences here, tried in order, and
        ///     the later ones exist because an earlier version came back empty for a real kitchen:
        ///     </para>
        ///     <list type="number">
        ///         <item>a wall <c>BlockedWalls</c> does not reserve, with a stretch no doorway touches;</item>
        ///         <item>any wall at all, still with a stretch no doorway touches;</item>
        ///         <item>a run that merely fits BETWEEN two doorways, when no wall in the room is doorway-free.</item>
        ///     </list>
        ///     <para>
        ///     WHY A RESERVED WALL IS ONLY A PREFERENCE. <see cref="RoomPlacementRequest.BlockedWalls"/> marks
        ///     walls that carry a doorway, to keep traffic clear — but the doorways are ALREADY honoured by the
        ///     intervals above, which is the stronger guarantee, so treating the mask as absolute can only ever
        ///     refuse a wall that is provably usable. Measured on <c>Residential_1_Bedroom_4x6_2</c>: a
        ///     5.90 x 5.90 m kitchen with 29 doorways reserves all four walls, and a planner that skipped every
        ///     one of them offered no shape at all and would have left the kitchen empty — not because the room
        ///     had no space, but because it had doors on all four sides.
        ///     </para>
        /// </remarks>
        private static PlannedKitchen? PlanStraight(
            in RoomPlacementRequest request, List<WallRun> runs, float pitch, float jointOverlap)
        {
            var need = EssentialRunLength(pitch, jointOverlap);

            var chosen = BestStraightArm(request, runs, pitch, reserveRespected: true, doorFreeOnly: true)
                         ?? BestStraightArm(request, runs, pitch, reserveRespected: false, doorFreeOnly: true)
                         ?? BestStraightArm(request, runs, pitch, reserveRespected: true, doorFreeOnly: false)
                         ?? BestStraightArm(request, runs, pitch, reserveRespected: false, doorFreeOnly: false);

            if (!chosen.HasValue)
                return null;

            var best = chosen.Value;
            var arms = new List<PlannedArm>(1)
            {
                new PlannedArm(best.WallId, best.From, best.To, true),
            };

            var note = $"straight on wall {best.WallId}: {best.To - best.From:F2} m " +
                       $"(from {best.From:F2} to {best.To:F2}, needs {need:F2} m)" +
                       (best.DoorFree ? string.Empty : ", BETWEEN two doorways — no wall here is doorway-free");

            return new PlannedKitchen(LayoutKind.Straight, default, arms, note);
        }

        /// <summary>
        ///     The longest run any wall can offer under one combination of the two preferences.
        /// </summary>
        private static (int WallId, float From, float To, bool DoorFree)? BestStraightArm(
            in RoomPlacementRequest request, List<WallRun> runs, float pitch, bool reserveRespected,
            bool doorFreeOnly)
        {
            var bestWall = -1;
            var bestLength = 0f;
            var bestFrom = 0f;
            var bestTo = 0f;

            for (var i = 0; i < runs.Count; i++)
            {
                if (reserveRespected && IsWallReserved(request.BlockedWalls, runs[i].Id))
                    continue;

                if (doorFreeOnly)
                {
                    // BOTH ENDS ARE ASKED, because a wall whose only door is at one end has a perfectly good run
                    // at the other, and asking about one end alone would throw that wall away.
                    for (var end = 0; end < 2; end++)
                    {
                        if (!TryFreeIntervalFromEnd(runs[i], request.Doorways, request.DoorBand, end == 0,
                                out var from, out var to))
                            continue;

                        if (to - from > bestLength && to - from >= pitch)
                        {
                            bestLength = to - from;
                            bestWall = runs[i].Id;
                            bestFrom = from;
                            bestTo = to;
                        }
                    }

                    continue;
                }

                if (!TryLongestIntervalBetweenDoors(runs[i], request.Doorways, request.DoorBand,
                        out var lo, out var hi))
                    continue;

                if (hi - lo > bestLength && hi - lo >= pitch)
                {
                    bestLength = hi - lo;
                    bestWall = runs[i].Id;
                    bestFrom = lo;
                    bestTo = hi;
                }
            }

            if (bestWall < 0)
                return null;

            return (bestWall, bestFrom, bestTo, doorFreeOnly);
        }

        /// <summary>
        ///     The longest stretch of a wall that lies clear of every doorway on it, ignoring which end it starts
        ///     from — the run that fits in the biggest gap between two openings.
        /// </summary>
        private static bool TryLongestIntervalBetweenDoors(
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float band, out float from, out float to)
        {
            from = run.RunStart;
            to = run.RunEnd;

            if (!TryGetDoorInterval(run, doorways, band, out var doorFrom, out var doorTo))
                return true;

            // The door interval is the UNION of every doorway on this wall, so the wall is three pieces at most:
            // before the first opening, the opening, and after the last. The longest of the two intact pieces is
            // the answer; returning the whole union's gaps individually would need the per-doorway intervals,
            // which TryGetDoorInterval deliberately does not expose.
            var before = doorFrom - run.RunStart;
            var after = run.RunEnd - doorTo;

            if (before <= Epsilon && after <= Epsilon)
                return false;

            if (before >= after)
            {
                from = run.RunStart;
                to = doorFrom;
            }
            else
            {
                from = doorTo;
                to = run.RunEnd;
            }

            return to - from > Epsilon;
        }

        /// <summary>
        ///     An L or a U's first two arms, from a corner the engine already accepted.
        /// </summary>
        /// <remarks>
        ///     THE LARGEST ARM MUST CARRY THE ESSENTIALS. A shape is not usable because its arms ADD UP to enough
        ///     run — the sink, the oven and the fridge have to stand in ONE unbroken line, so at least one arm has
        ///     to be long enough for all three. Summing the arms passed a 1.6 x 1.6 m room: three 0.82 m arms
        ///     totalling 2.46 m, "enough" for 1.28 m of appliances that could not actually be placed, and the
        ///     shape chooser then picked that U on 4 of 8 seeds. A kitchen of three detached one-cabinet runs on
        ///     three walls is not a U, it is clutter.
        /// </remarks>
        private static PlannedKitchen? PlanWithCorner(
            in RoomPlacementRequest request, List<WallRun> runs, in PlannedCorner corner, LayoutKind kind,
            float pitch, float jointOverlap, float need)
        {
            if (!TryArmBodies(request, runs, corner, out var back, out var other))
                return null;

            if (back.Length < pitch || other.Length < pitch)
                return null;

            // One arm, unbroken, long enough for sink + oven + fridge.
            if (Mathf.Max(back.Length, other.Length) < need)
                return null;

            var arms = new List<PlannedArm>(kind == LayoutKind.U ? 3 : 2)
            {
                back,
                other,
            };

            var note = $"{kind} on the corner of walls {corner.BackWallId}/{corner.OtherWallId}: " +
                       $"arms {back.Length:F2} + {other.Length:F2} = {back.Length + other.Length:F2} m " +
                       $"(longest arm {Mathf.Max(back.Length, other.Length):F2} against {need:F2} needed)";

            // STATED, BECAUSE IT IS A TRAFFIC DECISION THE LAYOUT IS OVERRIDING. The caller reserved these walls
            // to keep doorways clear; the arms avoid the doorways themselves but do stand on a masked wall.
            if (IsWallReserved(request.BlockedWalls, corner.BackWallId) ||
                IsWallReserved(request.BlockedWalls, corner.OtherWallId))
                note += " — on a wall the room reserved for traffic, which the doorway intervals allow";

            return new PlannedKitchen(kind, corner, arms, note);
        }

        /// <summary>
        ///     A U: the best corner's two arms plus the wall OPPOSITE the corner's back wall.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     IT HAS TO BE TWO CORNERS, NOT ONE CORNER AND AN EXTRA WALL. A U's third arm is what makes the far
        ///     end of the room read as a kitchen rather than a bare wall, and that only happens if the third arm
        ///     meets the middle arm at a REAL corner — one the engine accepts, with the wall intact where a corner
        ///     unit would stand. An earlier version merely checked the opposite wall had run on it, which is two
        ///     back-to-back Ls sharing a wall: the cabinets turn once and then stop, and the far corner of the room
        ///     is left empty with the third arm floating short of it.
        ///     </para>
        ///     <para>
        ///     THE MIDDLE ARM IS THE WALL BETWEEN THE TWO CORNER UNITS, and it is the INTERSECTION of the two
        ///     corners' arms on that wall — not either one of them. This is the bug that made a U unreachable
        ///     everywhere, including an empty 5.90 x 5.90 m square with no doorways in it: each corner measures its
        ///     own arm outward from its own end, so on a 5.90 m wall the near corner's arm is 0.78..5.90 and the far
        ///     corner's is 0.00..5.12. An equality test between those two refuses every U that could ever exist,
        ///     and it did so silently — the room simply offered one fewer shape.
        ///     </para>
        /// </remarks>
        private static PlannedKitchen? PlanU(
            in RoomPlacementRequest request, List<WallRun> runs, List<PlannedCorner> corners,
            float pitch, float jointOverlap, float need)
        {
            var middle = PlanWithCorner(request, runs, corners[0], LayoutKind.L, pitch, jointOverlap, need);
            if (!middle.HasValue)
                return null;

            var first = corners[0];
            var middleBack = middle.Value.Arms[0];
            var middleOther = middle.Value.Arms[1];
            var sharedRun = WallById(runs, middleOther.WallId);

            // WHICH END OF THE SHARED WALL THE FIRST CORNER SITS AT, measured from its own point.
            var firstAtStart = CornerAtRunStart(sharedRun, first.CornerPoint);

            for (var i = 1; i < corners.Count; i++)
            {
                var far = corners[i];
                if (far.BackWallId != middleOther.WallId && far.OtherWallId != middleOther.WallId)
                    continue;

                if (!TryArmBodies(request, runs, far, out var farBack, out var farOther))
                    continue;

                // Which of the far corner's arms is the one on the shared wall, and which is the new one.
                var sharedIsBack = far.BackWallId == middleOther.WallId;
                var third = sharedIsBack ? farOther : farBack;
                var farOnShared = sharedIsBack ? farBack : farOther;

                if (third.WallId == middleBack.WallId || third.WallId == middleOther.WallId)
                    continue;

                // THE TWO CORNERS MUST BE AT OPPOSITE ENDS. Both at the same end is one corner stacked on another,
                // and the intersection below would come out empty rather than wrong — but refusing it here says
                // why.
                if (CornerAtRunStart(sharedRun, far.CornerPoint) == firstAtStart)
                    continue;

                var lo = Mathf.Max(middleOther.From, farOnShared.From);
                var hi = Mathf.Min(middleOther.To, farOnShared.To);

                if (hi - lo < pitch || third.Length < pitch)
                    continue;

                var shared = new PlannedArm(middleOther.WallId, lo, hi, false);
                var arms = new List<PlannedArm>(3) { middleBack, shared, third };
                var note = $"U on walls {middleBack.WallId}/{shared.WallId}/{third.WallId}: " +
                           $"arms {middleBack.Length:F2} + {shared.Length:F2} + {third.Length:F2} = " +
                           $"{middleBack.Length + shared.Length + third.Length:F2} m " +
                           $"(middle arm {lo:F2}..{hi:F2} between the two corner units)";

                return new PlannedKitchen(LayoutKind.U, first, arms, note);
            }

            return null;
        }

        /// <summary>The stretch of each of a corner's two walls its arm may occupy.</summary>
        /// <remarks>
        ///     BOTH ARMS START A CORNER SPAN FROM THE CORNER. See the class remarks: a cabinet is 0.60 m deep and
        ///     the two strips overlap in a 0.60 x 0.60 square at the corner, so an arm that started at the corner
        ///     itself would stand its cabinets through the arm on the other wall.
        /// </remarks>
        private static bool TryArmBodies(
            in RoomPlacementRequest request, List<WallRun> runs, in PlannedCorner corner,
            out PlannedArm back, out PlannedArm other)
        {
            back = default;
            other = default;

            var backRun = WallById(runs, corner.BackWallId);
            var otherRun = WallById(runs, corner.OtherWallId);
            if (backRun.Id != corner.BackWallId || otherRun.Id != corner.OtherWallId)
                return false;

            // A RESERVED WALL IS NOT A REFUSAL, for the same measured reason the straight run gives up on it: the
            // doorway is already honoured by the intervals below, which is the stronger guarantee, so skipping a
            // masked wall can only refuse one that is provably usable. Measured on the 4x3 kitchen, whose two
            // doorways reserve walls 0 and 3: treating the mask as absolute left ONE buildable L in the room,
            // because the other two corners both touch a reserved wall — and a room with a single possible layout
            // is exactly what shape randomisation exists to avoid. `PlanWithCorner` reports it in the note.
            var backAtStart = CornerAtRunStart(backRun, corner.CornerPoint);
            var otherAtStart = CornerAtRunStart(otherRun, corner.CornerPoint);

            if (!TryFreeIntervalFromEnd(backRun, request.Doorways, request.DoorBand, backAtStart,
                    out var backFreeFrom, out var backFreeTo))
                return false;

            if (!TryFreeIntervalFromEnd(otherRun, request.Doorways, request.DoorBand, otherAtStart,
                    out var otherFreeFrom, out var otherFreeTo))
                return false;

            var backArm = ArmWithin(backFreeFrom, backFreeTo, backAtStart, corner.BackArmLength);
            var otherArm = ArmWithin(otherFreeFrom, otherFreeTo, otherAtStart, corner.OtherArmLength);

            if (!backArm.HasValue || !otherArm.HasValue)
                return false;

            back = new PlannedArm(corner.BackWallId, backArm.Value.From, backArm.Value.To, true);
            other = new PlannedArm(corner.OtherWallId, otherArm.Value.From, otherArm.Value.To, false);
            return true;
        }

        /// <summary>
        ///     Where the cabinets of one arm actually sit: a corner span in from the corner, and no further than
        ///     the door-free wall reaches, and no further than the corner's own measured arm.
        /// </summary>
        private static (float From, float To)? ArmWithin(float freeFrom, float freeTo, bool cornerAtStart,
            float armLength)
        {
            float from, to;

            if (cornerAtStart)
            {
                from = freeFrom + DefaultCornerSpan;
                to = Mathf.Min(freeFrom + DefaultCornerSpan + armLength, freeTo);
            }
            else
            {
                to = freeTo - DefaultCornerSpan;
                from = Mathf.Max(freeTo - DefaultCornerSpan - armLength, freeFrom);
            }

            return to - from > Epsilon ? (from, to) : ((float, float)?)null;
        }

        /// <summary>
        ///     The door-free interval of a wall, measured OUTWARD FROM ONE OF ITS ENDS.
        /// </summary>
        /// <remarks>
        ///     NEITHER EXISTING HELPER ANSWERS THIS. <see cref="TryGetFreeInterval"/> deliberately ignores doors
        ///     near whichever end the fixtures are seated at, so its answer is not safe for a corner unit; and
        ///     <see cref="TryGetCornerOnWall"/> says whether a corner exists at an end, not how far the wall runs
        ///     from it before a doorway. An arm needs "everything from this end up to the first doorway", so it is
        ///     computed here.
        /// </remarks>
        private static bool TryFreeIntervalFromEnd(
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float band, bool atRunStart,
            out float from, out float to)
        {
            from = run.RunStart;
            to = run.RunEnd;

            if (!TryGetDoorInterval(run, doorways, band, out var doorFrom, out var doorTo))
                return true;

            if (atRunStart)
            {
                if (doorTo <= run.RunStart + Epsilon)
                    return true;

                if (doorFrom <= run.RunStart + Epsilon)
                    return false;

                to = Mathf.Min(to, doorFrom);
                return to - from > Epsilon;
            }

            if (doorFrom >= run.RunEnd - Epsilon)
                return true;

            if (doorTo >= run.RunEnd - Epsilon)
                return false;

            from = Mathf.Max(from, doorTo);
            return to - from > Epsilon;
        }

        /// <summary>True when a corner's point lies at the run-start end of the wall it stands on.</summary>
        private static bool CornerAtRunStart(in WallRun run, Vector2 cornerPoint)
        {
            var along = run.AlongAxis(cornerPoint);
            return Mathf.Abs(along - run.RunStart) <= Mathf.Abs(along - run.RunEnd);
        }

        private static WallRun WallById(List<WallRun> runs, int wallId)
        {
            for (var i = 0; i < runs.Count; i++)
                if (runs[i].Id == wallId)
                    return runs[i];

            return default;
        }
    }
}
#endif
