#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The FILL half of the room placer: spending a room's prop budget on repeatable pieces after its required
    ///     and optional sets are down.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A THIRD PHASE. The required set places ONE module per role and the optional set places at most one
    ///     per role per free stretch, both capped by <c>MaxAccessories</c> — a cap that exists so a wall does not
    ///     read as clutter. Neither can produce a room with fifteen pieces in it, which is what a bedroom is
    ///     specified to hold: measured before this existed, every bedroom in every shipped prefab came out with
    ///     exactly three props, one bed, one chest and one wardrobe, in a 5.9 x 5.8 m room.
    ///     </para>
    ///     <para>
    ///     THE FREE SPACE IS RECOMPUTED AFTER EVERY PIECE, not collected once. A row of chests along a wall is
    ///     placed shoulder to shoulder, and each one has to see the one before it; collecting the intervals once
    ///     and then seating repeatedly into them is how two pieces land in the same place. That is also why this
    ///     cannot simply be the optional roles listed many times over.
    ///     </para>
    ///     <para>
    ///     EVERY WALL IS VISITED, so unlike <c>AddOptional</c> this cannot rely on the wall having been chosen to
    ///     be clear of doors — doorways, windows and the pieces already standing in the room are all accounted
    ///     for before anything is placed.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>The shortest free run worth starting another filler piece in, in metres.</summary>
        /// <remarks>
        ///     Below this the piece would be a fragment jammed against a corner. The narrowest filler in this pack
        ///     is 0.36 m, so this only ever rejects a run that could not have held one anyway.
        /// </remarks>
        private const float MinFillRun = 0.24f;

        /// <summary>How close a footprint must come to a wall's plane to count as standing against it.</summary>
        private const float WallContact = 0.06f;

        /// <summary>Shared floor area, in square metres, before two pieces count as clashing.</summary>
        private const float ClashTolerance = 0.001f;

        /// <summary>How many different modules to try before a fill slot is given up.</summary>
        private const int FillAttempts = 4;

        /// <summary>Salt base for the fill's draws, kept clear of the required and optional phases.</summary>
        private const int FillSalt = 4201;

        /// <summary>
        ///     Spends the room's prop budget on filler roles, ONE PIECE PER WALL IN TURN.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ROUND ROBIN, NOT WALL BY WALL, and that is the whole design. Filling the longest wall to its end
        ///     before moving on is what a fitted kitchen run wants and what a bedroom does not: measured on the
        ///     4x3, it put FOUR pieces in a row along one wall — a wardrobe, a lowboy, a chest and a tallboy,
        ///     shoulder to shoulder between x 7.17 and 8.49 — while the opposite wall stood completely bare. A
        ///     room reads as furnished when its furniture is spread around it, not when one wall is stacked.
        ///     </para>
        ///     <para>
        ///     EACH PIECE GOES ON THE WALL WITH THE MOST ROOM LEFT, recomputed after every placement. That is
        ///     what makes it spread rather than merely alternate: a piece that fits nowhere is skipped and the
        ///     next wall is tried, so a room with one long wall and three short ones still uses all four.
        ///     </para>
        /// </remarks>
        private static void AddFill(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropRole> fillRoles,
            List<RoomPropPlacement> into)
        {
            if (request.PropBudget <= 0 || fillRoles == null || fillRoles.Count == 0 || into == null)
                return;

            if (into.Count >= request.PropBudget)
                return;

            // A WALL THE CALLER RESERVED IS NOT OFFERED TO THE FILL EITHER. `BlockedWalls` is how a room keeps its
            // entrance clear, and it is honoured by the required set, by the wall chooser and by every kitchen
            // path — but the fill visits EVERY wall by design, so without this check it walked straight past the
            // reservation and dressed the doorway wall the rest of the placer had been told to leave alone.
            var runs = new List<WallRun>(4);
            var all = BuildWallRuns(request.Interior);
            for (var i = 0; i < all.Count; i++)
                if (!IsWallReserved(request.BlockedWalls, all[i].Id))
                    runs.Add(all[i]);

            if (runs.Count == 0)
                return;

            var salt = FillSalt;

            // THE NAMED PIECES ALREADY WENT IN, in AddPreferred, before the phases that choose for the room. See
            // there for why they cannot wait until the fill.

            while (into.Count < request.PropBudget)
            {
                // THE WALL WITH THE MOST ROOM LEFT, measured against everything standing there now — including
                // what this loop has just added. Recomputed each time because that is what keeps the pieces
                // moving round the room instead of piling onto whichever wall started longest.
                var best = default(RoomPropPlacement);
                var bestRoom = MinFillRun;

                for (var i = 0; i < runs.Count; i++)
                {
                    var free = FreeStretchesOn(request, catalog, runs[i], runs, into);

                    foreach (var interval in free)
                    {
                        var room = interval.To - interval.From;
                        if (room <= bestRoom)
                            continue;

                        if (!TryPlaceFiller(request, catalog, fillRoles, runs[i], interval.From, room,
                                salt, into, out var candidate, out var width) || width <= 0f)
                            continue;

                        bestRoom = room;
                        best = candidate;
                    }
                }

                // Nothing on any wall has room for another piece, or nothing that fits will do: the room is as
                // full as it is going to get, whatever the budget says is left.
                if (best.Prefab == null)
                    break;

                into.Add(best);
                salt++;
            }
        }

        /// <summary>
        ///     Stands the room's NAMED pieces, biggest first, before anything that chooses freely.
        /// </summary>
        /// <remarks>
        ///     ITS OWN PHASE, NOT THE FILL'S OPENING MOVE, because the budget is spent in phase order and the fill
        ///     runs LAST. Measured with the groups inside the fill: the optional accessory pass had already taken
        ///     two slots — it places up to `maxAccessories` wall pieces of its own choosing — and the main bedroom
        ///     came out with a bed, three bedside tables and TWO WARDROBES, its tallboy having found the budget
        ///     gone. A room's named furniture has to be asked for before the phases that pick for it.
        /// </remarks>
        private static void AddPreferred(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into)
        {
            if (request.PreferredGroups.Count == 0 || into == null)
                return;

            // The same reservation the fill and the optional pass obey.
            var runs = new List<WallRun>(4);
            var all = BuildWallRuns(request.Interior);
            for (var i = 0; i < all.Count; i++)
                if (!IsWallReserved(request.BlockedWalls, all[i].Id))
                    runs.Add(all[i]);

            if (runs.Count == 0)
                return;

            var order = PreferredOrder(request.PreferredGroups, catalog);
            var salt = PreferredSalt;

            for (var g = 0; g < order.Count; g++)
            {
                if (request.PropBudget > 0 && into.Count >= request.PropBudget)
                    return;

                TryPlacePreferred(request, catalog, order[g], runs, into, ref salt);
            }
        }

        /// <summary>Salt base for the preferred draws, kept clear of the fill's own.</summary>
        private const int PreferredSalt = 7103;

        /// <summary>The preferred groups, the one needing the widest piece of wall first.</summary>
        private static List<RoomPlacementRequest.PreferredGroup> PreferredOrder(
            List<RoomPlacementRequest.PreferredGroup> groups, IReadOnlyList<RoomPropModule> catalog)
        {
            var order = new List<RoomPlacementRequest.PreferredGroup>(groups);
            if (order.Count < 2)
                return order;

            var widest = new Dictionary<int, float>(order.Count);
            for (var g = 0; g < order.Count; g++)
            {
                var best = 0f;
                for (var i = 0; i < catalog.Count; i++)
                    if (catalog[i].IsValid && catalog[i].Role == order[g].Role &&
                        order[g].Accepts(catalog[i].Prefab))
                        best = Mathf.Max(best, catalog[i].AxisFootprint);

                widest[g] = best;
            }

            // Carried alongside rather than looked up in the comparison, because the sort moves the groups and the
            // index used to key the table would stop matching them.
            var keyed = new List<(RoomPlacementRequest.PreferredGroup Group, float Width)>(order.Count);
            for (var g = 0; g < order.Count; g++)
                keyed.Add((order[g], widest[g]));

            keyed.Sort((a, b) => b.Width.CompareTo(a.Width));

            for (var g = 0; g < keyed.Count; g++)
                order[g] = keyed[g].Group;

            return order;
        }

        /// <summary>
        ///     Stands one piece satisfying a preferred group, on whichever wall has the most room for it.
        /// </summary>
        /// <remarks>
        ///     THE ONLY DIFFERENCE FROM THE FILL IS WHICH MODULE IS ASKED FOR: a group names the piece, the fill
        ///     draws one. It goes on the wall with the most room for the same reason the fill does — spreading is
        ///     what makes a room read as furnished rather than as one stacked wall.
        /// </remarks>
        private static bool TryPlacePreferred(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in RoomPlacementRequest.PreferredGroup group,
            List<WallRun> runs,
            List<RoomPropPlacement> into,
            ref int salt)
        {
            var best = default(RoomPropPlacement);
            var bestRoom = MinFillRun;

            for (var i = 0; i < runs.Count; i++)
            {
                var free = FreeStretchesOn(request, catalog, runs[i], runs, into);

                foreach (var interval in free)
                {
                    var room = interval.To - interval.From;
                    if (room <= bestRoom)
                        continue;

                    if (!TryFitPreferred(request, catalog, group, runs[i], interval.From, room, salt,
                            into, out var candidate, out var width) || width <= 0f)
                        continue;

                    bestRoom = room;
                    best = candidate;
                }
            }

            if (best.Prefab == null)
                return false;

            into.Add(best);
            salt++;
            return true;
        }

        /// <summary>Fits one module from a preferred group into a stretch, if any of its names will go.</summary>
        private static bool TryFitPreferred(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in RoomPlacementRequest.PreferredGroup group,
            in WallRun run,
            float cursor,
            float room,
            int salt,
            List<RoomPropPlacement> placed,
            out RoomPropPlacement placement,
            out float width)
        {
            placement = default;
            width = 0f;

            // Smallest first, so a group whose first name is a wide piece still fits a short stretch by trying a
            // narrower one of the SAME kind rather than giving the group up.
            var matches = new List<RoomPropModule>(4);
            for (var i = 0; i < catalog.Count; i++)
                if (catalog[i].IsValid && catalog[i].Role == group.Role && group.Accepts(catalog[i].Prefab))
                    matches.Add(catalog[i]);

            matches.Sort((a, b) =>
            {
                var byRun = a.AxisFootprint.CompareTo(b.AxisFootprint);
                return byRun != 0 ? byRun : string.CompareOrdinal(a.Prefab, b.Prefab);
            });

            for (var attempt = 0; attempt < matches.Count; attempt++)
            {
                var module = matches[(salt + attempt) % matches.Count];
                var span = module.FootprintOn(run.RunsAlongX);

                if (span <= 0f || span > room + FitSlack)
                    continue;

                if (module.WallBacked &&
                    OverlapsWindow(run, cursor, cursor + span, request.Windows, request.WindowBand))
                    continue;

                var candidate = BuildPlacement(request, module, module.Role, run,
                    cursor - SeatedRunMin(module, run));

                if (ClashesWithAny(FootprintOf(candidate, module), placed, catalog))
                    continue;

                placement = candidate;
                width = span;
                return true;
            }

            return false;
        }

        /// <summary>
        ///     The stretches of one wall still clear of its doorway and of the pieces standing against IT,
        ///     longest first.
        /// </summary>
        private static List<Interval> FreeStretchesOn(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in WallRun run,
            List<WallRun> runs,
            List<RoomPropPlacement> placed)
        {
            var free = new List<Interval>(3)
            {
                new(run.RunStart + request.EndInset, run.RunEnd - request.EndInset),
            };

            // THE DOORWAY, because the fill visits every wall rather than one picked to be clear of doors.
            if (TryGetDoorInterval(run, request.Doorways, request.DoorBand, out var doorFrom, out var doorTo))
                free = Subtract(free, doorFrom, doorTo);

            // EVERY PIECE ALREADY STANDING AGAINST **THIS** WALL, from any phase.
            for (var i = 0; i < placed.Count; i++)
            {
                var module = ModuleOf(catalog, placed[i]);
                if (!module.IsValid)
                    continue;

                var rect = FootprintOf(placed[i], module);
                if (!IsOnWall(rect, run, runs))
                    continue;

                var from = run.RunsAlongX ? rect.xMin : rect.yMin;
                var to = run.RunsAlongX ? rect.xMax : rect.yMax;

                // Half a gap either side, so the filler keeps its distance from the piece beside it.
                free = Subtract(free, from - request.ModuleGap * 0.5f, to + request.ModuleGap * 0.5f);
            }

            free.Sort((a, b) => b.Length.CompareTo(a.Length));
            return free;
        }

        /// <summary>
        ///     True when a footprint stands against THIS wall, and this is the wall it stands against.
        /// </summary>
        /// <remarks>
        ///     A PIECE IN A CORNER TOUCHES TWO WALLS AT ONCE. A bed along the +X wall of a 5.9 x 5.8 m room starts
        ///     0.02 m off that wall and 0.05 m off the one it runs up to, so asking each wall on its own whether
        ///     the piece touches it answers yes for BOTH — and the piece's span was then subtracted from the free
        ///     run of a wall it is not on. Measured: every piece on one wall quietly reserved a full-length stretch
        ///     of the perpendicular wall, which is how a room with 11 m of usable wall reported no room left for a
        ///     wardrobe while standing three pieces in a corner.
        /// </remarks>
        private static bool IsOnWall(in Rect rect, in WallRun run, List<WallRun> runs)
        {
            var gap = GapToWall(rect, run);
            if (gap > WallContact)
                return false;

            for (var i = 0; i < runs.Count; i++)
                if (runs[i].Id != run.Id && GapToWall(rect, runs[i]) < gap)
                    return false;

            return true;
        }

        /// <summary>True when a footprint comes close enough to a wall's plane to be standing against it.</summary>
        private static bool TouchesWall(in Rect footprint, in WallRun run) =>
            GapToWall(footprint, run) <= WallContact;

        /// <summary>
        ///     How far a footprint's nearest edge is from a wall's plane, in metres.
        /// </summary>
        /// <remarks>
        ///     THE DISTANCE, NOT A YES OR NO, because a piece in a corner is against TWO walls at once. A bed
        ///     placed along the +X wall of a 5.9 x 5.8 m room starts 0.02 m off that wall and 0.05 m off the -Z
        ///     one it runs up to, so "does it touch" is true of both and the first one tested wins — measured, a
        ///     bed on the +X wall was reported as standing on the -Z wall, and the bedside pair it was supposed to
        ///     get was placed on the wrong wall entirely. The wall it is really against is the NEAREST one, which
        ///     is also where `BuildPlacement` put its back.
        /// </remarks>
        private static float GapToWall(in Rect footprint, in WallRun run)
        {
            var offMin = run.RunsAlongX ? footprint.yMin : footprint.xMin;
            var offMax = run.RunsAlongX ? footprint.yMax : footprint.xMax;

            return Mathf.Min(Mathf.Abs(offMin - run.WallCoord), Mathf.Abs(offMax - run.WallCoord));
        }

        /// <summary>
        ///     The catalog entry a placement came from, found BY PREFAB NAME.
        /// </summary>
        /// <remarks>
        ///     NOT BY <c>ModuleIndex</c>, which is -1 on every placement a room builds. It looked like the way to
        ///     recover a placement's extents — a placement records the index, the catalog is in hand — but
        ///     <c>BuildPlacement</c> has never been given an index to record and writes -1, so every lookup
        ///     guarded on it silently skipped every prop. Measured: a clash check written against it reported a
        ///     clean room while a wardrobe stood 2.24 x 0.86 m inside a bed.
        /// </remarks>
        private static RoomPropModule ModuleOf(IReadOnlyList<RoomPropModule> catalog,
            in RoomPropPlacement placement)
        {
            if (placement.Prefab == null || catalog == null)
                return default;

            for (var i = 0; i < catalog.Count; i++)
                if (string.Equals(catalog[i].Prefab, placement.Prefab, System.StringComparison.Ordinal))
                    return catalog[i];

            return default;
        }

        /// <summary>
        ///     True when a candidate footprint shares floor with anything already standing in the room.
        /// </summary>
        /// <remarks>
        ///     THE FREE RUN IS NOT ENOUGH ON ITS OWN, and this is the check that proves it. Subtracting a wall's
        ///     free stretches keeps a row from overlapping itself ALONG that wall, but two walls MEET AT A CORNER:
        ///     a 1.9 x 2.3 m bed against the far wall reaches most of the way down the room, and a chest placed
        ///     against the perpendicular wall at that end lands inside it.
        /// </remarks>
        private static bool ClashesWithAny(
            in Rect candidate, List<RoomPropPlacement> placed, IReadOnlyList<RoomPropModule> catalog)
        {
            for (var i = 0; i < placed.Count; i++)
            {
                var module = ModuleOf(catalog, placed[i]);
                if (!module.IsValid)
                    continue;

                if (SharedArea(candidate, FootprintOf(placed[i], module)) > ClashTolerance)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Picks a filler that fits the run left AND the floor still free, taking the first role that has one.
        /// </summary>
        /// <remarks>
        ///     A ROLE THAT CANNOT FIT IS SKIPPED FOR THAT SLOT rather than ending the wall: the fill roles for a
        ///     bedroom are storage pieces that range from 0.36 m to 1.72 m, and stopping the row because the
        ///     largest of them would not fit the last 0.4 m is how a wall ends up empty at its end.
        /// </remarks>
        private static bool TryPlaceFiller(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropRole> fillRoles,
            in WallRun run,
            float cursor,
            float room,
            int salt,
            List<RoomPropPlacement> placed,
            out RoomPropPlacement placement,
            out float width)
        {
            placement = default;
            width = 0f;

            for (var r = 0; r < fillRoles.Count; r++)
            for (var attempt = 0; attempt < FillAttempts; attempt++)
            {
                // A DIFFERENT DRAW EACH ATTEMPT, so a piece that clashes or crosses a window is replaced by
                // another of the same role rather than ending the row. Every attempt still asks for something
                // that fits the run left, so this narrows the choice rather than bypassing the size test.
                var module = PickFittingModule(catalog, fillRoles[r], room, request.Interior,
                    Mix(request.Seed, salt * 31 + r * 7 + attempt));
                if (!module.IsValid)
                    continue;

                var span = module.FootprintOn(run.RunsAlongX);
                if (span <= 0f)
                    continue;

                // WALL CLUTTER MUST NOT CROSS A WINDOW — the same rule the optional roles follow. Floor-standing
                // storage may pass under one, but these are wall-backed chests.
                if (module.WallBacked &&
                    OverlapsWindow(run, cursor, cursor + span, request.Windows, request.WindowBand))
                    continue;

                // The piece's geometry is laid on the slab `[cursor, cursor + span]`; the pivot goes where the
                // module's own measured extents say, exactly as the required set is emitted.
                var candidate = BuildPlacement(request, module, module.Role, run,
                    cursor - SeatedRunMin(module, run));

                if (ClashesWithAny(FootprintOf(candidate, module), placed, catalog))
                    continue;

                placement = candidate;
                width = span;
                return true;
            }

            return false;
        }
    }
}
#endif
