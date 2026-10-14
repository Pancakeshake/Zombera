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
                // UP TO THE GROUP'S OWN CEILING, which is 1 for everything except the handful a room may
                // reasonably have twice. Seating one and stopping is what makes a bathroom hold ONE bath.
                for (var n = 0; n < order[g].MaxCount; n++)
                {
                    if (request.PropBudget > 0 && into.Count >= request.PropBudget)
                        return;

                    // A GROUP ALREADY SATISFIED IS NOT SEATED AGAIN. The required role set runs BEFORE this phase
                    // and may already have placed a piece of the same kind — a bedroom's `Storage` role places a
                    // dresser — so the named group would add a SECOND one and leave no room for the tallboy.
                    // Measured: `dresser=2 tallboy=0` in five seeds of sixteen.
                    if (SatisfiedIn(request, catalog, into, order[g]))
                        break;

                    if (!TryPlacePreferred(request, catalog, order[g], runs, into, ref salt))
                        break;
                }
            }
        }

        /// <summary>True when a group already has as many pieces standing as it asks for.</summary>
        private static bool SatisfiedIn(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> placed, in RoomPlacementRequest.PreferredGroup group)
        {
            var count = 0;

            for (var i = 0; i < placed.Count; i++)
            {
                var module = ModuleOf(catalog, placed[i]);
                if (group.Matches(module))
                    count++;
            }

            return count >= group.MaxCount;
        }

        /// <summary>
        ///     True when the module is a NAMED piece the room has already been given.
        /// </summary>
        /// <remarks>
        ///     THE FILL MUST NOT STAND A SECOND ONE. <see cref="AddPreferred" /> names the pieces a room is
        ///     furnished from and runs before the fill; the fill then draws freely from the same roles, so a group
        ///     that has been satisfied is exactly the thing it must not draw again. Measured on the 5.8 x 2.9 m
        ///     bedroom: the tallboy group had been seated, the wardrobe group had not, and the fill spent the last
        ///     slot on a SECOND TALLBOY — reported as `tallboy=2 wardrobe=0`. The room reads as a mistake, and the
        ///     count of named pieces stops meaning anything when the fill can mint more of them.
        /// </remarks>
        private static bool AlreadyNamedAndSeated(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> placed, in RoomPropModule module)
        {
            for (var g = 0; g < request.PreferredGroups.Count; g++)
            {
                var group = request.PreferredGroups[g];
                if (group.Matches(module) && SatisfiedIn(request, catalog, placed, group))
                    return true;
            }

            return false;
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
        ///     <para>
        ///     THE ONLY DIFFERENCE FROM THE FILL IS WHICH MODULE IS ASKED FOR: a group names the piece, the fill
        ///     draws one.
        ///     </para>
        ///     <para>
        ///     A BARE WALL OUTBIDS A DRESSED ONE WHATEVER ITS LENGTH, and that is the whole reason this does not
        ///     simply take the longest free stretch. A wall that has just taken a wardrobe is still the longest wall
        ///     in the room, so measuring room alone sends the dresser to the same wall, and the tallboy after it —
        ///     measured on the 4x3: a wardrobe, a lowboy, a chest and a tallboy shoulder to shoulder along one wall
        ///     between x 7.17 and 8.49 while the opposite wall stood completely bare. The count is the primary key
        ///     and the free stretch only breaks ties between walls carrying the same number of pieces.
        ///     </para>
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
            var bestOccupied = int.MaxValue;

            for (var i = 0; i < runs.Count; i++)
            {
                var occupied = CountOnWall(catalog, runs[i], runs, into);

                // MORE DRESSED THAN THE INCUMBENT: it cannot win on any stretch, so it is not searched.
                if (occupied > bestOccupied)
                    continue;

                // BARER THAN THE INCUMBENT: the incumbent is dropped rather than compared against, or a 5 m
                // stretch beside three pieces would outbid a clear 3 m wall and nothing would ever move.
                if (occupied < bestOccupied)
                {
                    best = default;
                    bestRoom = MinFillRun;
                    bestOccupied = occupied;
                }

                var free = FreeStretchesOn(request, catalog, runs[i], runs, into);

                foreach (var interval in free)
                {
                    var room = interval.To - interval.From;
                    if (room <= bestRoom)
                        continue;

                    if (!TryFitPreferred(request, catalog, group, runs[i], interval.From, interval.To, salt,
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

        /// <summary>
        ///     How many pieces already stand against one wall.
        /// </summary>
        /// <remarks>
        ///     Read through the same <see cref="IsOnWall" /> test the free-stretch subtraction uses, so a piece in a
        ///     corner is counted against the wall it is really against and not against both.
        /// </remarks>
        private static int CountOnWall(
            IReadOnlyList<RoomPropModule> catalog, in WallRun run, List<WallRun> runs,
            List<RoomPropPlacement> placed)
        {
            var count = 0;

            for (var i = 0; i < placed.Count; i++)
            {
                var module = ModuleOf(catalog, placed[i]);
                if (!module.IsValid)
                    continue;

                if (IsOnWall(FootprintOf(placed[i], module), run, runs))
                    count++;
            }

            return count;
        }

        /// <summary>Fits one module from a preferred group into a stretch, if any of its names will go.</summary>
        private static bool TryFitPreferred(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in RoomPlacementRequest.PreferredGroup group,
            in WallRun run,
            float from,
            float to,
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
                if (group.Matches(catalog[i]))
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

                if (span <= 0f || span > to - from + FitSlack)
                    continue;

                // ALONG THE STRETCH, in module-width steps, so the piece is offered every position it could take
                // rather than only the first. Placing at the interval's low end and giving up if that spot fails
                // is how a room with 5.40 m of free wall declined a 0.34 m tallboy: measured, the only position
                // ever tried was the one the window was standing in. A stretch is free space, not a parking space.
                var last = to - span;
                for (var at = from; at <= last + FitSlack; at += SpanStep)
                {
                    if (module.WallBacked &&
                        OverlapsWindow(run, at, at + span, request.Windows, request.WindowBand))
                        continue;

                    var candidate = BuildPlacement(request, module, module.Role, run,
                        at - SeatedRunMin(module, run));

                    if (ClashesWithAny(request, FootprintOf(candidate, module), placed, catalog))
                        continue;

                    placement = candidate;
                    width = span;
                    return true;
                }
            }

            return false;
        }

        /// <summary>How far along a stretch each candidate position is tried, in metres.</summary>
        private const float SpanStep = 0.10f;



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

            // AND THE OPENING'S OWN NARROW STRIP, which is how a doorway in a PERPENDICULAR wall reaches this run.
            // Subtracting it here is what makes the guard a redirect rather than a refusal: the stretches that
            // remain are the ones the caller is offered, and the fill simply seats the piece further along.
            if (TryGetDoorFrontInterval(run, request.Doorways, request.DoorFrontClearance,
                    out var frontFrom, out var frontTo))
                free = Subtract(free, frontFrom, frontTo);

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
        ///     <para>
        ///     THE FREE RUN IS NOT ENOUGH ON ITS OWN, and this is the check that proves it. Subtracting a wall's
        ///     free stretches keeps a row from overlapping itself ALONG that wall, but two walls MEET AT A CORNER:
        ///     a 1.9 x 2.3 m bed against the far wall reaches most of the way down the room, and a chest placed
        ///     against the perpendicular wall at that end lands inside it.
        ///     </para>
        ///     <para>
        ///     IT IS ALSO WHERE THE FIXTURE CLEARANCES LIVE, so every phase gets them without having to remember:
        ///     a piece standing in the space a person needs in front of a toilet is a clash whether it is a
        ///     required fixture, an accessory or filler.
        ///     </para>
        /// </remarks>
        private static bool ClashesWithAny(
            in RoomPlacementRequest request, in Rect candidate, List<RoomPropPlacement> placed,
            IReadOnlyList<RoomPropModule> catalog)
        {
            // A DOORWAY IS NOT A STRETCH OF ONE WALL, it is a square of floor. Every phase already subtracts the
            // doorway from the run it sits in, which is one-dimensional and belongs to that wall alone — so the
            // corner beside a door, on the wall that MEETS it, was never covered. Measured on the 4x3's bedroom:
            // twelve of eighty-four props stood in a doorway's band, and the one the user could see was a wardrobe
            // at exactly that corner. See `BlocksDoorway`.
            if (BlocksDoorway(candidate, request.Doorways, request.DoorFrontClearance))
                return true;

            for (var i = 0; i < placed.Count; i++)
            {
                var module = ModuleOf(catalog, placed[i]);
                if (!module.IsValid)
                    continue;

                if (SharedArea(candidate, FootprintOf(placed[i], module)) > ClashTolerance)
                    return true;
            }

            return StandsInFrontOfFixture(candidate, placed, catalog);
        }

        /// <summary>
        ///     How far in front of a sanitary fixture nothing else may stand, in metres.
        /// </summary>
        /// <remarks>
        ///     A TOILET IS USED BY STANDING IN FRONT OF IT, so the floor immediately ahead of one is not spare
        ///     capacity — a cabinet there takes the fixture out of use while looking perfectly tidy. The user asked
        ///     for this in exactly these terms: props must not place within 1 m of the front of a toilet.
        /// </remarks>
        private const float FixtureFrontClearance = 1.0f;

        /// <summary>True when a candidate stands in the floor space a placed fixture needs in front of it.</summary>
        /// <remarks>
        ///     WALL CLUTTER IS EXEMPT. A towel rail or a tissue holder is mounted above the floor and a person
        ///     walks under it; only something that occupies the floor can take the fixture out of use. Without the
        ///     exemption the room's own accessories fought the clearance they were meant to sit beside.
        /// </remarks>
        private static bool StandsInFrontOfFixture(
            in Rect candidate, List<RoomPropPlacement> placed, IReadOnlyList<RoomPropModule> catalog)
        {
            for (var i = 0; i < placed.Count; i++)
            {
                var module = ModuleOf(catalog, placed[i]);
                if (!module.IsValid || module.Role != RoomPropRole.Sanitary)
                    continue;

                if (SharedArea(candidate, FrontZone(placed[i], module)) > ClashTolerance)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     The rectangle a fixture needs kept clear ahead of it, in room-local XZ.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE DIRECTION IS THE WALL'S INWARD NORMAL, NOT THE PROP'S LOCAL +Z. A prop faces the room along its own
        ///     +Z only when its front IS its +Z; a front-at-minus-Z prop is turned a further 180 degrees to bring its
        ///     front round, which leaves its local +Z pointing AT THE WALL. Reading the yaw directly therefore pushed
        ///     the keep-clear zone INTO THE PLASTER, where nothing can ever be rejected by it — measured: a bath tub
        ///     0.00-0.09 m from the space in front of a toilet on 10 of 24 bathrooms, which is the very thing this
        ///     rule exists to prevent.
        ///     </para>
        ///     <para>
        ///     It went unnoticed because it was written while every toilet carried flag 0, where the two directions
        ///     agree. Undoing the 180 that <see cref="RoomPropModule.FacingYaw" /> folded in is what recovers the
        ///     wall's own normal, and that is the direction a person stands in whatever the flag says.
        ///     </para>
        /// </remarks>
        private static Rect FrontZone(in RoomPropPlacement placement, in RoomPropModule module)
        {
            var rect = FootprintOf(placement, module);

            var wallYaw = (module.FrontIsNegativeZ ? placement.Yaw - 180f : placement.Yaw) * Mathf.Deg2Rad;
            var pushX = Mathf.Sin(wallYaw) * FixtureFrontClearance;
            var pushZ = Mathf.Cos(wallYaw) * FixtureFrontClearance;

            return Rect.MinMaxRect(
                Mathf.Min(rect.xMin, rect.xMin + pushX),
                Mathf.Min(rect.yMin, rect.yMin + pushZ),
                Mathf.Max(rect.xMax, rect.xMax + pushX),
                Mathf.Max(rect.yMax, rect.yMax + pushZ));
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

                // A NAMED PIECE THE ROOM ALREADY HAS IS NOT DRAWN AGAIN, so the fill spends its slots on the
                // furniture no group asked for rather than on a second copy of one that did.
                if (AlreadyNamedAndSeated(request, catalog, placed, module))
                    continue;

                // AND THE BEDSIDE PIECE BELONGS TO THE BED, not to the room's filler. It is a storage piece by
                // role, so the fill is entitled to it and did take it — measured `bedside=3` in a bedroom whose
                // pair was two pieces, which makes "one or two bedside tables" untrue and reads as a third cabinet
                // beside the bed. The pair is placed by AddBedside against the bed itself; the fill has the rest of
                // the room to spend its budget on.
                if (request.HasBedside &&
                    module.Prefab.StartsWith(request.BedsidePrefix, System.StringComparison.Ordinal))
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

                if (ClashesWithAny(request, FootprintOf(candidate, module), placed, catalog))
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
