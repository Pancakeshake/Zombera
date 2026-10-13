#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The FREE-STANDING half of the room placer: the roles that stand clear of the walls instead of
    ///     backing onto one, and the centred pose they take.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE RULE THIS IMPLEMENTS, in the user's terms: all furniture sits ON THE FLOOR with its BACK TOUCHING
    ///     A WALL, and three things do not. A LOUNGE, a DINING TABLE WITH ITS CHAIRS, and a KITCHEN ISLAND.
    ///     Everything else in the project — a bath, a toilet, a vanity, a bed, a wardrobe, a fitted kitchen run,
    ///     a storage closet, wall clutter — is a wall prop, and the existing single seating rule already places
    ///     those correctly.
    ///     </para>
    ///     <para>
    ///     WHY THIS COULD NOT BE A CLEARANCE. The old behaviour did have a "freestanding" clearance, and it was
    ///     50 mm against 20 mm — the prop stayed ON the wall run either way. A dining table in the middle of a
    ///     room is not a table held 50 mm off a wall; it is a table that owns no wall at all, and the run it
    ///     would have consumed has to go back to the props that do back onto walls. So this is a separate
    ///     placement path, not another clearance constant.
    ///     </para>
    ///     <para>
    ///     THE GROUP ANCHOR IS FREE-STANDING BY REQUEST, not by its own data. A dining table is a
    ///     <see cref="RoomPropRole.Table"/>, and a Table is a wall prop everywhere else — a living room's low
    ///     table in the shipped reference example is measured backed on the -Z wall at a 0.022 gap. What makes
    ///     the dining table different is that a seat group is arranged AROUND it, which is a fact about the
    ///     request, so it is decided here rather than flagged on the prefab.
    ///     </para>
    ///     <para>
    ///     WHAT THIS DOES NOT DO YET: it does not search for a clash-free spot. A free-standing prop goes in the
    ///     middle of the room's floor and stays there, so a room whose centre is already taken — a closet on the
    ///     wall opposite, a doorway through the middle — can end up with two pieces sharing floor. The overlap
    ///     table in <c>PlacementHarness</c> is what reports that; picking a spot is the next rule, not this one.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>Salt for the free-standing piece choice, kept off the wall path's own salts.</summary>
        private const int FreestandingSalt = 23;

        /// <summary>
        ///     Room kept around a free-standing anchor for the seats that go on its long sides, and for walking
        ///     past them, in metres.
        /// </summary>
        /// <remarks>
        ///     A CHAIR IS ABOUT 0.5 m DEEP and <c>ModuleGap</c> adds 0.10, so 0.75 m is one chair plus the gap
        ///     plus a little: enough that a table chosen to this budget can actually be sat at, which is the
        ///     whole point of sizing it against the room rather than picking the smallest piece on the shelf.
        /// </remarks>
        public const float DefaultSeatClearance = 0.75f;

        /// <summary>
        ///     How much smaller than the largest a table may be and still count as an equal choice, as a
        ///     FRACTION of the largest, so a seed has something to vary without picking a visibly meaner table.
        /// </summary>
        /// <remarks>
        ///     PROPORTIONAL, BECAUSE AN ABSOLUTE BAND IS NOT A BAND ON THIS DATA. A flat 0.30 m looked
        ///     reasonable against the 1.9 m tables the notes describe, and is wider than the ENTIRE range the
        ///     dining room actually has: measured, every table in <c>Props_Per_Room/Dining</c> is 1.000-1.198 m
        ///     of run, so a 0.30 m tolerance declared all fourteen of them equally good and the seed picked a
        ///     1.000 m one over the 1.198 m one it was supposed to prefer. Ten percent separates sizes that
        ///     differ while still leaving several same-size pieces to vary between.
        /// </remarks>
        private const float AnchorChoiceToleranceFraction = 0.10f;

        /// <summary>
        ///     True when a ROLE stands clear of the walls: it is the anchor of an active seat group, or EVERY
        ///     module offering it is authored free-standing.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE DECISION IS PER ROLE, BECAUSE THE PLANNER IS. Walls are handed out per role —
        ///     <c>TryChooseWallForRole</c> reserves a run for a role, not for a prefab — so a role that is
        ///     half free-standing has no coherent answer to "does this role need wall space". Taking the
        ///     conservative reading (any wall-seated member makes the whole role a wall role) keeps the
        ///     planner's bookkeeping honest and is what the shipped data needs: <see cref="RoomPropRole.Seating"/>
        ///     defaults to free-standing for the lounges, and a kitchen's counter stools are the same role with
        ///     the flag cleared by hand.
        ///     </para>
        ///     <para>
        ///     A role with NO usable module is not free-standing, so an empty role still fails the way it did:
        ///     the pack is refused with "no {role} module fits a wall", which is the diagnostic that says the
        ///     palette is missing an entry.
        ///     </para>
        /// </remarks>
        private static bool IsFreestandingRole(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog, RoomPropRole role)
        {
            if (request.HasSeatGroup && role == request.SeatAnchorRole)
                return true;

            var any = false;
            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (module.Role != role || !module.IsValid)
                    continue;

                if (!module.Freestanding)
                    return false;

                any = true;
            }

            return any;
        }

        /// <summary>
        ///     Splits a role list into the roles that stand against walls and the ones that stand clear of
        ///     them, preserving each list's order.
        /// </summary>
        private static void SplitBySeating(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropRole> roles,
            List<RoomPropRole> onWalls,
            List<RoomPropRole> offWalls)
        {
            if (roles == null)
                return;

            for (var i = 0; i < roles.Count; i++)
            {
                var role = roles[i];
                if (IsFreestandingRole(request, catalog, role))
                    offWalls.Add(role);
                else
                    onWalls.Add(role);
            }
        }

        /// <summary>
        ///     Places the roles that stand clear of the walls, centred on the room's own floor.
        /// </summary>
        /// <remarks>
        ///     IT RUNS AFTER THE WALL PROPS, deliberately: a seat group is filled from what is already in the
        ///     room, and the anchor has to be in that set before its chairs are arranged around it — otherwise
        ///     a chair is free to be seated through the table it belongs to.
        /// </remarks>
        private static void EmitFreestanding(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropRole> roles,
            List<RoomPropPlacement> into)
        {
            for (var i = 0; i < roles.Count; i++)
            {
                var role = roles[i];
                var isAnchor = request.HasSeatGroup && role == request.SeatAnchorRole;

                // AN ANCHOR IS SIZED TO THE ROOM; everything else free-standing still takes the smallest piece
                // that fits, which is what lets a lounge into a narrow room.
                var module = isAnchor
                    ? PickAnchorModule(request, catalog, role, Mix(request.Seed, FreestandingSalt + i))
                    : PickFittingModule(catalog, role, float.MaxValue, request.Interior,
                        Mix(request.Seed, FreestandingSalt + i));

                if (!module.IsValid)
                    continue;

                into.Add(BuildCentredPlacement(request, module, role));
            }
        }

        /// <summary>
        ///     The anchor of a seat group: the LARGEST piece of that role the room can hold WITH ITS SEATS.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     SMALLEST-FIRST IS RIGHT FOR A FIXTURE AND WRONG FOR A TABLE. <c>PickFittingModule</c> takes the
        ///     smallest piece of a role, which is what lets all three required roles fit a narrow bathroom — but
        ///     a free-standing anchor has no run to squeeze into, so the same preference picked the meanest
        ///     table on the shelf. Measured: a 5.9 x 5.8 m dining room was given a 1.000 m table, which then
        ///     seated two chairs. A dining table is the piece the room is arranged around; it should be the
        ///     largest one the room can hold with room to sit at it.
        ///     </para>
        ///     <para>
        ///     THE BUDGET IS THE ROOM MINUS A CHAIR ON EVERY SIDE. The anchor is centred and its seats go on its
        ///     two long sides, so the depth is what has to clear the chairs and the run is what has to clear the
        ///     ends. Testing the run against the room's LONGER axis and the depth against the shorter one is
        ///     safe because <see cref="BuildCentredPlacement"/> lays the run along the longer axis.
        ///     </para>
        ///     <para>
        ///     WHEN NOTHING FITS THE BUDGET IT FALLS BACK rather than refusing: a room too small for a table and
        ///     its chairs should still get the smallest table, with as many chairs as the clash test allows, and
        ///     not come out empty.
        ///     </para>
        /// </remarks>
        private static RoomPropModule PickAnchorModule(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog, RoomPropRole role, int seed)
        {
            var alongBudget = Mathf.Max(request.Interior.width, request.Interior.height) - 2f * DefaultSeatClearance;
            var acrossBudget = Mathf.Min(request.Interior.width, request.Interior.height) - 2f * DefaultSeatClearance;

            if (alongBudget <= 0f || acrossBudget <= 0f)
                return PickFittingModule(catalog, role, float.MaxValue, request.Interior, seed);

            var fitting = new List<RoomPropModule>(8);

            for (var i = 0; i < catalog.Count; i++)
            {
                var m = catalog[i];
                if (m.Role != role || !m.IsValid)
                    continue;

                // The run is the long axis and the depth the short one, because that is how it will be laid out.
                if (m.AxisFootprint > alongBudget)
                    continue;
                if (m.MaxDepth - m.MinDepth > acrossBudget)
                    continue;

                fitting.Add(m);
            }

            if (fitting.Count == 0)
                return PickFittingModule(catalog, role, float.MaxValue, request.Interior, seed);

            // Largest first, so "the next size down" is simply the next entry.
            fitting.Sort((a, b) => b.AxisFootprint.CompareTo(a.AxisFootprint));

            var tolerance = Mathf.Max(0.05f, fitting[0].AxisFootprint * AnchorChoiceToleranceFraction);
            var ties = new List<RoomPropModule>(8);
            for (var i = 0; i < fitting.Count; i++)
                if (fitting[i].AxisFootprint >= fitting[0].AxisFootprint - tolerance)
                    ties.Add(fitting[i]);

            ties.Sort((a, b) => string.CompareOrdinal(a.Prefab, b.Prefab));
            return ties[PickIndex(seed, 0, ties.Count)];
        }

        /// <summary>
        ///     The pose of a prop that owns no wall: its geometry CENTRED on the room's floor, its run along the
        ///     room's longer axis, and its front facing the nearer of the two walls on that axis.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE GEOMETRY IS WHAT IS CENTRED, NOT THE PIVOT. A prop's pivot sits wherever its author put it —
        ///     measured, <c>BathTub06</c>'s pivot is 0.512 m from one edge and 0.688 m from the other — so
        ///     centring the pivot puts the piece visibly off-centre by half that difference. The four corners of
        ///     the measured run x depth rectangle are rotated by the yaw and re-boxed, and the pivot is then
        ///     placed so that BOX lands on the room's centre.
        ///     </para>
        ///     <para>
        ///     THE RUN FOLLOWS THE LONGER AXIS, which is the one arrangement that does not need an aesthetic
        ///     judgement: a 1.2 x 1.9 m dining table in a 5.9 x 5.8 m room has to lie along the dimension that
        ///     fits it, and it is also what a table's own shape asks for. The front then faces the nearer wall on
        ///     that axis, so the piece reads as facing into the room rather than into a corner.
        ///     </para>
        ///     <para>
        ///     THE FRONT DATUM IS HONOURED, via <see cref="RoomPropModule.FacingYaw"/>, so a piece authored
        ///     with its front on local -Z is turned the same way it would be on a wall. Skipping it here would
        ///     put the one prop whose front is a measurement rather than a convention back-to-front in the
        ///     middle of the room — the same defect, in the one place no wall clearance can reveal it.
        ///     </para>
        /// </remarks>
        private static RoomPropPlacement BuildCentredPlacement(
            in RoomPlacementRequest request, in RoomPropModule module, RoomPropRole role)
        {
            // The run lies along the room's longer axis, so a table fits the dimension it needs.
            var runAlongX = request.Interior.width >= request.Interior.height;

            // Facing the nearer wall on that axis: -Z when the run is along X, -X when it is along Z.
            var faceInto = runAlongX ? new Vector2(0f, -1f) : new Vector2(-1f, 0f);
            var yaw = module.FacingYaw(InwardYaw(faceInto));

            var rad = yaw * Mathf.Deg2Rad;
            var cos = Mathf.Cos(rad);
            var sin = Mathf.Sin(rad);

            // The measured footprint's own box, as an offset from the pivot. Same corner walk as FootprintOf,
            // with the pivot left out so the result is the shape's offset rather than its position.
            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minZ = float.MaxValue;
            var maxZ = float.MinValue;

            for (var corner = 0; corner < 4; corner++)
            {
                var lx = (corner & 1) == 0 ? module.MinAlongRun : module.MaxAlongRun;
                var lz = (corner & 2) == 0 ? module.MinDepth : module.MaxDepth;

                // Unity's yaw turns local +Z toward +X.
                var wx = lx * cos + lz * sin;
                var wz = -lx * sin + lz * cos;

                minX = Mathf.Min(minX, wx);
                maxX = Mathf.Max(maxX, wx);
                minZ = Mathf.Min(minZ, wz);
                maxZ = Mathf.Max(maxZ, wz);
            }

            var centre = request.Interior.center;
            var pivotX = centre.x - (minX + maxX) * 0.5f;
            var pivotZ = centre.y - (minZ + maxZ) * 0.5f;

            // CENTRING IS ONLY CORRECT WHILE THE PIECE FITS. A prop wider than the floor it was given cannot be
            // kept off the walls at all, and clamping it would pretend otherwise; when it does fit, the pivot is
            // pulled back so the geometry sits between the measured faces rather than through one.
            if (maxX - minX <= request.Interior.width)
                pivotX = Mathf.Clamp(pivotX,
                    request.Interior.xMin - minX, request.Interior.xMax - maxX);

            if (maxZ - minZ <= request.Interior.height)
                pivotZ = Mathf.Clamp(pivotZ,
                    request.Interior.yMin - minZ, request.Interior.yMax - maxZ);

            // The floor rule is unchanged from the wall path: the geometry bottoms on the floor, so the pivot
            // goes wherever that requires. Wall clutter keeps its logical height even if a room ever marks one
            // free-standing, because "mounted at 1.5 m" is a statement about the prop, not about the wall.
            var y = module.MountHeight > 0f
                ? module.MountHeight + module.BelowPivot
                : module.BelowPivot;

            return new RoomPropPlacement(
                module.Prefab, new Vector3(pivotX, y, pivotZ), Mathf.Repeat(yaw, 360f), role, -1, module.Guid);
        }
    }
}
#endif
