#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Packs a room of ANY size from measured prop modules, instead of requiring a hand-authored
    ///     layout prefab per room footprint.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A PLACER. Measured across the generated buildings, the bathroom came out 3x6 m (1x2 cells)
    ///     and 6x6 m (2x2) — never the 3x3 a square-cell assumption implies. A prefab-per-size catalog
    ///     grows combinatorially across the footprints a procedural generator produces; modules packed
    ///     onto wall runs cover every size from one small data set.
    ///     </para>
    ///     <para>
    ///     Pure geometry: no Unity lifecycle, no asset access, so every rule here is unit-testable and the
    ///     caller owns instantiation. That is also what lets the same code serve the generator and the
    ///     interactive placement tool.
    ///     </para>
    ///     <para>
    ///     This was <c>BathroomPacker</c>, which hard-coded its three required bathroom roles and its
    ///     clearance constants. Both now arrive as arguments — <c>requiredRoles</c> from the room's
    ///     <see cref="RoomPropPalette"/> and the clearances from the request — so one placer dresses any
    ///     room type. <see cref="BathroomPacker"/> remains as the bathroom-shaped entry point the
    ///     generator and its tests already call.
    ///     </para>
    ///     <para>
    ///     The OPTIONAL half — filling whatever run the required set leaves — lives in
    ///     <c>RoomPropPlacer.Optional.cs</c>, because it is a separate decision and this file was past 650
    ///     lines.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>
        ///     Default clear space between two adjacent modules along a run, used when a caller does not
        ///     supply a request.
        /// </summary>
        public const float DefaultModuleGap = 0.10f;

        /// <summary>Default space kept between a module and a room corner.</summary>
        public const float DefaultEndInset = 0.05f;

        /// <summary>Default gap between a freestanding module and the wall behind it.</summary>
        public const float DefaultFreestandingGap = 0.05f;

        /// <summary>Default clearance kept between a module's back and the wall face.</summary>
        public const float DefaultWallBackGap = 0.02f;

        /// <summary>Default half-width of the zone kept clear around a window.</summary>
        public const float DefaultWindowBand = 0.7f;

        /// <summary>Default cap on accessories, so a dressed room does not read as clutter.</summary>
        public const int DefaultMaxAccessories = 2;

        /// <summary>
        ///     Builds every wall of the room as a run, in the order -Z, +X, +Z, -X.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE YAWS ARE COMPUTED FROM EACH WALL'S INWARD NORMAL, not written down. A prop faces the room
        ///     along its own local +Z, so the yaw that makes it face inward is the rotation carrying +Z onto
        ///     that wall's normal — which is <c>Atan2(normal.x, normal.y)</c> in degrees, because Unity's +Z
        ///     is "forward" and +X is "right".
        ///     </para>
        ///     <para>
        ///     THIS WAS FOUR HAND-WRITTEN CONSTANTS FOR A LONG TIME, and they were wrong for the two ±X
        ///     walls — the case that is not obvious — which faced every prop on those walls away from the
        ///     room and pushed its front through the wall. A derivation cannot get the two perpendicular
        ///     walls out of step with the two parallel ones, and it survives the room being rotated.
        ///     </para>
        ///     <para>
        ///     <c>Atan2(x, y)</c> rather than <c>Atan2(y, x)</c> deliberately: with yaw 90, +Z maps to +X,
        ///     so a normal of (+1, 0) needs yaw 90 and the first argument must be the X component.
        ///     </para>
        ///     <para>
        ///     EVERY SIDE IS EMITTED AT FULL LENGTH BY THE RECTANGLE OVERLOAD, WHICH IS NOT ALWAYS TRUE OF THE
        ///     BUILDING. A room whose cells are not a rectangle is dressed as its largest rectangle, and along
        ///     the seam with the arm that was left out its edge is open floor. The
        ///     <see cref="RoomPlacementRequest" /> overload clips each run to the stretch that is really wall;
        ///     prefer it wherever a request is available.
        ///     </para>
        /// </remarks>
        public static List<WallRun> BuildWallRuns(in Rect interior) => BuildWallRuns(interior, null);

        /// <summary>
        ///     The room's wall runs, each clipped to the stretch of it that is really wall.
        /// </summary>
        /// <remarks>
        ///     See <see cref="RoomPlacementRequest.WallSolid"/>. A side with no solid stretch comes back ZERO
        ///     LENGTH, which is how the rest of the placer already spells "not a candidate" — <c>PickWall</c>
        ///     rejects anything under a metre.
        /// </remarks>
        public static List<WallRun> BuildWallRuns(in RoomPlacementRequest request) =>
            BuildWallRuns(request.Interior, request.WallSolid);

        /// <summary>Every wall as a run, clipped to the solid spans when the room is not a plain rectangle.</summary>
        public static List<WallRun> BuildWallRuns(in Rect interior, Vector2[] solid)
        {
            return new List<WallRun>(4)
            {
                // -Z wall: runs along X, inward is +Z.
                Wall(0, InwardYaw(new Vector2(0f, 1f)), interior.yMin,
                    interior.xMin, interior.xMax, new Vector2(0f, 1f), solid),
                // +X wall: runs along Z, inward is -X.
                Wall(1, InwardYaw(new Vector2(-1f, 0f)), interior.xMax,
                    interior.yMin, interior.yMax, new Vector2(-1f, 0f), solid),
                // +Z wall: runs along X, inward is -Z.
                Wall(2, InwardYaw(new Vector2(0f, -1f)), interior.yMax,
                    interior.xMin, interior.xMax, new Vector2(0f, -1f), solid),
                // -X wall: runs along Z, inward is +X.
                Wall(3, InwardYaw(new Vector2(1f, 0f)), interior.xMin,
                    interior.yMin, interior.yMax, new Vector2(1f, 0f), solid),
            };
        }

        /// <summary>One wall, clipped to its solid span. A null span array keeps the whole side.</summary>
        private static WallRun Wall(
            int id, float yaw, float wallCoord, float runStart, float runEnd, Vector2 inward, Vector2[] solid)
        {
            if (solid == null || id >= solid.Length)
                return new WallRun(id, yaw, wallCoord, runStart, runEnd, inward);

            var span = solid[id];

            // NO SOLID STRETCH AT ALL: a zero-length run, which every downstream phase already discards.
            if (span.y <= span.x)
                return new WallRun(id, yaw, wallCoord, runStart, runStart, inward);

            // Clipped to the side as well as to the span, so a span that overhangs the rectangle cannot
            // lengthen the run it belongs to.
            return new WallRun(id, yaw, wallCoord,
                Mathf.Max(runStart, span.x), Mathf.Min(runEnd, span.y), inward);
        }

        /// <summary>
        ///     The yaw, in degrees, that stands a prop against a wall with its FRONT facing into the room.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A PROP'S DEPTH IS ITS LOCAL Z AND ITS FRONT IS ITS LOCAL +Z, so the rotation wanted is the one
        ///     carrying +Z onto the wall's inward normal. Under Unity's yaw convention — positive Y turns +Z
        ///     toward +X — that rotation is <c>Atan2(nx, nz)</c> in degrees, with nothing added or subtracted.
        ///     </para>
        ///     <para>
        ///     THE <c>- 90</c> THAT USED TO BE SUBTRACTED HERE WAS WRONG, and wrong in the hardest way to
        ///     see: it left every prop standing SIDEWAYS, with its local X — the RUN — pointing into the room.
        ///     A prop then carried its run across the wall and its depth along it, so every fixture overhung
        ///     the wall plane by half its own width. Measured on the 5x5: a 1.356 m bath placed 0.390 m
        ///     through the +X wall, the run and depth spans of all four props swapped onto each other's axis,
        ///     and the yaw naming a wall the geometry was nowhere near. The run accessors on
        ///     <c>RoomPropModule</c> were blamed first; correcting those moved no geometry at all, because
        ///     the yaw is what decides which world axis the geometry lands on.
        ///     </para>
        ///     <para>
        ///     SETTLED AGAINST A HAND-AUTHORED LAYOUT, not against reasoning — which is how the bad value
        ///     survived. <c>BathroomLayout_B</c> is instanced in the 3x5 building's <c>Bathroom_L0</c>
        ///     (RoomVolume x -1.5..1.5, z 10.5..13.5) at identity rotation, and four of its props are backed
        ///     on the -Z wall at YAW 0 with their back edges on that wall's face to within 4 mm: toilet
        ///     10.499, rail 10.497, tissue 10.496, vanity 10.502 against a face at 10.500. The -Z wall's
        ///     inward normal is +Z, and <c>Atan2(0, 1)</c> is 0.
        ///     </para>
        ///     <para>
        ///     A PREVIOUS COMMENT HERE RECORDED THE OPPOSITE as verified — that the formula matched three
        ///     hand-corrected props at 0, 90 and 180 for the -X, +X and +Z walls. It does not produce those
        ///     numbers for those walls, and the note in <see cref="BuildWallRuns"/> directly above, that a
        ///     normal of (+1, 0) "needs yaw 90", is the correct arithmetic this body contradicted. Do not
        ///     restore the <c>- 90</c>.
        ///     </para>
        ///     <para>
        ///     Public so anything else standing a prop against a wall — the tool's own staging, or a future
        ///     socket-based path — gets the same answer rather than re-deriving it and disagreeing.
        ///     </para>
        /// </remarks>
        public static float InwardYaw(Vector2 inwardNormal) =>
            Mathf.Atan2(inwardNormal.x, inwardNormal.y) * Mathf.Rad2Deg;

        /// <summary>
        ///     Packs a room using a palette: its module set, its required roles in order, and its
        ///     clearances.
        /// </summary>
        public static bool TryPack(
            in RoomPlacementRequest request,
            RoomPropPalette palette,
            List<RoomPropPlacement> into,
            out string reason)
        {
            if (palette == null)
            {
                into?.Clear();
                reason = "no palette";
                return false;
            }

            return TryPack(request, palette.BuildModules(), palette.RequiredRoles, palette.OptionalRoles,
                into, out reason);
        }

        /// <summary>
        ///     Packs required fixtures, then optional ones, onto the longest wall no doorway touches.
        /// </summary>
        /// <param name="requiredRoles">
        ///     Roles that must ALL be seated, in the order they are placed. A room that cannot seat every
        ///     one is rejected whole.
        /// </param>
        /// <param name="optionalRoles">
        ///     Roles placed into whatever run is left, in the order given. Accessories are additionally
        ///     kept out of window zones.
        /// </param>
        /// <returns>
        ///     False when the room cannot hold every required role, in which case NOTHING is placed.
        ///     A bathroom with a bath and no toilet reads as broken, so a partial set is worse than an
        ///     empty room, and the caller leaves the room bare on failure.
        /// </returns>
        /// <remarks>
        ///     Fixtures are anchored at the end of the run FARTHEST from the doorway and laid out away
        ///     from it. Anchoring at a fixed end would put the bath across the door in a room whose door
        ///     sits at that end — the failure mode this whole path exists to avoid.
        /// </remarks>
        public static bool TryPack(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropRole> requiredRoles,
            IReadOnlyList<RoomPropRole> optionalRoles,
            List<RoomPropPlacement> into,
            out string reason)
        {
            into?.Clear();
            reason = null;

            if (catalog == null || catalog.Count == 0)
            {
                reason = "no modules in the catalog";
                return false;
            }

            // THE ROLE FILTERS ARE APPLIED TO THE CATALOG ITSELF, ONCE, BEFORE ANY PHASE RUNS. There are three
            // separate places that turn a role into modules — the required set's wall chooser, the optional set's
            // role collector, and the fill's picker — and a filter checked in each of them is a filter that will
            // eventually be forgotten in one. Narrowing the catalog here means every one of them, present and
            // future, sees the same restricted set for free.
            catalog = ApplyRolePrefixes(catalog, request);

            var runs = BuildWallRuns(request);

            // ONE WALL PER REQUIRED ROLE — see RoomPropPlacer.Spread.cs — for the roles that STAND AGAINST
            // WALLS. The roles that stand clear of them are planned off the wall entirely, and reserve no run:
            // see RoomPropPlacer.Freestanding.cs for the rule and the roles it covers.
            var wallRoles = new List<RoomPropRole>(4);
            var freeRoles = new List<RoomPropRole>(2);
            SplitBySeating(request, catalog, requiredRoles, wallRoles, freeRoles);

            var wallOptionals = new List<RoomPropRole>(4);
            var freeOptionals = new List<RoomPropRole>(2);
            SplitBySeating(request, catalog, optionalRoles, wallOptionals, freeOptionals);

            var chosen = PickWall(
                runs, request.Doorways, request.DoorBand, request.DoorFrontClearance, request.BlockedWalls,
                request.Seed,
                out var freeFrom, out var freeTo, out var found);

            // A ROOM WHOSE FURNITURE ALL STANDS CLEAR OF THE WALLS NEEDS NO WALL, so a missing usable run is
            // only a refusal when something in this room actually backs onto one. A dining room is the case
            // that matters: a table and its chairs in the middle of the floor do not care that every wall is a
            // doorway.
            if (!found && (wallRoles.Count > 0 || wallOptionals.Count > 0))
            {
                reason = "every wall is blocked by a doorway, or too short to carry furniture";
                return false;
            }

            if (found)
            {
                var anchorAtStart = AnchorAtStart(chosen, freeFrom, freeTo, request.Doorways, request.DoorBand);
                var primary = new WallSlot(chosen, freeFrom, freeTo, anchorAtStart);

                // Every required WALL role is still planned before anything is emitted, so a set that cannot be
                // seated in full places nothing rather than a partial one.
                var slots = CollectWallSlots(request, runs);
                if (!TrySeatRequiredAcrossWalls(request, catalog, wallRoles, slots, primary, into,
                        out reason, out var cursor, out var primaryAnchor))
                    return false;

                // BEDSIDE FIRST, because it is the only phase that needs a PLACE rather than a role. The stretch
                // of wall beside a bed is exactly what a cupboard would otherwise take, and a bed with two
                // tables beside it is the arrangement being asked for; a bed with a wardrobe against it is not.
                AddBedside(request, catalog, into);

                // THE ROOM'S NAMED FURNITURE NEXT, before anything that chooses for it. The optional pass below
                // spends up to `maxAccessories` slots on wall pieces of its own choosing, and the fill spends the
                // rest; a room that has asked for a dresser and a tallboy has to be given them before either.
                // THE PIECES THAT BELONG TO ONE ANOTHER FIRST, because they need wall that is still free and
                // because the stretch beside an anchor is exactly what a piece that may go anywhere would
                // otherwise take. A toilet-roll holder is not a cabinet and cannot be chosen by role alone: it has
                // to be beside the toilet, and the anchor it needs is already down from the required set.
                AddAttachments(request, catalog, into);

                AddPreferred(request, catalog, into);

                // Whatever run is left on the primary wall takes the optional WALL roles. The cursor is the far
                // edge of what the required set put THERE, so the optional props grow away from it rather than
                // into it. The anchor comes back from the seating pass because it can be FLIPPED there to keep
                // fixtures out of each other's way, and laying the accessories out from the original end would
                // put them straight through the fixtures that flip was avoiding.
                AddOptional(request, chosen, into, cursor, primaryAnchor, catalog, wallOptionals);

                // THEN THE SAME ROLES, ONE PER WALL, ROUND THE REST OF THE ROOM. A room's accessories are what a
                // person reads as its cupboards, and leaving them all on the wall the required set happened to
                // pick is what makes a dressed room look like one crowded wall and three bare ones. The limit is
                // one each so the spread cannot fill a wall with clutter, and the cap is shared with the fill's
                // budget because a cupboard placed here is a prop the room now holds.
                SpreadOptionals(request, catalog, wallOptionals, runs, chosen.Id, into);
            }

            // A FREE-STANDING PIECE IS NOT CLUTTER, so it is not counted against MaxAccessories: that cap exists
            // to stop a wall reading as clutter, and a lounge, an island or a dining table is furniture.
            EmitFreestanding(request, catalog, freeRoles, into);
            EmitFreestanding(request, catalog, freeOptionals, into);

            // A LOUNGE ARRANGES WHAT THE FREE-STANDING PASS JUST PUT DOWN, so it has to come after it — and
            // before the seat group, which it cannot affect. See RoomPropPlacer.Lounge.
            ArrangeLounge(request, catalog, into);

            // A GROUP ROLE GOES LAST, on the arrangement that is about to ship — see RoomPropPlacer.Seating.
            // It cannot move the required fixtures, so it does not belong in the anchor search, and it must come
            // after the free-standing anchor so a seat is tested against the table it is being arranged around.
            FillSeatsAroundAnchor(request, catalog, into);

            // THE FILL SPENDS WHAT IS LEFT OF THE ROOM'S BUDGET, after every other phase has had its say. It is
            // last because it is the only phase that may be freely declined: putting it earlier would let filler
            // take the run a required fixture needed.
            AddFill(request, catalog, FillRolesOf(request), into);

            return true;
        }

        /// <summary>
        ///     Offers the optional roles to every wall the required set is not on, one piece each.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ONE PER WALL IS THE POINT. <see cref="AddOptional" /> takes the whole accessory allowance onto a
        ///     single run, which is right when the accessories are wall clutter meant to sit with the fixtures and
        ///     wrong when they are furniture: a room whose two wardrobes and four chests all stand against the
        ///     wall the bath was on reads as one crowded wall and three bare ones.
        ///     </para>
        ///     <para>
        ///     A WALL WITH NO REQUIRED SET IS NOT BLOCKED AT ALL, which is what makes this cheap: passing the
        ///     run's own start as the cursor with the anchor at that end subtracts a zero-length span, so the
        ///     whole wall is offered rather than nothing.
        ///     </para>
        /// </remarks>
        private static void SpreadOptionals(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropRole> optionalRoles,
            List<WallRun> runs,
            int primaryWallId,
            List<RoomPropPlacement> into)
        {
            if (optionalRoles == null || optionalRoles.Count == 0)
                return;

            for (var i = 0; i < runs.Count; i++)
            {
                if (runs[i].Id == primaryWallId)
                    continue;

                // THE SAME RESERVATION THE REQUIRED SET OBEYS. Spreading must not undo the room's door avoidance:
                // the primary wall is already chosen clear of doors, and offering the OPTIONAL roles to every other
                // wall including the doorway one put a cupboard back against the door the rest of the placer had
                // just been told to leave alone.
                if (IsWallReserved(request.BlockedWalls, runs[i].Id))
                    continue;

                // The budget is a ceiling on the whole room, so it stops the spread as well as the fill.
                if (request.PropBudget > 0 && into.Count >= request.PropBudget)
                    return;

                AddOptional(request, runs[i], into, runs[i].RunStart, true, catalog, optionalRoles, 1);
            }
        }

        /// <summary>
        ///     The roles the fill phase may repeat, taken from the request.
        /// </summary>
        /// <remarks>
        ///     EMPTY BY DEFAULT, which is what keeps every existing room type exactly as it was: a filler role is
        ///     only ever added by a palette that also sets a prop budget, and a budget of zero means unlimited,
        ///     so a palette with neither is untouched by any of this.
        /// </remarks>
        private static IReadOnlyList<RoomPropRole> FillRolesOf(in RoomPlacementRequest request) =>
            request.FillRoles;

        /// <summary>
        ///     Narrows the catalog for any role the request restricts by name prefix.
        /// </summary>
        /// <remarks>
        ///     A ROLE THAT WOULD BE LEFT WITH NOTHING IS LEFT ALONE. If a prefix matches no module the room would
        ///     otherwise have been dressed with, dropping every candidate turns a restricted room into an empty
        ///     one; keeping them all instead means the room still gets a bed, just not the one that was asked for.
        ///     The room being furnished matters more than the archetype being exact.
        /// </remarks>
        private static IReadOnlyList<RoomPropModule> ApplyRolePrefixes(
            IReadOnlyList<RoomPropModule> catalog, in RoomPlacementRequest request)
        {
            if (request.RolePrefixes.Count == 0 && request.RoleExcludes.Count == 0)
                return catalog;

            var narrowed = new List<RoomPropModule>(catalog.Count);

            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];

                // EXCLUSIONS GO FIRST, because they are absolute: a piece the room has been told to avoid must
                // not come back through the prefix test below.
                if (request.IsExcluded(module.Role, module.Prefab))
                    continue;

                var prefix = request.PrefixFor(module.Role);

                if (prefix == null || module.Prefab == null ||
                    module.Prefab.StartsWith(prefix, System.StringComparison.Ordinal))
                    narrowed.Add(module);
            }

            // Nothing at all survived: hand back the unfiltered catalog rather than an empty one. A main bedroom
            // with a child's chest in it is a worse room than one with the right chest, but both are better than
            // a bare floor.
            return narrowed.Count == 0 ? catalog : narrowed;
        }

        /// <summary>
        ///     Seats the planned modules along the run and returns the cursor where they ended.
        /// </summary>
        /// <remarks>
        ///     Each module is given a SLAB of the run exactly as wide as its measured footprint, and its
        ///     pivot is then placed so the geometry fills that slab. Laying pivots out on a fixed pitch
        ///     instead is only correct while every prop happens to be centred on its own pivot, which
        ///     <c>BathTub06</c> is not — measured, it reaches 0.51 m one way and 0.69 m the other, so a
        ///     pitch-based layout pushed its long side 0.04 m through the room's wall.
        /// </remarks>
        private static float EmitPlanned(
            in RoomPlacementRequest request,
            in WallRun chosen,
            List<PlannedModule> planned,
            float freeFrom,
            float freeTo,
            bool anchorAtStart,
            List<RoomPropPlacement> into)
        {
            var offset = 0f;

            // A CENTRED ROLE LEADS ITS WALL FROM THE MIDDLE. Everything after it is laid out from where that
            // lands, so an arrangement stays one arrangement — see RoomPropPlacer.Centred.cs for the rule and
            // the room that made it necessary.
            if (planned.Count > 0 && IsCentredRole(request, planned[0].Role))
                offset = CentredOffset(request, chosen, planned[0].Module, freeFrom, freeTo, anchorAtStart);

            for (var i = 0; i < planned.Count; i++)
            {
                var module = planned[i].Module;
                var footprint = module.FootprintOn(chosen.RunsAlongX);

                // The slab's LOW edge on the run's axis.
                var slabLow = anchorAtStart
                    ? freeFrom + offset
                    : freeTo - offset - footprint;

                // The pivot goes where the module's geometry says: its run-axis LOW edge sits on the slab's low
                // edge. WHICH LOCAL EXTREME THAT IS DEPENDS ON WHETHER THE YAW MIRRORS THE RUN AXIS, which the
                // WALL's own yaw decides — yaw 180 maps local +X onto world -X, so the run lands reversed.
                // `SeatedRunMin` only compensated for the front-datum half-turn, so every piece with a
                // SYMMETRIC run (±0.678, ±0.168, ±0.392) was seated correctly and the one asymmetric run in the
                // set — BathTub06, [-0.512..0.688] — was seated 0.126 m through the wall.
                var pivotAlongRun = slabLow - SeatedRunMin(module, chosen);

                into.Add(BuildPlacement(request, module, planned[i].Role, chosen, pivotAlongRun));
                offset += footprint + request.ModuleGap;
            }

            return anchorAtStart ? freeFrom + offset : freeTo - offset;
        }

        /// <summary>The modules in the catalog offering a given role, ready to be sorted or searched.</summary>
        private static List<RoomPropModule> CollectRole(IReadOnlyList<RoomPropModule> catalog, RoomPropRole role)
        {
            var found = new List<RoomPropModule>(4);
            for (var i = 0; i < catalog.Count; i++)
                if (catalog[i].Role == role && catalog[i].IsValid)
                    found.Add(catalog[i]);
            return found;
        }


        /// <summary>
        ///     True when fixtures should be laid out from the free run's START, which is the end furthest
        ///     from the nearest doorway. Defaults to true when no doorway projects onto this wall.
        /// </summary>
        private static bool AnchorAtStart(
            in WallRun run, float freeFrom, float freeTo,
            IReadOnlyList<RoomDoorway> doorways, float band)
        {
            if (!TryGetDoorInterval(run, doorways, band, out var doorFrom, out var doorTo))
                return true;

            var doorCentre = (doorFrom + doorTo) * 0.5f;
            return Mathf.Abs(freeFrom - doorCentre) >= Mathf.Abs(freeTo - doorCentre);
        }

        /// <summary>
        ///     The wall with the longest clear run once doorways are subtracted. Ties break on the lower id
        ///     so a given room always packs the same way.
        /// </summary>
        /// <summary>
        ///     The wall that carries the fixtures: the one with the longest clear run, with the choice
        ///     RANDOMISED among walls of comparable length.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Picking strictly the longest made every room of a given size identical — two 3x6 m bathrooms
        ///     in one building came out byte-identical, which is what makes a generated building read as
        ///     generated rather than designed. Real rooms of the same shape differ: which wall the bath goes
        ///     against is a layout decision, not a constraint.
        ///     </para>
        ///     <para>
        ///     ONLY COMPARABLE WALLS ARE CANDIDATES. A wall is eligible when its clear run is within
        ///     <see cref="WallChoiceTolerance"/> of the longest, so the seed changes where the furniture
        ///     goes without ever risking a wall too short to hold it. That keeps a seeded room exactly as
        ///     packable as an unseeded one — a room that packs with one seed packs with every seed.
        ///     </para>
        /// </remarks>
        private static WallRun PickWall(
            List<WallRun> runs, IReadOnlyList<RoomDoorway> doorways, float doorBand, float doorFront,
            int reservedWalls,
            int seed,
            out float freeFrom, out float freeTo, out bool found)
        {
            WallRun chosen = default;
            var bestLength = 0f;
            freeFrom = 0f;
            freeTo = 0f;
            found = false;

            // Pass one: find the longest usable run, which is also the fallback when nothing ties with it.
            for (var i = 0; i < runs.Count; i++)
            {
                var candidate = runs[i];

                // A wall the caller reserved (a doorway's own wall, for door avoidance) is not a candidate
                // at all — removing only the doorway's own stretch still allows furniture hard against it.
                if (IsWallReserved(reservedWalls, candidate.Id))
                    continue;

                if (!TryGetFreeInterval(candidate, doorways, doorBand, doorFront, out var from, out var to))
                    continue;

                var length = to - from;
                if (length < 1f)
                    continue;

                if (found && length <= bestLength + 0.001f)
                    continue;

                chosen = candidate;
                bestLength = length;
                freeFrom = from;
                freeTo = to;
                found = true;
            }

            if (!found)
                return chosen;

            // Pass two: collect every wall close enough to the best to be an equally good choice, and let
            // the seed pick between them. With one candidate this is the same answer as before.
            var ties = new List<WallRun>(4);
            for (var i = 0; i < runs.Count; i++)
            {
                var candidate = runs[i];
                if (IsWallReserved(reservedWalls, candidate.Id))
                    continue;

                if (!TryGetFreeInterval(candidate, doorways, doorBand, doorFront, out var from, out var to))
                    continue;

                if (to - from < bestLength - WallChoiceTolerance)
                    continue;

                ties.Add(candidate);
            }

            if (ties.Count <= 1)
                return chosen;

            // Sorted so the pick does not depend on how the runs happened to be ordered.
            ties.Sort((a, b) => a.Id.CompareTo(b.Id));

            var pick = ties[Mathf.Abs(seed) % ties.Count];
            if (!TryGetFreeInterval(pick, doorways, doorBand, doorFront, out freeFrom, out freeTo))
                return chosen;

            return pick;
        }

        /// <summary>
        ///     How much shorter than the longest a wall's clear run may be and still be an equally good
        ///     choice. A metre is roughly one fixture: below that, the shorter wall would seat a visibly
        ///     poorer set rather than merely a different arrangement.
        /// </summary>
        private const float WallChoiceTolerance = 1.0f;

        /// <summary>True when a wall id is in a <see cref="RoomPlacementRequest.BlockedWalls"/> mask.</summary>
        public static bool IsWallReserved(int mask, int wallId) => (mask & (1 << wallId)) != 0;


        /// <summary>
        ///     The module of a role to use: the smallest that fits, RANDOMISED among pieces of comparable
        ///     size.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Smallest-first is kept because it is what lets all three required roles fit a narrow room,
        ///     where preferring a large bath would consume the run and fail the whole pack. But always
        ///     taking the very smallest meant every bathroom got the same bath, the same toilet and the same
        ///     vanity — the single biggest reason a generated row of houses looks stamped.
        ///     </para>
        ///     <para>
        ///     Only pieces within <see cref="PieceChoiceTolerance"/> of the smallest are candidates, so a
        ///     seed varies WHICH bath you get without varying WHETHER it fits.
        ///     </para>
        /// </remarks>
        private static RoomPropModule PickFittingModule(
            IReadOnlyList<RoomPropModule> catalog, RoomPropRole role, float availableRun,
            in Rect interior, int seed)
        {
            var fitting = new List<RoomPropModule>(4);

            for (var i = 0; i < catalog.Count; i++)
            {
                var m = catalog[i];
                if (m.Role != role || !m.IsValid)
                    continue;

                // Fitted on the measured FOOTPRINT along the run, not the nominal width: a prop whose
                // geometry reaches past its pivot occupies more wall than its width suggests.
                if (m.AxisFootprint > availableRun)
                    continue;
                if (m.Protrusion > interior.height + 0.001f && m.Protrusion > interior.width + 0.001f)
                    continue;

                fitting.Add(m);
            }

            if (fitting.Count == 0)
                return default;

            // Smallest first, so "the next size up" is simply the next entry.
            fitting.Sort((a, b) => a.AxisFootprint.CompareTo(b.AxisFootprint));

            var ties = new List<RoomPropModule>(4);
            for (var i = 0; i < fitting.Count; i++)
                if (fitting[i].AxisFootprint <= fitting[0].AxisFootprint + PieceChoiceTolerance)
                    ties.Add(fitting[i]);

            // ONE MEMBER IS A STAMPED ROOM, and that is not hypothetical: the three vanities are 0.785, 1.042
            // and 1.042 m of run, so the 0.20 m band admitted only the smallest and every room on every seed
            // got the same vanity — measured by the randomisation sweep, which is what would have caught it
            // earlier had it existed. Widening by ONE size step keeps the preference for small pieces (which is
            // what lets all three roles fit a narrow room) while giving the seed something to choose between.
            // It cannot seat a piece that does not fit, because `fitting` holds only pieces that do.
            if (ties.Count == 1 && fitting.Count > 1)
            {
                var next = fitting[1].AxisFootprint;
                ties.Clear();
                for (var i = 0; i < fitting.Count; i++)
                    if (fitting[i].AxisFootprint <= next + 0.001f)
                        ties.Add(fitting[i]);
            }

            ties.Sort((a, b) => string.CompareOrdinal(a.Prefab, b.Prefab));
            return ties[PickIndex(seed, 0, ties.Count)];
        }

        /// <summary>
        ///     How much wider than the smallest a piece may be and still count as an equal choice. Roughly a
        ///     hand's width: enough to swap one vanity for another, not enough to swap a basin for a
        ///     double vanity and change whether the rest of the room fits.
        /// </summary>
        private const float PieceChoiceTolerance = 0.20f;

        /// <summary>
        ///     A small deterministic hash of a seed and a SALT, so one seed drives several independent choices.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY NOT <c>Seed + salt</c>. The wall scan and the module pick were both driven by
        ///     <c>Seed + roleIndex</c>, so neighbouring seeds moved the two choices TOGETHER: seed 0 and seed 4
        ///     started the same role on the same wall and rotated the same tie list, so re-placing a room with
        ///     a fresh seed often returned the arrangement that was already there. Mixing decorrelates them,
        ///     which is what makes "a different seed is a different room" true rather than approximately true.
        ///     </para>
        ///     <para>
        ///     It must stay DETERMINISTIC and platform-independent — the seed is logged so a layout that was
        ///     accepted can be reproduced, and that promise is void if the hash differs between machines.
        ///     Integer arithmetic only, no <c>string.GetHashCode</c> (randomised per process) and no
        ///     <c>System.Random</c> (implementation-defined across runtimes).
        ///     </para>
        /// </remarks>
        private static int Mix(int seed, int salt)
        {
            unchecked
            {
                var h = (uint)seed * 0x9E3779B1u ^ (uint)salt * 0x85EBCA77u;
                h ^= h >> 15;
                h *= 0x2545F491u;
                h ^= h >> 13;
                return (int)(h & 0x7FFFFFFFu);
            }
        }

        /// <summary>
        ///     The index to take from <paramref name="count"/> equal candidates, from a mixed seed.
        /// </summary>
        /// <remarks>
        ///     Public so callers OUTSIDE the placer draw from the same stream rather than inventing a second one.
        ///     The bedroom archetype is the case that needed it: it decides which bed a room gets before the
        ///     placer is ever handed the request, and a hand-rolled hash there would be a second RNG whose
        ///     determinism promise is separate from this one's.
        /// </remarks>
        public static int PickIndex(int seed, int salt, int count) =>
            count <= 1 ? 0 : Mix(seed, salt) % count;

        /// <summary>
        ///     Where a prop's CHILD belongs — a basin on a vanity — in the same room-local frame as its parent.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A CHILD IS SEATED ON ITS PARENT'S WALL FROM ITS OWN DEPTH. Copying the parent's pivot put a basin
        ///     whose geometry reaches 0.328 m behind its own pivot onto a vanity whose pivot stands 0.252 m off
        ///     the wall: 0.076 m of basin inside the plaster, on every seed that chose that vanity — measured,
        ///     3 of 8. Centring it on the vanity only halved it, because a basin is genuinely deeper than the
        ///     vanity top it stands on.
        ///     </para>
        ///     <para>
        ///     THE WALL IS THE SAME WALL, at the same clearance, which is the point: both extremes end up
        ///     <c>clearance</c> off the plaster, so the basin's back sits on the wall exactly as the vanity's
        ///     does and the basin overhangs the vanity's front instead — which is what a basin on a vanity looks
        ///     like. The clearance cancels out of the shift, so this needs no access to the palette's gaps.
        ///     </para>
        ///     <para>
        ///     The child shares its parent's rotation and is authored in the same frame, so which of its depth
        ///     extents faces the wall is decided by the PARENT's front datum — the same rule that decides the
        ///     parent's own wall side. The run is left at the parent's: both vanities and both basins here are
        ///     symmetric along it, so the child is centred on the parent by construction.
        ///     </para>
        /// </remarks>
        public static Vector3 ChildRoomLocal(
            in RoomPropPlacement parent, in RoomPropModule parentModule, float height,
            float childMinDepth, float childMaxDepth)
        {
            var childWallSide = parentModule.FrontIsNegativeZ ? -childMaxDepth : childMinDepth;
            var shift = parentModule.WallSideDepth - childWallSide;

            // Outward is local +Z for a front-at-minus-Z prop and local -Z for every other, so the INWARD
            // normal — the direction a positive shift must move the child — is the negation in that case.
            var yaw = parent.Yaw * Mathf.Deg2Rad;
            var sign = parentModule.FrontIsNegativeZ ? -1f : 1f;

            return new Vector3(
                parent.Pivot.x + sign * Mathf.Sin(yaw) * shift,
                height,
                parent.Pivot.z + sign * Mathf.Cos(yaw) * shift);
        }

        /// <summary>
        ///     The module's run-axis extreme that lands on a slab's LOW edge when it is seated on this wall.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A PROP'S RUN IS NOT ALWAYS LAID OUT THE SAME WAY ROUND. Its effective yaw is the wall's inward
        ///     yaw, turned a further 180 when its front is authored on local -Z — and a yaw mirrors the run axis
        ///     whenever it points local +X the other way along the wall: for a wall running along X that is
        ///     <c>cos yaw &lt; 0</c>, and for one running along Z it is <c>sin yaw &gt; 0</c>. When it mirrors,
        ///     the geometry's low edge along the run belongs to <c>MaxAlongRun</c>, not <c>MinAlongRun</c>.
        ///     </para>
        ///     <para>
        ///     A SYMMETRIC RUN CANNOT TELL THE DIFFERENCE, which is why this went unnoticed: nine of the ten
        ///     pieces here have <c>MinAlongRun == -MaxAlongRun</c>, and the tenth is a 1.20 m shower tray
        ///     recorded from -0.512 to +0.688. Measured: that tray sat 0.126 m through the wall on 2 of every 8
        ///     seeds, and 0.776 m across a doorway on 6 of 8 — one term, two symptoms.
        ///     </para>
        /// </remarks>
        private static float SeatedRunMin(in RoomPropModule module, in WallRun run)
        {
            var yaw = module.FacingYaw(run.Yaw) * Mathf.Deg2Rad;
            var mirrored = run.RunsAlongX ? Mathf.Cos(yaw) < 0f : Mathf.Sin(yaw) > 0f;
            return mirrored ? -module.MaxAlongRun : module.MinAlongRun;
        }

        /// <summary>
        ///     Turns a planned module plus the position of its PIVOT along the run into a room-local pose.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ONE RULE SEATS EVERY PROP: the geometry's TRAILING edge goes at a clearance from the wall
        ///     face, and the pivot goes wherever that puts it. All the branches decide is the CLEARANCE —
        ///     wall-backed fixtures and wall clutter sit tight to the wall, a freestanding prop stands off
        ///     it.
        ///     </para>
        ///     <para>
        ///     THE PIVOT IS NEVER THE MOUNTING PLANE, which is the assumption that has cost the most here.
        ///     Measured: <c>TowelHanger03</c> reaches 0.103 m behind its own pivot, <c>Toilet02</c> 0.324 m
        ///     behind its own, and <c>BathTub06</c>'s pivot is 0.512 m from one edge and 0.688 m from the
        ///     other — so a rule written against the pivot rather than the extents seats each prop a
        ///     DIFFERENT distance into the wall. Reading a nominal size is the same failure in another form,
        ///     and is what put a tray through a wall.
        ///     </para>
        ///     <para>
        ///     <paramref name="pivotAlongRun"/> is the pivot's position ALONG the wall, which is world X for
        ///     a run that follows X and world Z for one that does not. The depth term is applied on the
        ///     other axis.
        ///     </para>
        /// </remarks>
        private static RoomPropPlacement BuildPlacement(
            in RoomPlacementRequest request,
            in RoomPropModule module,
            RoomPropRole role,
            in WallRun run,
            float pivotAlongRun)
        {
            var normal = run.InwardNormal;

            // Distance from the wall face to the pivot, measured outward along the inward normal. Every
            // term is read on the axis the module is ROTATED onto, because a prop facing +/-X has its local
            // X and Z extents swapped.
            var alongX = run.RunsAlongX;

            // HOW FAR THE PIVOT SITS OFF THE WALL FACE, which is the only thing this needs to work out.
            // Stated as "where must the pivot be so that the geometry lands where it should":
            //
            //   wall-backed / wall clutter -> the trailing edge at WallBackGap
            //   freestanding               -> the trailing edge at FreestandingGap
            //
            // The extents are read on local Z, because a prop's depth is its local Z whichever wall it is
            // rotated onto — the YAW is what turns local X onto the run, so no term here needs permuting.
            //
            // WHICH END IS THE WALL END IS PER MODULE. WallSideDepth is the local-Z extreme that belongs
            // against the wall, and it is MEASURED rather than assumed. Every prefab in this set turns out to
            // face local -Z — a vanity's drawer face and a toilet's bowl both — but the flag stays per module
            // because that is a fact about each prefab, not a rule this file gets to state.
            var wallSide = module.WallSideDepth;
            var clearance = module.WallBacked || module.IsWallMounted
                ? request.WallBackGap
                : request.FreestandingGap;

            // `offWall` is measured OUTWARD FROM THE WALL FACE, along the inward normal, to where the pivot
            // goes — so the geometry's WALL-SIDE edge lands at `offWall + wallSide`, and putting that edge at
            // the clearance means offWall = clearance - wallSide. A NEGATIVE wallSide (geometry reaching back
            // past its pivot) therefore pushes the pivot AWAY from the wall.
            //
            // THE SIGN OF THIS TERM IS WHAT EVERYTHING HERE TURNED ON, so it is stated as the derivation it
            // is rather than as a formula to be adjusted. An earlier form subtracted the clearance instead,
            // which seats the wall-side edge WallBackGap INSIDE the wall — measured -0.020 on the bath, the
            // toilet AND the vanity, i.e. exactly the clearance, buried. The wall-mounted branch above it did
            // not read the extents at all, so the rail kept the pivot 0.020 off the wall while its mounting
            // plane reaches 0.103 behind it: measured -0.083.
            var offWall = clearance - wallSide;

            // Position within the room, using the run's own axis for the along-wall term.
            float x, z;
            if (run.RunsAlongX)
            {
                x = pivotAlongRun;
                z = run.WallCoord + normal.y * offWall;
            }
            else
            {
                x = run.WallCoord + normal.x * offWall;
                z = pivotAlongRun;
            }

            // THE PIVOT IS NEVER THE MOUNTING PLANE, and VERTICALLY IT IS NOT THE FLOOR EITHER. Both cases are
            // solved the same way as the horizontal ones above: work out where the GEOMETRY has to land, then put
            // the pivot wherever that requires. `BelowPivot` is the measured distance from the pivot down to the
            // lowest geometry, so the pivot belongs at `+BelowPivot` to bottom the module on the floor — the
            // negation that used to be here drove the pivot DOWN by that distance and sank every shower column
            // that hangs below its own origin.
            //
            // WALL CLUTTER TAKES ITS LOGICAL HEIGHT INSTEAD, and the pivot follows the same correction: a towel
            // rail mounted 1.5 m up has its pivot at 1.5 + BelowPivot, not at the floor.
            var y = module.MountHeight > 0f
                ? module.MountHeight + module.BelowPivot
                : module.BelowPivot;

            return new RoomPropPlacement(
                module.Prefab, new Vector3(x, y, z), module.FacingYaw(run.Yaw), role, -1, module.Guid);
        }

        /// <summary>One planned required role, held until the whole set is known to fit.</summary>
        private readonly struct PlannedModule
        {
            internal readonly RoomPropModule Module;
            internal readonly RoomPropRole Role;

            internal PlannedModule(RoomPropModule module, RoomPropRole role)
            {
                Module = module;
                Role = role;
            }
        }
    }
}
#endif
