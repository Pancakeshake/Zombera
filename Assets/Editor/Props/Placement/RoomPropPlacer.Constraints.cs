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
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float band,
            out float freeFrom, out float freeTo)
        {
            freeFrom = run.RunStart + DefaultEndInset;
            freeTo = run.RunEnd - DefaultEndInset;

            if (!TryGetDoorInterval(run, doorways, band, out var doorFrom, out var doorTo))
                return freeTo > freeFrom;

            var beforeLength = Mathf.Max(0f, doorFrom - run.RunStart);
            var afterLength = Mathf.Max(0f, run.RunEnd - doorTo);

            if (beforeLength >= afterLength)
                freeTo = Mathf.Min(freeTo, doorFrom);
            else
                freeFrom = Mathf.Max(freeFrom, doorTo);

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
        ///     The <see cref="RoomPlacementRequest.BlockedWalls"/> mask for a room, reserving the wall of
        ///     every doorway in it.
        /// </summary>
        /// <remarks>
        ///     Built with the placer's OWN wall runs rather than a second copy of the geometry, so a change
        ///     to how a wall is positioned cannot leave the reserved wall pointing somewhere else.
        /// </remarks>
        public static int BuildDoorWallMask(
            in Rect interior, IReadOnlyList<RoomDoorway> doorways, float tolerance)
        {
            var mask = 0;
            if (doorways == null)
                return mask;

            for (var i = 0; i < doorways.Count; i++)
            {
                var wall = WallOf(interior, doorways[i].Position, tolerance);
                if (wall >= 0)
                    mask |= 1 << wall;
            }

            return mask;
        }
    }
}
#endif
