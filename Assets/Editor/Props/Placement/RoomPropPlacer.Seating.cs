#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The GROUP half of the room placer: filling a role AROUND a placed module rather than along a wall —
    ///     chairs around a dining table.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Split out because <c>RoomPropPlacer.cs</c> is already the largest file in the subsystem, and because
    ///     this is a different kind of placement: every other role is one piece seated on a run, while this is a
    ///     set whose COUNT comes from the piece at its centre.
    ///     </para>
    ///     <para>
    ///     IT RUNS AFTER THE ANCHORS ARE CHOSEN, so it works on the arrangement that will actually ship, and it
    ///     validates each seat against everything already placed. That ordering is deliberate: putting it inside
    ///     <c>ChooseAnchors</c> would mean re-filling the whole group for all sixteen anchor combinations to
    ///     score them, for a set that cannot move the required fixtures anyway.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>
        ///     How many chairs fit along ONE long side of a table, given the chair's own run and the gap left
        ///     between neighbours.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE COUNT COMES FROM THE CHAIR, NOT FROM THE TABLE ALONE. It used to be a lookup on the table's
        ///     run — 4 below 1.45 m, 5 below 1.80 m, else 6 — which is only right while every chair is about
        ///     half a metre wide AND the seats are packed at the gap. They were not: the seats were spread
        ///     EVENLY, at <c>run / (count + 1)</c>, so a table whose run did not divide by the count put its
        ///     neighbours inside each other and the clash test then dropped them. Measured on a 1.000 m table:
        ///     4 seats asked for, 2 per side, even spacing 0.333 m against a 0.496 m chair — neighbours
        ///     overlapping by 0.162 m, and HALF THE CHAIRS SILENTLY DISCARDED.
        ///     </para>
        ///     <para>
        ///     <c>n</c> chairs need <c>n * chairRun + (n - 1) * gap</c> of run, which inverts to the expression
        ///     below. It agrees with the old lookup on the sizes that lookup was tuned for — a 1.2 m table still
        ///     takes two per side and a 1.9 m table still takes three — and differs only where the old answer
        ///     did not fit.
        ///     </para>
        /// </remarks>
        public static int SeatsPerSide(float anchorRun, float chairRun, float gap)
        {
            if (chairRun <= 0f || anchorRun <= 0f)
                return 0;

            var count = Mathf.FloorToInt((anchorRun + gap) / (chairRun + gap));

            // A table too small to seat even one is no group at all, and the cap keeps a very long table from
            // turning into a bench of a dozen.
            return Mathf.Clamp(count, 0, 6);
        }

        /// <summary>
        ///     Fills the seat role around the placed anchor module, appending whatever fits to
        ///     <paramref name="into"/>.
        /// </summary>
        /// <returns>How many seats were placed.</returns>
        private static int FillSeatsAroundAnchor(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into)
        {
            // NO SENTINEL MEMBER NEEDED: the group is active only when the two roles DIFFER, and a palette that
            // asks for no group leaves both at the enum's default, so they are equal and this returns. That
            // keeps a serialized enum untouched, where appending a "None" would have shifted every stored role.
            if (request.SeatRole == request.SeatAnchorRole)
                return 0;

            var anchorIndex = -1;
            var anchorModule = default(RoomPropModule);

            for (var i = 0; i < into.Count; i++)
            {
                var module = FindModuleFor(catalog, into[i]);
                if (module.Role != request.SeatAnchorRole)
                    continue;

                anchorIndex = i;
                anchorModule = module;
                break;
            }

            if (anchorIndex < 0)
                return 0;

            var anchor = into[anchorIndex];
            var chair = PickFittingModule(catalog, request.SeatRole, float.MaxValue, request.Interior,
                Mix(request.Seed, 41));

            if (!chair.IsValid)
                return 0;

            // The occupied footprints, measured once: the anchor, the required fixtures, and the optionals that
            // may already have been added. A seat must clear all of them.
            var taken = new List<Rect>(into.Count + 6);
            var takenModules = new List<RoomPropModule>(into.Count + 6);
            for (var i = 0; i < into.Count; i++)
            {
                var module = FindModuleFor(catalog, into[i]);
                if (!module.IsValid)
                    continue;

                taken.Add(FootprintOf(into[i], module));
                takenModules.Add(module);
            }

            var anchorRun = anchorModule.MaxAlongRun - anchorModule.MinAlongRun;
            var made = 0;

            // BOTH SIDES TAKE THE SAME NUMBER. An odd total used to be split 3-and-2, which put the extra chair
            // on the table's +Z side for no reason a reader could see; a count derived from the chair is
            // naturally symmetric, so a dining table seats an even number and reads as arranged.
            for (var side = 0; side < 2; side++)
            {
                var onPositiveSide = side == 0;

                // THE CHAIR'S RUN EXTENTS IN THE ANCHOR'S OWN FRAME. A chair turned 180 degrees relative to the
                // anchor has its local X mirrored onto the run axis, so WHICH measured extent is the low edge
                // flips with the side — the same trap that once seated a shower tray 0.126 m through a wall.
                // Packing against the wrong extent overlaps neighbours by the chair's own pivot offset.
                var mirrored = onPositiveSide != chair.FrontIsNegativeZ;
                var lowExtent = mirrored ? -chair.MaxAlongRun : chair.MinAlongRun;
                var highExtent = mirrored ? -chair.MinAlongRun : chair.MaxAlongRun;
                var chairRun = highExtent - lowExtent;

                var onThisSide = SeatsPerSide(anchorRun, chairRun, request.ModuleGap);
                if (onThisSide <= 0)
                    continue;

                // PACKED AT THE GAP AND CENTRED, rather than spread evenly across the run. The block is what
                // fits by construction — SeatsPerSide guarantees the span is no longer than the run — so no two
                // neighbours can overlap and none is dropped for a clash the count should never have asked for.
                var span = onThisSide * chairRun + (onThisSide - 1) * request.ModuleGap;
                var blockLow = anchorModule.MinAlongRun + (anchorRun - span) * 0.5f;

                for (var k = 0; k < onThisSide; k++)
                {
                    var lowEdge = blockLow + k * (chairRun + request.ModuleGap);
                    var seat = BuildSeat(catalog, request, anchor, anchorModule, chair, onPositiveSide,
                        lowEdge - lowExtent);
                    var footprint = FootprintOf(seat, chair);

                    if (!InsideRoom(footprint, request.Interior))
                        continue;
                    if (InADoorway(request, footprint))
                        continue;

                    var clash = false;
                    for (var t = 0; t < taken.Count && !clash; t++)
                        clash = SharedArea(footprint, taken[t]) > 0.001f;

                    if (clash)
                        continue;

                    into.Add(seat);
                    taken.Add(footprint);
                    takenModules.Add(chair);
                    made++;
                }
            }

            return made;
        }

        /// <summary>One seat's pose, in the anchor's own frame and rotation.</summary>
        /// <param name="along">
        ///     The seat pivot's offset along the RUN, already expressed in the anchor's local-X frame. The
        ///     packing in <see cref="FillSeatsAroundAnchor"/> is what decides it, because that is where the
        ///     chair's own extents under its own yaw are known.
        /// </param>
        private static RoomPropPlacement BuildSeat(
            IReadOnlyList<RoomPropModule> catalog,
            in RoomPlacementRequest request, in RoomPropPlacement anchor, in RoomPropModule anchorModule,
            in RoomPropModule chair, bool onPositiveSide, float along)
        {
            // Across the table: the table's own extent on this side, the clearance, then the chair's own extent
            // on the side that faces the table.
            var tableSide = onPositiveSide ? anchorModule.MaxDepth : -anchorModule.MinDepth;
            var chairNear = chair.FrontIsNegativeZ ? -chair.MinDepth : chair.MaxDepth;
            var across = tableSide + request.ModuleGap + chairNear;

            var rad = anchor.Yaw * Mathf.Deg2Rad;
            var cos = Mathf.Cos(rad);
            var sin = Mathf.Sin(rad);
            var lz = onPositiveSide ? across : -across;

            var pivot = new Vector3(
                anchor.Pivot.x + along * cos + lz * sin,
                chair.BelowPivot,
                anchor.Pivot.z - along * sin + lz * cos);

            // Facing the table. A chair whose front is its local -Z already points that way at the anchor's yaw;
            // every other chair is turned to match.
            var yaw = anchor.Yaw + (onPositiveSide != chair.FrontIsNegativeZ ? 180f : 0f);

            return new RoomPropPlacement(chair.Prefab, pivot, Mathf.Repeat(yaw, 360f), request.SeatRole,
                IndexOfModule(catalog, chair.Prefab), chair.Guid);
        }

        /// <summary>The catalog index of a prefab, so a seat carries the same bookkeeping a fixture does.</summary>
        private static int IndexOfModule(IReadOnlyList<RoomPropModule> catalog, string prefab)
        {
            for (var i = 0; i < catalog.Count; i++)
                if (string.Equals(catalog[i].Prefab, prefab, System.StringComparison.Ordinal))
                    return i;

            return 0;
        }

        /// <summary>
        ///     True when a footprint lies within the room. Corners are the extremes because every yaw here is a
        ///     multiple of 90 degrees.
        /// </summary>
        private static bool InsideRoom(in Rect footprint, in Rect interior)
        {
            const float Slack = 0.001f;
            return footprint.xMin >= interior.xMin - Slack &&
                   footprint.xMax <= interior.xMax + Slack &&
                   footprint.yMin >= interior.yMin - Slack &&
                   footprint.yMax <= interior.yMax + Slack;
        }

        /// <summary>True when a footprint reaches a doorway's keep-clear zone.</summary>
        private static bool InADoorway(in RoomPlacementRequest request, in Rect footprint)
        {
            if (request.Doorways == null)
                return false;

            for (var i = 0; i < request.Doorways.Count; i++)
            {
                var door = request.Doorways[i].Position;
                var nearest = new Vector2(
                    Mathf.Clamp(door.x, footprint.xMin, footprint.xMax),
                    Mathf.Clamp(door.y, footprint.yMin, footprint.yMax));

                if ((door - nearest).sqrMagnitude < request.DoorBand * request.DoorBand)
                    return true;
            }

            return false;
        }

        /// <summary>The catalog entry a placement came from, by description.</summary>
        private static RoomPropModule FindModuleFor(
            IReadOnlyList<RoomPropModule> catalog, in RoomPropPlacement placement)
        {
            for (var i = 0; i < catalog.Count; i++)
                if (string.Equals(catalog[i].Prefab, placement.Prefab, System.StringComparison.Ordinal))
                    return catalog[i];

            return default;
        }
    }
}
#endif
