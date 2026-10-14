#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The KITCHEN half of <see cref="RoomPropPlacer"/>: where a fitted run may legally stand, how long each
    ///     arm of it is, and how much of that arm the cabinets actually fill.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS IS A PLANNER AND NOT A BUILDER. Everything downstream of "a corner unit goes here and the run
    ///     is this long" already exists and is measured: <c>PropSnapSockets.TryMateTo</c> chains modules to
    ///     0.0005 mm, the sink registration seats a basin on four corner sockets to 1.9 mm, and the corner
    ///     turn is pinned to 90 degrees. What did NOT exist was any answer to WHICH corner, HOW LONG, and HOW
    ///     MANY — every run built so far hardcoded its own room (<c>RoomHalf = 3f</c>, a literal
    ///     <c>WallRunFrontZ = -2.3998f</c>, a four-item <c>ArmAPlan</c>). This file is the missing planner, and
    ///     it is pure geometry so it can be tested without opening a scene.
    ///     </para>
    ///     <para>
    ///     THE CORNER RULE IS NOT "TWO WALLS MEET". Every pair of adjacent walls meets in a corner; only some of
    ///     those corners can hold a corner unit, and the difference is measured, not chosen. A corner unit's WALL
    ///     faces are its local +Z and +X (fixed by the mesh — the plan notch is cut from the (X-, Z-) corner, so
    ///     the two opposite faces are the wall faces). Putting the back on a given wall FORCES the rotation, and
    ///     that forced rotation must then land the other wall face on the other wall. Two of the room's four
    ///     corners satisfy that with the back on the Z wall; the other two satisfy it ONLY with the back on the X
    ///     wall. See <see cref="CornerUnitRotation"/>.
    ///     </para>
    ///     <para>
    ///     THE FAILURE MODE THIS PREVENTS IS INVISIBLE TO EVERY CLEARANCE CHECK. Forcing the back onto the Z wall
    ///     at all four corners leaves the two wrong ones seated flush on both walls, sockets coincident, joint
    ///     gaps at 0.0000 mm and the turn at exactly 90 degrees — and facing backwards, with the notch buried in
    ///     the plaster. No socket measurement, overlap test or wall-clearance test can see it, because every one
    ///     of them only asks whether the piece is FLUSH. So the notch is tested explicitly here, and a corner
    ///     whose notch does not face into the room is REJECTED rather than placed.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>
        ///     How much wall a corner unit consumes along EACH of the two walls it stands against, in metres.
        /// </summary>
        /// <remarks>
        ///     MEASURED FROM THE PREFAB, not chosen: every corner cabinet in the pack reports a 0.780526 m run and
        ///     the same 0.780526 m protrusion, so the square it occupies is the same on both axes. It is a
        ///     parameter rather than a constant because the value belongs to the asset, and a different corner
        ///     unit would move it.
        /// </remarks>
        public const float DefaultCornerSpan = 0.780526f;

        /// <summary>
        ///     The shortest arm worth starting a run on. Below this the arm is not a run, it is a gap.
        /// </summary>
        /// <remarks>
        ///     A single 0.42 m base unit plus its share of joints is about 0.43 m; 0.55 m admits exactly one
        ///     straight and nothing else, which is the honest reading of a stub wall.
        /// </remarks>
        public const float DefaultMinArmLength = 0.55f;

        /// <summary>Which of a corner's two walls the corner unit puts its BACK on.</summary>
        /// <remarks>
        ///     Not a preference — for a given corner only one of the two assignments admits a rotation at all,
        ///     which is the arithmetic in <see cref="CornerUnitRotation"/>.
        /// </remarks>
        public enum CornerBackWall
        {
            /// <summary>The back goes on the wall that runs along Z (wall id 0 or 2).</summary>
            AlongZ = 0,

            /// <summary>The back goes on the wall that runs along X (wall id 1 or 3).</summary>
            AlongX = 1,
        }

        /// <summary>
        ///     One corner of the room that can carry a fitted run, with both arms already measured.
        /// </summary>
        /// <remarks>
        ///     ROOM-LOCAL, like every other type here: XZ with the origin at the floor rectangle's
        ///     <c>(xMin, zMin)</c> corner. <see cref="CornerPoint"/> is the inner corner itself — where the two
        ///     wall FACES meet — not the corner unit's pivot.
        /// </remarks>
        public readonly struct PlannedCorner
        {
            /// <summary>The wall the corner unit's back stands against.</summary>
            public readonly int BackWallId;

            /// <summary>The wall the corner unit's other wall face stands against.</summary>
            public readonly int OtherWallId;

            /// <summary>Which wall the back went on, so the caller can rebuild the rotation.</summary>
            public readonly CornerBackWall BackOn;

            /// <summary>Room-local XZ of the inner corner where the two wall faces meet.</summary>
            public readonly Vector2 CornerPoint;

            /// <summary>Run available along <see cref="BackWallId"/>, measured from <see cref="CornerPoint"/>.</summary>
            public readonly float BackArmLength;

            /// <summary>Run available along <see cref="OtherWallId"/>, measured from <see cref="CornerPoint"/>.</summary>
            public readonly float OtherArmLength;

            internal PlannedCorner(int backWallId, int otherWallId, CornerBackWall backOn, Vector2 cornerPoint,
                float backArmLength, float otherArmLength)
            {
                BackWallId = backWallId;
                OtherWallId = otherWallId;
                BackOn = backOn;
                CornerPoint = cornerPoint;
                BackArmLength = backArmLength;
                OtherArmLength = otherArmLength;
            }

            /// <summary>True when both arms are long enough to be worth starting a run on.</summary>
            public bool HasUsableArms(float minArmLength) =>
                BackArmLength >= minArmLength && OtherArmLength >= minArmLength;

            /// <summary>Longest arm first, so the best corner is offered first. Ties break on wall id.</summary>
            public float LongestArm => Mathf.Max(BackArmLength, OtherArmLength);
        }

        /// <summary>
        ///     True when a wall is solid enough to stand an appliance against, over a span at one of its ends.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     SOLID MEANS NOTHING IS CUT OUT OF IT THERE. A doorway is the only opening that defeats a fitted
        ///     run: a run cannot cross a door, and a corner unit needs continuous wall on BOTH of its faces or it
        ///     is standing in a hole. A WINDOW DOES NOT BLOCK A BASE RUN — a worktop and its cabinets run under a
        ///     window in every fitted kitchen ever built, and the window's keep-clear zone in this placer is a
        ///     rule about WALL CLUTTER (see <see cref="RoomPropModule.IsWallMounted"/>). Treating a window as
        ///     solidity would refuse a corner beside a window for no reason a joiner would recognise.
        ///     </para>
        ///     <para>
        ///     THE SPAN IS MEASURED FROM THE END, NOT FROM THE MIDDLE, because that is what a corner unit uses:
        ///     the first <c>span</c> metres of wall going away from the corner. Testing the middle of the wall
        ///     instead would pass a wall whose only door sits in the corner the run starts from.
        ///     </para>
        /// </remarks>
        /// <param name="atRunStart">True to measure from <c>RunStart</c>, false to measure back from <c>RunEnd</c>.</param>
        public static bool IsWallSolid(
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float doorBand, float fromEnd, float span,
            bool atRunStart)
        {
            if (span <= 0f)
                return true;

            var spanFrom = atRunStart ? run.RunStart : run.RunEnd - span;
            var spanTo = atRunStart ? run.RunStart + span : run.RunEnd;

            if (spanFrom < run.RunStart - Epsilon || spanTo > run.RunEnd + Epsilon)
                return false;

            if (!TryGetDoorInterval(run, doorways, doorBand, out var doorFrom, out var doorTo))
                return true;

            // SOLID IS THE NEGATION OF OVERLAP, WRITTEN AS THE NEGATION so it cannot be read backwards. Two
            // intervals overlap when each starts before the other ends; anything else leaves the span intact.
            // Touching counts as clear: a door whose edge lands exactly on the span's edge leaves every
            // millimetre of the span itself sound.
            var overlaps = doorFrom < spanTo - Epsilon && doorTo > spanFrom + Epsilon;
            return !overlaps;
        }

        /// <summary>
        ///     True when a doorway removes this wall's entire run, so there is no run here to plan onto.
        /// </summary>
        /// <remarks>
        ///     A wall the caller has already reserved through <see cref="RoomPlacementRequest.BlockedWalls"/> should
        ///     be skipped BEFORE this is asked — this reports only what the geometry says.
        /// </remarks>
        public static bool IsWallFullyOpen(
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float doorBand)
        {
            if (!TryGetDoorInterval(run, doorways, doorBand, out var from, out var to))
                return false;

            return from <= run.RunStart + Epsilon && to >= run.RunEnd - Epsilon;
        }

        /// <summary>
        ///     The rotation that stands a corner unit against both of a corner's walls, or false when no
        ///     rotation can do it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE ARITHMETIC, which is the whole reason the two "wrong" corners exist. A corner unit's wall
        ///     faces are its local +Z (the back) and +X. Putting the back on a wall means the rotation carries
        ///     local +Z onto that wall's OUTWARD normal, i.e. <c>LookRotation(-inward)</c>. That choice is not
        ///     free: it also fixes where local +X ends up, and local +X must land on the other wall's outward
        ///     normal. So for each corner exactly one assignment of {back, other} to the two walls is possible,
        ///     and which one it is alternates around the room.
        ///     </para>
        ///     <para>
        ///     IT RETURNS FALSE RATHER THAN FLIPPING. An earlier version forced the back onto the Z wall and
        ///     silently produced a piece rotated 180 degrees; refusing lets the caller try the other assignment,
        ///     which is the answer that exists.
        ///     </para>
        /// </remarks>
        /// <param name="backInward">Inward normal of the wall the back goes on.</param>
        /// <param name="otherInward">Inward normal of the wall the other face goes on.</param>
        public static bool CornerUnitRotation(
            Vector2 backInward, Vector2 otherInward, out Quaternion rotation, out CornerBackWall backOn)
        {
            rotation = Quaternion.identity;
            backOn = CornerBackWall.AlongZ;

            // Try the back on the wall whose inward normal is the Z one, then on the X one. The FIRST
            // assignment that closes the arithmetic is the only one that can, so the order is not a preference.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var backIsZ = attempt == 0;
                var back = backIsZ ? backInward : otherInward;
                var other = backIsZ ? otherInward : backInward;

                var backOutward = new Vector3(-back.x, 0f, -back.y);
                var candidate = Quaternion.LookRotation(backOutward, Vector3.up);

                // Where the other wall face ends up, against where it has to be.
                var landed = candidate * Vector3.right;
                var required = new Vector3(-other.x, 0f, -other.y);

                if (Vector3.Dot(landed, required) < 1f - Epsilon)
                    continue;

                rotation = candidate;
                backOn = backIsZ ? CornerBackWall.AlongZ : CornerBackWall.AlongX;
                return true;
            }

            return false;
        }

        /// <summary>
        ///     Whether a corner unit placed with this rotation points its notch INTO the room.
        /// </summary>
        /// <remarks>
        ///     THE CHECK NO MEASUREMENT MAKES. A corner unit rotated 180 degrees is seated flush on both walls
        ///     with its sockets coincident, so every clearance and joint test passes while the piece faces the
        ///     plaster. The notch is the one part whose position distinguishes the two, and it must end up on the
        ///     same side as the room's interior diagonal.
        /// </remarks>
        public static bool NotchFacesIntoRoom(
            Quaternion rotation, Vector2 backInward, Vector2 otherInward)
        {
            var notchWorld = rotation * LocalNotchDirection;
            var intoRoom = new Vector3(backInward.x + otherInward.x, 0f, backInward.y + otherInward.y).normalized;

            return Vector3.Dot(notchWorld, intoRoom) > 0.5f;
        }

        /// <summary>
        ///     The notch direction in a corner unit's own frame: it is cut from the (X-, Z-) corner, so it points
        ///     at the diagonal between them.
        /// </summary>
        private static readonly Vector3 LocalNotchDirection = new Vector3(-1f, 0f, -1f).normalized;

        /// <summary>
        ///     Every corner of the room that can carry a fitted run, best first.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A corner qualifies only when ALL FOUR of these hold, and each one has been a real failure:
        ///     the corner is a real corner of this room (adjacent walls, known ids); the corner unit's square
        ///     fits at that end of BOTH walls; NEITHER wall is opened up over the span the unit occupies; and a
        ///     rotation exists whose notch faces into the room. Any one of them failing removes the corner
        ///     silently, which is correct — a corner that cannot take a unit is not an error, it is a corner the
        ///     run must start from somewhere else.
        ///     </para>
        ///     <para>
        ///     THE ARMS ARE REPORTED EVEN WHEN THE CORNER IS REJECTED is deliberately NOT done. A caller that
        ///     wants to know "how much wall is there beside this door" wants
        ///     <see cref="TryGetFreeInterval"/>, which answers that without pretending a corner unit exists.
        ///     </para>
        /// </remarks>
        public static List<PlannedCorner> FindFittedCorners(
            in RoomPlacementRequest request, float cornerSpan = DefaultCornerSpan,
            float minArmLength = DefaultMinArmLength)
        {
            var runs = BuildWallRuns(request.Interior);
            var found = new List<PlannedCorner>(4);

            for (var corner = 0; corner < 4; corner++)
            {
                if (!TryPlanCorner(request, runs, corner, cornerSpan, minArmLength, out var planned))
                    continue;

                found.Add(planned);
            }

            found.Sort((a, b) =>
            {
                var byLength = b.LongestArm.CompareTo(a.LongestArm);
                return byLength != 0 ? byLength : a.BackWallId.CompareTo(b.BackWallId);
            });

            return found;
        }

        /// <summary>
        ///     Plans one numbered corner, where corner 0 is (xMin, yMin), 1 is (xMax, yMin), 2 is (xMax, yMax) and
        ///     3 is (xMin, yMax) — the order <c>BuildWallRuns</c> lays its runs out in.
        /// </summary>
        /// <remarks>
        ///     THE WALL PAIR IS DERIVED, NOT TABULATED, so it cannot drift from <c>BuildWallRuns</c>: the wall
        ///     along Z at that corner's x, and the wall along X at that corner's z.
        /// </remarks>
        private static bool TryPlanCorner(
            in RoomPlacementRequest request, List<WallRun> runs, int corner, float cornerSpan, float minArmLength,
            out PlannedCorner planned)
        {
            planned = default;

            if (runs == null || runs.Count < 4 || corner < 0 || corner > 3)
                return false;

            var rightHalf = corner == 1 || corner == 2;
            var topHalf = corner >= 2;

            // Corner 0 (xMin,yMin) sits at the START of both the -Z wall (id 0) and the -X wall (id 3);
            // corner 2 (xMax,yMax) sits at the END of both the +Z wall (id 2) and the +X wall (id 1).
            var zWallId = topHalf ? 2 : 0;
            var xWallId = rightHalf ? 1 : 3;

            var zRun = runs[zWallId];
            var xRun = runs[xWallId];

            var cornerPoint = new Vector2(rightHalf ? request.Interior.xMax : request.Interior.xMin,
                topHalf ? request.Interior.yMax : request.Interior.yMin);

            // The corner unit consumes its span from the corner's end of BOTH walls, so the arm beside it runs
            // the rest of that wall. Clamped at zero: a wall shorter than the corner unit leaves no arm.
            var zArm = Mathf.Max(0f, zRun.Length - cornerSpan);
            var xArm = Mathf.Max(0f, xRun.Length - cornerSpan);

            if (zArm < minArmLength || xArm < minArmLength)
                return false;

            // WHICH END OF EACH WALL THE CORNER UNIT'S SPAN SITS AT, AND WHICH AXIS DECIDES IT.
            //
            // THE COORDINATE THAT PLACES A CORNER ALONG A WALL IS THE ONE PERPENDICULAR TO IT, which is what an
            // earlier version of these two lines got backwards. Every wall here runs xMin -> xMax (wall 0, the
            // yMin wall) or xMin -> xMax (wall 2, mirrored at yMax) or yMin -> yMax (walls 1 and 3):
            //
            //   * A Z WALL (0, 2) RUNS ALONG X, so a corner's position on it is its **x** coordinate, and that is
            //     xMax exactly when `rightHalf`. At RunStart therefore means !rightHalf.
            //   * AN X WALL (1, 3) RUNS ALONG Z, so its position is the corner's **z** coordinate, yMax exactly
            //     when `topHalf`. At RunStart means !topHalf.
            //
            // The two flags were swapped, which is invisible at corners (xMin,yMin) and (xMax,yMax) — both halves
            // agree there — and wrong at the other two. `IsWallSolid` measures a span at ONE END, so choosing the
            // wrong end does not merely mis-measure: it excuses a corner unit whose own square is standing in a
            // DOORWAY, which is the one thing this check exists to prevent. Corners 1 and 3 were accepted with the
            // doorway at their feet whenever the far end of the wall happened to be clear.
            var zSpanAtRunStart = !rightHalf;
            var xSpanAtRunStart = !topHalf;

            if (!IsWallSolid(zRun, request.Doorways, request.DoorBand, 0f, cornerSpan, zSpanAtRunStart))
                return false;
            if (!IsWallSolid(xRun, request.Doorways, request.DoorBand, 0f, cornerSpan, xSpanAtRunStart))
                return false;

            if (!CornerUnitRotation(zRun.InwardNormal, xRun.InwardNormal, out var rotation, out var backOn))
                return false;

            if (!NotchFacesIntoRoom(rotation, zRun.InwardNormal, xRun.InwardNormal))
                return false;

            var backWallId = backOn == CornerBackWall.AlongZ ? zWallId : xWallId;
            var otherWallId = backOn == CornerBackWall.AlongZ ? xWallId : zWallId;
            var backArm = backOn == CornerBackWall.AlongZ ? zArm : xArm;
            var otherArm = backOn == CornerBackWall.AlongZ ? xArm : zArm;

            planned = new PlannedCorner(backWallId, otherWallId, backOn, cornerPoint, backArm, otherArm);
            return true;
        }

        /// <summary>
        ///     What one wall's run has left after the corner unit at its end is subtracted, and how much of the
        ///     remainder a run of modules actually fills.
        /// </summary>
        public readonly struct FilledRun
        {
            /// <summary>The wall being filled.</summary>
            public readonly int WallId;

            /// <summary>
            ///     Room-local coordinate the run starts from, measured ALONG the wall — the far edge of the
            ///     corner unit, not the corner itself.
            /// </summary>
            public readonly float From;

            /// <summary>Room-local coordinate the wall itself ends at.</summary>
            public readonly float To;

            /// <summary>How many modules were fitted.</summary>
            public readonly int ModuleCount;

            /// <summary>
            ///     Wall left over once the modules are placed and nothing is stretched. Zero when the run divides
            ///     exactly. THIS IS THE NUMBER A FILLER EXISTS TO ABSORB, and it is reported rather than
            ///     silently distributed, because spreading it into the joints is how a run ends up with gaps
            ///     nobody authored.
            /// </summary>
            public readonly float Remainder;

            /// <summary>Length of the run itself, before anything is placed in it.</summary>
            public float RunLength => To - From;

            internal FilledRun(int wallId, float from, float to, int moduleCount, float remainder)
            {
                WallId = wallId;
                From = from;
                To = to;
                ModuleCount = moduleCount;
                Remainder = remainder;
            }
        }

        /// <summary>
        ///     Fits as many modules as will go into a wall's run, packing from the far end so the last module
        ///     lands flush on the room's corner rather than leaving the leftover in the open.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     PACK FROM THE FAR END, NOT THE NEAR ONE. A run packed from the corner leaves its remainder at the
        ///     far corner, which is the one place a gap is visible from the doorway and the one place nothing can
        ///     hide it. Packing back from the far corner puts the remainder at the corner-unit joint, where a
        ///     filler reads as a scribe strip rather than as a mistake.
        ///     </para>
        ///     <para>
        ///     IT DOES NOT STRETCH A MODULE TO FIT. Taking the smallest module that fits and then scaling it is
        ///     how a run of identical cabinets develops one that is visibly the wrong width. The remainder is
        ///     reported; producing an actual filler piece is the caller's job, because what a filler looks like
        ///     depends on the cabinet family in use.
        ///     </para>
        /// </remarks>
        /// <param name="widthAt">Width of the module chosen for slot <c>index</c>, in metres.</param>
        public static FilledRun FillRun(
            in WallRun run, float from, float to, int maxModules, float moduleGap,
            System.Func<int, float> widthAt)
        {
            if (widthAt == null || maxModules <= 0 || to - from <= 0f)
                return new FilledRun(run.Id, from, to, 0, Mathf.Max(0f, to - from));

            var count = 0;
            var cursor = to;

            for (var i = 0; i < maxModules; i++)
            {
                var width = widthAt(i);
                if (width <= 0f)
                    break;

                // The gap sits BETWEEN two modules, so the first one placed needs no gap ahead of it.
                var needed = count == 0 ? width : width + moduleGap;
                if (cursor - needed < from - Epsilon)
                    break;

                cursor -= needed;
                count++;
            }

            return new FilledRun(run.Id, from, to, count, Mathf.Max(0f, cursor - from));
        }

        /// <summary>
        ///     True when a room footprint is big enough to take an island at all.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A 1x2 ROOM GETS A RUN AND NOTHING ELSE, and the reason is arithmetic rather than taste. An island
        ///     needs an aisle on BOTH sides, and the smallest honest aisle is 1.00 m — one person, not carrying
        ///     anything. Two of those plus the island's own depth (a 0.60 m cabinet) is 2.60 m, so a room under
        ///     2.60 m across cannot hold an island and a run at the same time no matter how it is arranged.
        ///     The 1x2 footprint this project generates is 3 x 6 m, which clears that in the 3 m direction by
        ///     0.40 m — but the run is 0.60 m deep and would leave only 0.90 m of clear floor beside a 1.20 m
        ///     island. So the gate is on the CLEAR span, not on the cell count.
        ///     </para>
        ///     <para>
        ///     IT IS DELIBERATELY CONSERVATIVE. Refusing an island in a room that could just about take one is a
        ///     kitchen that looks under-furnished; allowing one in a room that cannot is a kitchen nobody can
        ///     walk through, and the second is the worse failure.
        ///     </para>
        /// </remarks>
        /// <param name="runDepth">Depth of the fitted run, so the aisle is measured from its front, not the wall.</param>
        /// <param name="islandDepth">Depth of the island being considered.</param>
        public static bool CanTakeIsland(
            in Rect interior, float runDepth, float islandDepth,
            float minAisle = DefaultMinAisle, float minRun = DefaultMinRunForIsland)
        {
            // Across the room: the run, an aisle, the island, and an aisle behind it.
            var acrossNeeded = runDepth + minAisle + islandDepth + minAisle;
            if (Mathf.Min(interior.width, interior.height) < acrossNeeded - Epsilon)
                return false;

            // Along the room the run has to have somewhere to be, which is what the island sits opposite.
            return Mathf.Max(interior.width, interior.height) >= minRun - Epsilon;
        }

        /// <summary>
        ///     The smallest gap between a run and an island that a person can actually work in, in metres.
        /// </summary>
        /// <remarks>
        ///     A WORKING AISLE, not a squeeze-past. Measured against the 4x6 residential the kitchen run sits
        ///     2.3998 from the wall face, and the island in the single-row test was placed at a 1.50 m aisle —
        ///     which is the generous end. One metre is the floor: a dishwasher door is 0.60 m and a person
        ///     standing behind it needs the rest.
        /// </remarks>
        public const float DefaultMinAisle = 1.00f;

        /// <summary>The shortest run that justifies an island opposite it, in metres.</summary>
        public const float DefaultMinRunForIsland = 2.40f;

        private const float Epsilon = 1e-5f;
    }
}
#endif
