#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The CONSTRAINT half of <see cref="RoomPropPlacer"/>: the geometry of what a prop must not be
    ///     placed into — doorways and windows — expressed on a wall run.
    /// </summary>
    /// <remarks>
    ///     Split out because the parent file passed 600 lines, and because these four rules are pure
    ///     interval arithmetic with no placement policy in them. Keeping them separate is also what lets
    ///     them be read as a set: every one of them answers "does this span of the wall's run conflict with
    ///     this opening", and they share the doorway-blocks-only-its-own-wall and window-band conventions.
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>
        ///     The stretch of a wall's run a doorway occupies.
        /// </summary>
        /// <remarks>
        ///     A doorway blocks only the part of the wall it actually sits in, and only on the wall it sits
        ///     in. Blocking a WHOLE wall was measured to fail badly: a door centred in a short wall then
        ///     removes both perpendicular walls, leaving a 3 m room with 2.4 m of usable run — too little
        ///     for a bath, so the room came out empty.
        /// </remarks>
        public static bool TryGetDoorInterval(
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float band,
            out float from, out float to)
        {
            from = 0f;
            to = 0f;
            var any = false;

            if (doorways == null)
                return false;

            for (var i = 0; i < doorways.Count; i++)
            {
                // How far the doorway sits off THIS wall's plane, along the wall's own normal axis.
                // A doorway in a perpendicular wall is a different wall's problem.
                if (Mathf.Abs(run.OffAxis(doorways[i].Position) - run.WallCoord) > band)
                    continue;

                var along = run.AlongAxis(doorways[i].Position);
                var lo = along - band;
                var hi = along + band;

                if (hi < run.RunStart || lo > run.RunEnd)
                    continue;

                from = any ? Mathf.Min(from, lo) : lo;
                to = any ? Mathf.Max(to, hi) : hi;
                any = true;
            }

            return any;
        }

        /// <summary>
        ///     The stretch of a wall's run a doorway's NARROW FRONT STRIP occupies, projected onto the run.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE UNIVERSAL GUARD. <see cref="TryGetDoorInterval" /> answers "where on the wall the door is", and
        ///     only for the wall the door is in; this answers "where the opening's own strip lands on THIS wall",
        ///     which is a different question and is why it is a second function rather than a smaller band.
        ///     A doorway in a perpendicular wall is far outside <see cref="TryGetDoorInterval" />'s band, so it
        ///     contributes nothing there — yet its strip reaches this wall's run at the corner, and a piece standing
        ///     there crosses the opening.
        ///     </para>
        ///     <para>
        ///     BOTH NUMBERS ARE THE STRIP'S, the reach across the corner and the half-width along the run, because
        ///     they measure the same thing: the square of floor the opening needs. One band here would either miss
        ///     the corner or over-reach the doorway's own wall, where <see cref="DoorBand" /> already applies.
        ///     </para>
        /// </remarks>
        public static bool TryGetDoorFrontInterval(
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float front,
            out float from, out float to)
        {
            from = 0f;
            to = 0f;
            var any = false;

            if (doorways == null || front <= 0f)
                return false;

            for (var i = 0; i < doorways.Count; i++)
            {
                if (Mathf.Abs(run.OffAxis(doorways[i].Position) - run.WallCoord) > front)
                    continue;

                var along = run.AlongAxis(doorways[i].Position);
                var lo = along - front;
                var hi = along + front;

                if (hi < run.RunStart || lo > run.RunEnd)
                    continue;

                from = any ? Mathf.Min(from, lo) : lo;
                to = any ? Mathf.Max(to, hi) : hi;
                any = true;
            }

            return any;
        }

        /// <summary>
        ///     Trims a span by a keep-clear strip, keeping the LONGER side. False when the strip covers it whole.
        /// </summary>
        /// <remarks>
        ///     A strip beside a corner takes an end off the span, which is the case this mostly sees. Keeping the
        ///     longer side when one lands in the middle is the same rule <see cref="TryGetFreeInterval" /> already
        ///     applies to a doorway on the wall it sits in — one rule, so the two cannot disagree.
        /// </remarks>
        public static bool TrimStrip(ref float from, ref float to, float stripFrom, float stripTo)
        {
            if (stripTo <= from || stripFrom >= to)
                return true;

            if (stripFrom <= from && stripTo >= to)
                return false;

            if (stripFrom <= from)
            {
                from = stripTo;
                return true;
            }

            if (stripTo >= to)
            {
                to = stripFrom;
                return true;
            }

            if (stripFrom - from >= to - stripTo)
                to = stripFrom;
            else
                from = stripTo;

            return true;
        }

        /// <summary>True when a doorway leaves no usable run on this wall at all.</summary>
        public static bool IsWallBlocked(in WallRun run, IReadOnlyList<RoomDoorway> doorways, float band)
        {
            if (!TryGetDoorInterval(run, doorways, band, out var from, out var to))
                return false;

            return from <= run.RunStart && to >= run.RunEnd;
        }

        /// <summary>
        ///     The longest clear stretch of this wall's run, and its bounds. Returns false when nothing is
        ///     left once the doorway is subtracted.
        /// </summary>
        /// <remarks>
        ///     The usable side is chosen by available LENGTH, not by a fixed preference: a door at one end
        ///     of a long wall should leave the whole rest of that wall, and which side that is depends on
        ///     where the door sits.
        /// </remarks>
        public static bool TryGetFreeInterval(
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float band, float front,
            out float freeFrom, out float freeTo)
        {
            freeFrom = run.RunStart + DefaultEndInset;
            freeTo = run.RunEnd - DefaultEndInset;

            if (TryGetDoorInterval(run, doorways, band, out var doorFrom, out var doorTo))
            {
                var beforeLength = Mathf.Max(0f, doorFrom - run.RunStart);
                var afterLength = Mathf.Max(0f, run.RunEnd - doorTo);

                if (beforeLength >= afterLength)
                    freeTo = Mathf.Min(freeTo, doorFrom);
                else
                    freeFrom = Mathf.Max(freeFrom, doorTo);
            }

            // AND THE NARROW STRIP, which is the ONLY thing a doorway in a perpendicular wall contributes here:
            // two walls meet at the corner a door is usually beside, so this is where the opening's own strip
            // reaches this run. Subtracting it trims the end of the span rather than removing the wall, which is
            // what makes the guard a REDIRECT: the span that is left is offered to the caller as usual.
            if (TryGetDoorFrontInterval(run, doorways, front, out var frontFrom, out var frontTo) &&
                !TrimStrip(ref freeFrom, ref freeTo, frontFrom, frontTo))
                return false;

            return freeTo > freeFrom;
        }

        /// <summary>True when a span of a wall's run overlaps any window's keep-clear zone.</summary>
        public static bool OverlapsWindow(
            in WallRun run, float from, float to, IReadOnlyList<RoomWindow> windows, float band)
        {
            if (windows == null)
                return false;

            for (var i = 0; i < windows.Count; i++)
            {
                var w = windows[i];

                // Only a window in THIS wall can conflict with this run.
                if (Mathf.Abs(run.OffAxis(w.Position) - run.WallCoord) > band)
                    continue;

                var along = run.AlongAxis(w.Position);
                if (along + band < from || along - band > to)
                    continue;

                return true;
            }

            return false;
        }

        /// <summary>
        ///     The wall a point lies on, or -1 when it is not near any wall. Used to work out which wall a
        ///     doorway is in, which is what door avoidance reserves.
        /// </summary>
        /// <param name="tolerance">
        ///     How far off a wall's plane the point may sit and still count as lying in it.
        /// </param>
        public static int WallOf(in Rect interior, Vector2 point, float tolerance)
        {
            var runs = BuildWallRuns(interior);
            var best = -1;
            var bestDistance = tolerance;

            for (var i = 0; i < runs.Count; i++)
            {
                var run = runs[i];
                var off = Mathf.Abs(run.OffAxis(point) - run.WallCoord);
                if (off > bestDistance)
                    continue;

                // The point must also project onto the wall's own extent, or it is past the room's corner.
                var along = run.AlongAxis(point);
                if (along < run.RunStart - tolerance || along > run.RunEnd + tolerance)
                    continue;

                best = run.Id;
                bestDistance = off;
            }

            return best;
        }

        /// <summary>
        ///     The <see cref="RoomPlacementRequest.BlockedWalls"/> mask for a room, reserving any wall whose
        ///     doorway leaves it too short to stand anything against.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Built with the placer's OWN wall runs rather than a second copy of the geometry, so a change
        ///     to how a wall is positioned cannot leave the reserved wall pointing somewhere else.
        ///     </para>
        ///     <para>
        ///     A DOOR DOES NOT CONDEMN A WALL, IT INTERRUPTS ONE. Reserving the whole wall is right in a small
        ///     square room, where a doorway genuinely does leave two unusable stubs, and wrong in a long one: the
        ///     4x6's bedroom has ONE door on one of its two 8.9 m walls, and banning that wall put half the room's
        ///     usable run out of service — `IntWall_0_2_01` never received a single prop. A wall is reserved only
        ///     when what remains beside its door is shorter than anything could stand in; otherwise the doorway's
        ///     own keep-clear interval, which every phase already subtracts, is what keeps it clear.
        ///     </para>
        /// </remarks>
        public static int BuildDoorWallMask(
            in Rect interior, IReadOnlyList<RoomDoorway> doorways, float tolerance)
        {
            var mask = 0;
            if (doorways == null || doorways.Count == 0)
                return mask;

            var runs = BuildWallRuns(interior);

            for (var i = 0; i < doorways.Count; i++)
            {
                var wall = WallOf(interior, doorways[i].Position, tolerance);
                if (wall < 0)
                    continue;

                if (WallTooShortAfterDoor(runs, wall, doorways[i].Position))
                    mask |= 1 << wall;
            }

            return mask;
        }

        /// <summary>Reserves every wall that carries a doorway, for callers that keep the whole wall clear.</summary>
        public static int BuildAllDoorWallMask(
            in Rect interior, IReadOnlyList<RoomDoorway> doorways, float tolerance)
        {
            var mask = 0;
            foreach (var run in BuildWallRuns(interior))
                if (TryGetDoorInterval(run, doorways, tolerance, out _, out _))
                    mask |= 1 << run.Id;
            return mask;
        }

        /// <summary>What a wall must have left beside its door to be worth keeping in service, in metres.</summary>
        private const float WallWorthKeeping = 0.90f;

        /// <summary>
        ///     True when a footprint lies in the space a doorway needs kept clear.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A DOORWAY'S CLEARANCE IS A SQUARE, NOT A STRETCH OF ONE WALL. Subtracting the doorway's interval from
        ///     the run of the wall it sits in — which is what every phase does — keeps furniture off that wall and
        ///     nothing else. Two walls MEET AT THE CORNER the door is beside, so a piece standing against the
        ///     PERPENDICULAR wall at that corner crosses the opening just as surely while being nowhere near the
        ///     wall the door is in. Measured on the 4x3's bedroom: twelve of eighty-four props stood in a doorway's
        ///     band across twelve seeds, and the one the user could see was a wardrobe at the corner.
        ///     </para>
        ///     <para>
        ///     THE HALF-WIDTH IS THE EXISTING <see cref="RoomPlacementRequest.DoorBand" />, so this states the same
        ///     clearance on both axes rather than inventing a second one: on the door's own wall it reproduces the
        ///     subtraction already in place, and on a perpendicular one it keeps the corner beside the door clear.
        ///     That is a band the width of the one already removed, not a new restriction in kind — which is what
        ///     the user asked for: block the doorway, do not impede the rest of the room.
        ///     </para>
        /// </remarks>
        public static bool BlocksDoorway(in Rect footprint, IReadOnlyList<RoomDoorway> doorways, float band)
        {
            if (doorways == null)
                return false;

            for (var i = 0; i < doorways.Count; i++)
            {
                var door = doorways[i].Position;
                var zone = Rect.MinMaxRect(door.x - band, door.y - band, door.x + band, door.y + band);

                if (zone.Overlaps(footprint))
                    return true;
            }

            return false;
        }

        /// <summary>True when a doorway leaves a wall with nowhere to stand anything.</summary>
        private static bool WallTooShortAfterDoor(List<WallRun> runs, int wall, Vector2 door)
        {
            for (var i = 0; i < runs.Count; i++)
            {
                if (runs[i].Id != wall)
                    continue;

                var along = runs[i].RunsAlongX ? door.x : door.y;
                var before = along - runs[i].RunStart;
                var after = runs[i].RunEnd - along;

                return Mathf.Max(before, after) < WallWorthKeeping;
            }

            return false;
        }
    }
}
#endif
