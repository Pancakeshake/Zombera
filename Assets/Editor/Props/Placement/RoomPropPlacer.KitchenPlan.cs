#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The FITTED-RUN planner: turns a palette and a room into one continuous kitchen run, plus whatever
    ///     stands clear of it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THIS IS THE PIECE THE PLACER DID NOT HAVE, and the reason a kitchen came out as four unrelated props.
    ///     <see cref="RoomPropPlacer.TryPack"/> gives every required role a wall of its own and spaces the roles
    ///     apart — which is exactly right for a bathroom and exactly wrong for a kitchen, where the counter,
    ///     the sink, the hob and the oven are ONE object. Measured before this existed: a 11.8 x 5.9 m kitchen
    ///     dressed with 4 props, one per role, scattered.
    ///     </para>
    ///     <para>
    ///     THE RUN IS MEASURED IN PITCH, NOT IN WIDTH, and that is the trap this file exists to avoid. A
    ///     socket-chained run advances each piece by its width MINUS the joint overlap, because the run-axis
    ///     sockets sit 5 mm inside each face and mating them interpenetrates by 10 mm. Measured:
    ///     <c>artifacts/kitchen-socket-test.txt</c> reports RUN 0 as 4 cabinets over 1.643 m, and
    ///     <c>0.4207 + 3 x 0.4107 = 1.684</c> against a 0.4207 cabinet's 1.6828. A planner that summed widths
    ///     would lay the run out 10 mm per joint too long and the last cabinet would hang off the wall.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>One piece in a planned run, positioned by the cursor that leads it.</summary>
        /// <remarks>
        ///     <see cref="Cursor"/> is in the same room-local run-axis coordinates
        ///     <see cref="FillRun"/> and <see cref="PlannedCorner"/> use, so a caller can hand it straight to the
        ///     socket seating without re-deriving a frame.
        /// </remarks>
        public readonly struct KitchenRunPiece
        {
            /// <summary>Index into the palette's module list.</summary>
            public readonly int ModuleIndex;

            /// <summary>The role this piece fills, so a caller can report coverage.</summary>
            public readonly RoomPropRole Role;

            /// <summary>Measured extent along the wall, from the palette.</summary>
            public readonly float Pitch;

            /// <summary>Cursor that leads this piece: where its low edge lands.</summary>
            public readonly float Cursor;

            /// <summary>True when this piece is the tall appliance the run must end against.</summary>
            public readonly bool IsTall;

            internal KitchenRunPiece(int moduleIndex, RoomPropRole role, float pitch, float cursor, bool isTall)
            {
                ModuleIndex = moduleIndex;
                Role = role;
                Pitch = pitch;
                Cursor = cursor;
                IsTall = isTall;
            }
        }

        /// <summary>A complete kitchen: the run, and the pieces that stand clear of it.</summary>
        public readonly struct KitchenRunPlan
        {
            /// <summary>Wall the run is built on, or -1 when there is no run.</summary>
            public readonly int WallId;

            /// <summary>Rotation that faces every run piece into the room.</summary>
            public readonly float WallYaw;

            /// <summary>Room-local coordinate of the wall face the run backs onto.</summary>
            public readonly float WallCoord;

            /// <summary>The run, in build order from its low end.</summary>
            public readonly List<KitchenRunPiece> Pieces;

            /// <summary>Free-standing modules: an island, or storage on another wall.</summary>
            public readonly List<int> Freestanding;

            /// <summary>Wall the freestanding storage is seated on, or -1.</summary>
            public readonly int StorageWallId;

            /// <summary>Where the run starts along its wall, including the corner unit's square.</summary>
            public readonly float RunFrom;

            /// <summary>Where the run ends along its wall.</summary>
            public readonly float RunTo;

            /// <summary>Wall left clear between the corner unit and the first piece; a filler's job.</summary>
            public readonly float StartGap;

            /// <summary>True when an island was planned.</summary>
            public readonly bool HasIsland;

            /// <summary>Why an island was not planned, when one was not. Null when it was, or when none was asked for.</summary>
            public readonly string IslandReason;

            /// <summary>What the planner did and why, for the caller to log.</summary>
            public readonly string Note;

            /// <summary>
            ///     The door-style family the run is built from, or null when the palette declares none.
            /// </summary>
            /// <remarks>
            ///     ONE STYLE PER KITCHEN, AND THE WALL UNITS HAVE TO USE IT TOO. The families are otherwise
            ///     identical — every one measures 0.4207 of run and 0.6001 of depth — so mixing them is not a
            ///     geometry error and no clearance check can see it. It is a finish error: measured, a run built
            ///     from family A with wall cupboards cycling A, B, C, D is four door styles in one room, which
            ///     reads as a showroom rather than a kitchen. The caller filters its uppers by this.
            /// </remarks>
            public readonly string Family;

            public bool Ok => Pieces != null && Pieces.Count > 0;

            internal KitchenRunPlan(int wallId, float wallYaw, float wallCoord, List<KitchenRunPiece> pieces,
                List<int> freestanding, int storageWallId, float runFrom, float runTo, float startGap,
                bool hasIsland, string islandReason, string note, string family = null)
            {
                WallId = wallId;
                WallYaw = wallYaw;
                WallCoord = wallCoord;
                Pieces = pieces;
                Freestanding = freestanding;
                StorageWallId = storageWallId;
                RunFrom = runFrom;
                RunTo = runTo;
                StartGap = startGap;
                HasIsland = hasIsland;
                IslandReason = islandReason;
                Note = note;
                Family = family;
            }
        }

        /// <summary>Roles that form the fitted run, in the order a joiner builds them.</summary>
        /// <remarks>
        ///     COUNTER BEFORE APPLIANCE, because the worktop is the thing the run is made of and an appliance is
        ///     dropped into it. Storage is NOT here: a fridge or a tall cupboard stands at the END of a run or on
        ///     another wall, and putting one mid-run would break the worktop in two.
        /// </remarks>
        private static readonly RoomPropRole[] RunRoles = { RoomPropRole.Counter, RoomPropRole.Appliance };

        /// <summary>Salt for choosing between walls that hold the same amount of kitchen.</summary>
        private const int WallChoiceSalt = 8123;

        /// <summary>One wall's laid run, kept whole so the choice between equals can happen after the fact.</summary>
        private readonly struct WallCandidate
        {
            /// <summary>Index into the wall runs — what <c>runs[...]</c> and the storage pass use.</summary>
            internal readonly int Index;

            /// <summary>The wall's own id, which is what the plan reports.</summary>
            internal readonly int Id;

            internal readonly List<KitchenRunPiece> Pieces;
            internal readonly float From;
            internal readonly float To;
            internal readonly float Gap;

            internal WallCandidate(int index, int id, List<KitchenRunPiece> pieces, float from, float to, float gap)
            {
                Index = index;
                Id = id;
                Pieces = pieces;
                From = from;
                To = to;
                Gap = gap;
            }
        }

        /// <summary>
        ///     Plans one fitted run, its storage, and an island when the room has space for one.
        /// </summary>
        /// <param name="request">The room, in room-local space.</param>
        /// <param name="catalog">Every module the palette offers.</param>
        /// <param name="jointOverlap">
        ///     Run-axis length two chained pieces share at a joint. NEGATIVE for this pack — see the file note.
        /// </param>
        /// <param name="runDepth">Depth of the run, for the island's aisle arithmetic.</param>
        /// <param name="islandModuleIndex">Module to stand in the middle of the room, or -1 for none.</param>
        public static KitchenRunPlan TryPlanFittedKitchen(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog, float jointOverlap,
            float runDepth, int islandModuleIndex)
        {
            var empty = new List<KitchenRunPiece>(0);
            var free = new List<int>(2);

            if (catalog == null || catalog.Count == 0)
                return new KitchenRunPlan(-1, 0f, 0f, empty, free, -1, 0f, 0f, 0f, false, null,
                    "no modules in the palette");

            var runs = BuildWallRuns(request);

            // ONE STYLE FOR THE WHOLE RUN, DRAWN FROM THE SEED. The 70 counter modules are seven families of
            // identical geometry that differ only in door finish, so the family IS the kitchen's colour.
            var family = PickCounterFamily(catalog, request.Seed, FamilySalt);

            // ── EVERY WALL THAT TAKES A RUN, THEN ONE OF THE BEST ────────────────────────────────────────────
            // A TIE USED TO GO TO THE FIRST WALL, ALWAYS. `pieces.Count <= bestCount` kept whichever wall came
            // first in id order whenever two held the same amount of kitchen — and on a room whose remaining
            // walls are mostly archways and doorways, ties are the common case rather than the exception. That
            // is the whole of "it always places in this same corner": the count was choosing the SET of walls
            // worth using and the order was silently choosing the winner. The count still decides which walls
            // are equal; the SEED decides among equals, so one seed can put the run on the other arm.
            var candidates = new List<WallCandidate>(4);

            for (var w = 0; w < runs.Count; w++)
            {
                if (IsWallReserved(request.BlockedWalls, runs[w].Id))
                    continue;

                if (!TryLayRun(request, runs[w], catalog, family, jointOverlap, out var pieces, out var from,
                        out var to, out var gap))
                    continue;

                candidates.Add(new WallCandidate(w, runs[w].Id, pieces, from, to, gap));
            }

            if (candidates.Count == 0)
                return new KitchenRunPlan(-1, 0f, 0f, empty, free, -1, 0f, 0f, 0f, false, null,
                    $"no wall takes a run: {runs.Count} wall(s), {request.BlockedWalls} reserved by doorways");

            var most = 0;
            for (var i = 0; i < candidates.Count; i++)
                most = Mathf.Max(most, candidates[i].Pieces.Count);

            var tied = new List<WallCandidate>(4);
            for (var i = 0; i < candidates.Count; i++)
                if (candidates[i].Pieces.Count == most)
                    tied.Add(candidates[i]);

            var pick = tied[PickIndex(request.Seed, WallChoiceSalt, tied.Count)];

            var best = pick.Index;
            var bestPieces = pick.Pieces;
            var bestFrom = pick.From;
            var bestTo = pick.To;
            var bestGap = pick.Gap;
            var bestId = pick.Id;

            var wall = runs[best];

            // ── STORAGE GOES WHERE IT FITS ───────────────────────────────────────────────────────────────────
            // NO SEPARATE FRIDGE. A fridge is one of the MANDATORY run pieces, so adding the storage role again
            // here puts a second one on the next wall — measured: a run of 8 base units plus a free-standing
            // refrigerator, in a room that already had one in the run. Storage is only the pieces the run could
            // not take, and the run has already taken what it requires.
            var storageWall = -1;
            var storageLength = 0f;

            for (var w = 0; w < runs.Count; w++)
            {
                if (runs[w].Id == bestId || IsWallReserved(request.BlockedWalls, runs[w].Id))
                    continue;

                if (runs[w].Length < MinRunLength || runs[w].Length <= storageLength)
                    continue;

                storageWall = runs[w].Id;
                storageLength = runs[w].Length;
            }

            // ── AN ISLAND ONLY WHEN THE ROOM CAN BE WALKED ROUND IT ──────────────────────────────────────────
            var hasIsland = false;
            string islandReason = null;

            if (islandModuleIndex < 0 || islandModuleIndex >= catalog.Count)
            {
                islandReason = "the palette offers no island module";
            }
            else
            {
                var islandDepth = catalog[islandModuleIndex].MaxDepth - catalog[islandModuleIndex].MinDepth;
                if (CanTakeIsland(request.Interior, runDepth, islandDepth))
                {
                    free.Add(islandModuleIndex);
                    hasIsland = true;
                }
                else
                {
                    islandReason = $"room is {Mathf.Min(request.Interior.width, request.Interior.height):F2} m " +
                                   $"across, needs {runDepth + 2f * DefaultMinAisle + islandDepth:F2} m for a " +
                                   $"{runDepth:F2} run, two {DefaultMinAisle:F2} aisles and a {islandDepth:F2} island";
                }
            }

            var note = $"run on wall {best}: {bestPieces.Count} piece(s) over " +
                       $"{bestTo - bestFrom:F3} m (wall {wall.Length:F3} m), style {family ?? "mixed"}";

            return new KitchenRunPlan(best, wall.Yaw, wall.WallCoord, bestPieces, free, storageWall,
                bestFrom, bestTo, bestGap, hasIsland, islandReason, note, family);
        }

        /// <summary>
        ///     Lays a run on one wall, starting past the corner unit's square when that corner can take one.
        /// </summary>
        /// <remarks>
        ///     THE CORNER UNIT IS THE REASON THE RUN DOES NOT START AT THE CORNER. A corner cabinet occupies a
        ///     0.78 m square in the corner on BOTH walls, so the run beside it begins at the end of that square —
        ///     and when the corner cannot be seated (a doorway in it, or no rotation that faces its notch into the
        ///     room) the run starts at the corner itself instead.
        /// </remarks>
        private static bool TryLayRun(
            in RoomPlacementRequest request, in WallRun run, IReadOnlyList<RoomPropModule> catalog,
            string family, float jointOverlap, out List<KitchenRunPiece> pieces, out float from, out float to,
            out float startGap)
        {
            pieces = new List<KitchenRunPiece>(12);
            from = run.RunStart;
            to = run.RunEnd;
            startGap = 0f;

            if (!TryGetFreeInterval(run, request.Doorways, request.DoorBand, request.DoorFrontClearance,
                    out var freeFrom, out var freeTo))
                return false;

            if (freeTo - freeFrom < MinRunLength)
                return false;

            // Where the run may begin. A fitted corner touching this wall extends the run outward by the corner
            // square — at whichever END the corner is, because the square sits in the corner, not at the middle.
            var begin = freeFrom;
            if (TryGetCornerOnWall(request, run.Id, out var cornerAtRunStart))
            {
                begin = cornerAtRunStart
                    ? freeFrom + DefaultCornerSpan
                    : freeFrom;
            }

            if (freeTo - begin < MinRunLength)
                return false;

            // ── THE ESSENTIALS GO IN FIRST, THEN CUPBOARDS FILL WHAT IS LEFT ─────────────────────────────────
            //
            // A KITCHEN WITHOUT A SINK, A FRIDGE AND AN OVEN IS NOT A KITCHEN. The first version filled the wall
            // with counters and then spent whatever budget remained on appliances, so on a short run the
            // essentials were simply the pieces that did not fit — a kitchen that looked dressed and could not
            // wash up or cook. The order is therefore inverted: the mandatory pieces take their space FIRST and
            // the cupboards fill the remainder, so a run too short for the essentials produces NOTHING and says
            // why, rather than a plausible row of empty cabinets.
            var counters = CollectIndices(catalog, RoomPropRole.Counter, family);

            // THE MIXTURE WITHIN THE FINISH, dealt from the seed. Every plain base unit in a family measures the
            // same 0.4207 of run, so the order changes which drawers and doors appear where and nothing about fit.
            ShuffleFromSeed(counters, request.Seed, CupboardSalt);

            var order = new List<int>(16);
            var cursor = begin;
            var budget = freeTo - begin;
            var used = 0f;

            // One of each MANDATORY piece: a sink cabinet, an oven and a fridge — DRAWN FROM THE SEED.
            //
            // THE FRIDGE IS NOT AN APPLIANCE IN THIS PALETTE — it is filed as Storage, so a required set built only
            // from the Appliance role silently has no refrigeration in it.
            //
            // HOW MUCH BIGGER THAN THE NARROWEST THESE MAY BE. The essentials are laid first and the run is refused
            // if they do not fit, so a draw that ignored the budget would turn a short wall into an empty room. The
            // slack is what the wall has left over the smallest possible set, handed to each draw in turn and
            // reduced by what the previous one used; a tight wall simply keeps the narrow pieces.
            var smallSink = SmallestOfKind(catalog, RoomPropRole.Counter, "sink", family);
            var smallOven = SmallestOfKind(catalog, RoomPropRole.Appliance, "oven");
            var smallFridge = SmallestOfKind(catalog, RoomPropRole.Storage, "fridge");

            var slack = budget - EssentialSpan(catalog, smallSink, smallOven, smallFridge, jointOverlap);

            var oven = DrawVariant(catalog, VariantsOfKind(catalog, "oven", null, true), request.Seed, OvenSalt,
                slack);
            slack -= Widened(catalog, smallOven, oven);

            var fridge = DrawVariant(catalog, VariantsOfKind(catalog, "fridge", null, true), request.Seed,
                FridgeSalt, slack);

            var mandatory = new List<int>(3);

            // The sink cabinet stands in for plumbing. Only one, however many the palette offers — seven sink
            // cabinets in a row is a showroom, not a kitchen — and it is the one piece whose FINISH has to match the
            // run, because it is a cabinet rather than an appliance.
            if (smallSink >= 0)
                mandatory.Add(smallSink);
            if (oven >= 0)
                mandatory.Add(oven);
            if (fridge >= 0)
                mandatory.Add(fridge);

            foreach (var index in mandatory)
            {
                var pitch = catalog[index].AxisFootprint;
                if (pitch <= 0f)
                    continue;

                used += used > 0f ? pitch + jointOverlap : pitch;
                if (used > budget)
                    return false;

                order.Add(index);
                pieces.Add(new KitchenRunPiece(index, catalog[index].Role, pitch, cursor, false));
                cursor += pitch + jointOverlap;
            }

            // Anything the palette requires that is still missing means this run cannot be a kitchen.
            if (!AllRequiredApplianceKindsPresent(mandatory, catalog))
                return false;

            // Then the cupboards, including the extras the run has room for. THE FAMILY'S UNITS REPEAT: a run
            // 5.9 m long needs fourteen cabinets and the A family offers five, so cycling them is what fills the
            // wall — a real kitchen has three identical 400 mm units in a row and nobody reads that as a mistake.
            // The cap exists so a long wall cannot produce an absurd count.
            var repeats = 0;
            for (var i = 0; repeats < MaxRunPieces && i < counters.Count * MaxCupboardRepeats; i++)
            {
                var index = counters[i % counters.Count];
                if (index == smallSink)
                    continue;

                var pitch = catalog[index].AxisFootprint;
                if (pitch <= 0f)
                    continue;

                used += pitch + jointOverlap;
                if (used > budget)
                    break;

                order.Add(index);
                pieces.Add(new KitchenRunPiece(index, catalog[index].Role, pitch, cursor, false));
                cursor += pitch + jointOverlap;
                repeats++;
            }

            // A HOB NEEDS A CABINET UNDER IT. The hob is a cooktop placed onto a base unit's own socket, so the
            // run must CONTAIN a base unit carrying that socket or there is nowhere to cook. Measured: a run whose
            // planner had left the hob out entirely, and a hood hanging over a cabinet with nothing on it.
            EnsureHobCabinet(pieces, catalog, counters, cursor, jointOverlap);

            if (pieces.Count == 0)
                return false;

            from = begin;
            to = cursor - jointOverlap;
            startGap = begin - freeFrom;
            return true;
        }

        /// <summary>Most pieces a single run may hold, so a very long wall cannot produce an absurd kitchen.</summary>
        private const int MaxRunPieces = 40;

        /// <summary>How many times a family's cupboard list may be cycled to fill one wall.</summary>
        private const int MaxCupboardRepeats = 8;

        /// <summary>
        ///     Guarantees the run contains a base unit that a hob can be dropped onto.
        /// </summary>
        /// <remarks>
        ///     THE HOB IS NOT A RUN PIECE — it is a cooktop that seats on a cabinet's own <c>SnapSocket_Hob</c> —
        ///     so a run with no socket-bearing cabinet has nowhere to cook, however many cupboards it holds. The
        ///     test's base plan includes such a cabinet for exactly this reason; here it is added if the family's
        ///     list did not provide one.
        /// </remarks>
        private static void EnsureHobCabinet(List<KitchenRunPiece> pieces, IReadOnlyList<RoomPropModule> catalog,
            List<int> counters, float cursor, float jointOverlap)
        {
            // Already covered: a plain cupboard carries SnapSocket_Hob, so any straight will do.
            foreach (var piece in pieces)
                if (catalog[piece.ModuleIndex].Role == RoomPropRole.Counter)
                    return;

            if (counters.Count == 0)
                return;

            var index = counters[0];
            var pitch = catalog[index].AxisFootprint;
            if (pitch > 0f)
                pieces.Add(new KitchenRunPiece(index, catalog[index].Role, pitch, cursor, false));
        }

        /// <summary>
        ///     The smallest module of a role whose name declares a given appliance kind, or -1.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     SMALLEST, because a required piece has to be one the room can hold. Measured: requiring the largest
        ///     fridge made the planner refuse a 6 m wall outright, when the same wall comfortably holds the
        ///     smallest — the constraint is the room, not the palette's ordering.
        ///     </para>
        ///     <para>
        ///     THE FAMILY MATTERS FOR A SINK CABINET AND FOR NOTHING ELSE. A sink is a cabinet with a cutout, so it
        ///     comes in one door finish per family, and taking the smallest across all of them put a family-B sink in
        ///     a family-D run — the one piece of a kitchen whose finish is most obviously wrong beside its
        ///     neighbours. An oven or a fridge carries no family letter at all, so the filter is null for them and
        ///     the whole palette is a candidate.
        ///     </para>
        /// </remarks>
        private static int SmallestOfKind(IReadOnlyList<RoomPropModule> catalog, RoomPropRole role, string kind,
            string family = null)
        {
            var best = -1;

            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (module.Role != role || !module.IsValid || !module.StandsOnFloor)
                    continue;

                // A corner unit is 0.78 of run and belongs to a corner, not to a required-appliance slot.
                if (module.IsCornerUnit)
                    continue;

                if (ApplianceKind(module.Prefab) != kind)
                    continue;

                if (family != null && ModuleFamily(module.Prefab) != family)
                    continue;

                if (best < 0 || module.AxisFootprint < catalog[best].AxisFootprint)
                    best = i;
            }

            return best;
        }

        /// <summary>
        ///     True for the appliance kinds that STAND IN THE RUN — the pieces that occupy run axis and are chained.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A HOB IS NOT ONE OF THEM. It is a cooktop that drops ONTO a base unit through the cabinet's own
        ///     <c>SnapSocket_Hob</c>, and it carries no run sockets at all — so a planner that puts one in the
        ///     chain asks it to mate and gets "could not mate GasStove02". The tool places it on its cabinet
        ///     instead, which is what the working test does.
        ///     </para>
        ///     <para>
        ///     A MICROWAVE IS NOT ONE EITHER — it sits on a worktop or in a housing. What remains is the set that
        ///     genuinely occupies floor run: an oven, and a fridge.
        ///     </para>
        /// </remarks>
        private static bool StandsInRun(string kind) => kind == "oven" || kind == "fridge";

        /// <summary>True when the chosen pieces cover every appliance that must be in the run.</summary>
        private static bool AllRequiredApplianceKindsPresent(List<int> chosen, IReadOnlyList<RoomPropModule> catalog)
        {
            var oven = false;
            var fridge = false;
            var sink = false;

            foreach (var index in chosen)
            {
                var kind = ApplianceKind(catalog[index].Prefab);
                if (kind == "oven") oven = true;
                else if (kind == "fridge") fridge = true;
                else if (kind == "sink") sink = true;
            }

            return oven && fridge && sink;
        }

        /// <summary>
        ///     Whether a fitted corner touches this wall, and whether it is at the wall's RunStart end.
        /// </summary>
        /// <remarks>
        ///     ASKED RATHER THAN ASSUMED: <see cref="FindFittedCorners"/> already refuses a corner whose notch
        ///     cannot face into the room or whose span has a doorway through it, and that refusal has to travel —
        ///     a run that reserves 0.78 m for a corner unit that will never be placed leaves a hole in the run.
        /// </remarks>
        private static bool TryGetCornerOnWall(in RoomPlacementRequest request, int wallId, out bool atRunStart)
        {
            atRunStart = false;

            var corners = FindFittedCorners(request);
            foreach (var corner in corners)
            {
                if (corner.BackWallId != wallId && corner.OtherWallId != wallId)
                    continue;

                // BuildWallRuns lays every wall out from its low end, so the corner at the interior's low
                // coordinate on this axis is the one at RunStart.
                var wallRunsAlongX = wallId == 0 || wallId == 2;
                var cornerOnAxis = wallRunsAlongX ? corner.CornerPoint.x : corner.CornerPoint.y;
                var lowCoord = wallRunsAlongX ? request.Interior.xMin : request.Interior.yMin;
                atRunStart = Mathf.Abs(cornerOnAxis - lowCoord) < 1e-3f;
                return true;
            }

            return false;
        }

        /// <summary>
        ///     Every module index offering a role, in palette order — excluding wall-mounted units and corner
        ///     units from a floor run.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE TWO EXCLUSIONS ARE BOTH THINGS THE PACK PUTS UNDER A ROLE THAT DOES NOT DESCRIBE THEM.
        ///     Measured on the kitchen palette: 41 of 119 entries are WALL CUPBOARDS tagged with the same Counter
        ///     role as the base units, and 14 are CORNER units. A run that took the role at face value interleaved
        ///     wall cupboards on the floor among the base cabinets, and dropped 0.78 m corner carcasses into a
        ///     straight line where each one leaves a 0.36 m hole beside it.
        ///     </para>
        ///     <para>
        ///     A corner unit is placed by <see cref="PlannedCorner"/>, which knows which corner it belongs in —
        ///     exposing it to the run planner as well would place it twice, in two different ways.
        ///     </para>
        /// </remarks>
        private static List<int> CollectIndices(IReadOnlyList<RoomPropModule> catalog, RoomPropRole role,
            string family = null)
        {
            var found = new List<int>(8);
            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (module.Role != role || !module.IsValid || !module.StandsOnFloor)
                    continue;

                // A CORNER UNIT IS ONLY EXCLUDED FROM THE COUNTER RUN. A fridge with "Corner" in its name is
                // still a fridge, and the test asks the role first for that reason.
                if (role == RoomPropRole.Counter && module.IsCornerUnit)
                    continue;

                if (family != null && ModuleFamily(module.Prefab) != family)
                    continue;

                found.Add(i);
            }

            return found;
        }

        /// <summary>
        ///     The style family of a kitchen module, or null when its name carries none.
        /// </summary>
        /// <remarks>
        ///     THE LETTER IN <c>CabinetBase_A01</c> IS THE DOOR STYLE, not a size: every family measures 0.4207 of
        ///     run and 0.6001 of depth, so the letter is the only thing that distinguishes them. Read from the
        ///     name because that is where the pack puts it — there is no family field on the palette, and adding
        ///     one would have to be back-filled across all 70 cabinet entries by hand.
        /// </remarks>
        private static string ModuleFamily(string prefab)
        {
            if (string.IsNullOrEmpty(prefab))
                return null;

            var underscore = prefab.IndexOf('_');
            if (underscore < 0 || underscore + 1 >= prefab.Length)
                return null;

            var letter = prefab[underscore + 1];
            return char.IsLetter(letter) ? char.ToUpperInvariant(letter).ToString() : null;
        }

        /// <summary>
        ///     Every module declaring a given appliance kind, SMALLEST FIRST, optionally in one door-style family.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     SORTED AND TIE-BROKEN BY NAME so the same seed always draws the same piece. The pack offers SEVEN of
        ///     every appliance — <c>GasStove01..07</c>, <c>KitchenOven01..07</c>, <c>Refrigerator01..07</c>,
        ///     <c>KitchenExhaust01..07</c>, <c>Sink01..07</c> — and they are alternatives rather than a set: a
        ///     0.29 m hob and a 0.85 m hob are the same fixture at two sizes. Every kitchen used to get the same one
        ///     of each, because the only rule anywhere was "smallest wins".
        ///     </para>
        ///     <para>
        ///     THE KIND IS FILTERED, NOT THE ROLE, and the two are not the same thing here. A hood hangs on a wall
        ///     and a basin drops into a cutout, so neither stands on the floor and neither is filed under the role
        ///     its name suggests; the name is the only test that finds all five kinds. That is also why
        ///     <paramref name="standOnFloor"/> is an argument rather than an assumption.
        ///     </para>
        /// </remarks>
        private static List<int> VariantsOfKind(IReadOnlyList<RoomPropModule> catalog, string kind, string family,
            bool standOnFloor)
        {
            var found = new List<int>(8);
            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (!module.IsValid || module.IsCornerUnit || module.StandsOnFloor != standOnFloor)
                    continue;

                if (ApplianceKind(module.Prefab) != kind)
                    continue;

                if (family != null && ModuleFamily(module.Prefab) != family)
                    continue;

                found.Add(i);
            }

            found.Sort((a, b) =>
            {
                var byWidth = catalog[a].AxisFootprint.CompareTo(catalog[b].AxisFootprint);
                return byWidth != 0 ? byWidth : string.CompareOrdinal(catalog[a].Prefab, catalog[b].Prefab);
            });
            return found;
        }

        /// <summary>One variant of a kind, drawn from the seed, or -1 when the palette offers none.</summary>
        /// <param name="headroom">
        ///     How much wider than the smallest variant this piece may be, in metres. The draw cannot make a kitchen
        ///     unfittable: a room with slack for a wider fridge gets one, and a room without it gets the narrowest,
        ///     so variety is bought with space the room actually has rather than gambled against it.
        /// </param>
        /// <param name="maxWidth">An absolute cap, for a piece that has to fit something other than the run.</param>
        private static int DrawVariant(IReadOnlyList<RoomPropModule> catalog, List<int> variants, int seed,
            int salt, float headroom = float.MaxValue, float maxWidth = float.MaxValue)
        {
            if (variants == null || variants.Count == 0)
                return -1;

            if (variants.Count == 1)
                return variants[0];

            var smallest = catalog[variants[0]].AxisFootprint;
            var allowed = new List<int>(variants.Count);
            foreach (var index in variants)
            {
                var width = catalog[index].AxisFootprint;
                if (width - smallest <= headroom + Epsilon && width <= maxWidth + Epsilon)
                    allowed.Add(index);
            }

            // SLACK SO TIGHT THAT NOTHING BUT THE SMALLEST FITS is not a failure — it is a small kitchen.
            if (allowed.Count == 0)
                return variants[0];

            return allowed[PickIndex(seed, salt, allowed.Count)];
        }

        /// <summary>The hob to drop on a kitchen's joint, drawn from the seed, or -1.</summary>
        /// <param name="maxWidth">
        ///     The widest hob that can straddle the joint it is going on. A hob is wider than a cabinet and rests on
        ///     TWO of them, so anything past about two cabinet widths overhangs into nothing.
        /// </param>
        public static int PickHobVariant(IReadOnlyList<RoomPropModule> catalog, int seed, float maxWidth) =>
            DrawVariant(catalog, VariantsOfKind(catalog, "hob", null, true), seed, HobSalt, maxWidth: maxWidth);

        /// <summary>The extractor hood to hang over a kitchen's hob, drawn from the seed, or -1.</summary>
        /// <param name="maxWidth">
        ///     The widest canopy that fits the space it hangs in. A hood is centred on the hob's joint between two
        ///     cabinets, so a canopy much wider than the two of them runs into the cupboards either side.
        /// </param>
        public static int PickHoodVariant(IReadOnlyList<RoomPropModule> catalog, int seed, float maxWidth) =>
            DrawVariant(catalog, VariantsOfKind(catalog, "hood", null, false), seed, HoodSalt,
                maxWidth: maxWidth);

        /// <summary>The basin to drop into a kitchen's sink cutout, drawn from the seed, or -1.</summary>
        /// <param name="maxWidth">
        ///     The cutout's own width. A basin DROPS INTO the hole, so one wider than the cabinet it is going into
        ///     overhangs it — measured, a 0.94 m basin drawn for a 0.84 m sink cabinet stood 0.20 m outside the
        ///     room, hanging out through the plaster beside the run's first cabinet.
        /// </param>
        public static int PickBasinVariant(IReadOnlyList<RoomPropModule> catalog, int seed, float maxWidth) =>
            DrawVariant(catalog, VariantsOfKind(catalog, "sink", null, false), seed, BasinSalt,
                maxWidth: maxWidth);

        /// <summary>
        ///     How much wider the drawn module is than the narrowest of its kind, in metres — the slack it spent.
        /// </summary>
        private static float Widened(IReadOnlyList<RoomPropModule> catalog, int smallest, int drawn)
        {
            if (smallest < 0 || drawn < 0)
                return 0f;

            return Mathf.Max(0f, catalog[drawn].AxisFootprint - catalog[smallest].AxisFootprint);
        }

        /// <summary>The run the required appliances occupy, at the widths given, joints included.</summary>
        private static float EssentialSpan(IReadOnlyList<RoomPropModule> catalog, int sink, int oven, int fridge,
            float jointOverlap)
        {
            var total = 0f;
            var count = 0;

            if (sink >= 0) { total += catalog[sink].AxisFootprint; count++; }
            if (oven >= 0) { total += catalog[oven].AxisFootprint; count++; }
            if (fridge >= 0) { total += catalog[fridge].AxisFootprint; count++; }

            return count == 0 ? 0f : total + jointOverlap * (count - 1);
        }

        /// <summary>Reorders a family's cupboards from the seed, so a run's mixture differs between placements.</summary>
        /// <remarks>
        ///     THE FAMILY IS ONE FINISH; THE MIXTURE INSIDE IT IS VARIETY. Every plain base unit in a family measures
        ///     0.4207 of run, so the order changes nothing about fit — only which drawers, doors and open units appear
        ///     where. Laid in palette order, every kitchen of a given length had its drawers in the same place;
        ///     shuffled, a run is dealt a different sequence each time. Fisher-Yates from <see cref="Mix"/>, which is
        ///     this file's sanctioned seeded arithmetic and not a second random source.
        /// </remarks>
        private static void ShuffleFromSeed(List<int> indices, int seed, int salt)
        {
            if (indices == null)
                return;

            for (var i = indices.Count - 1; i > 0; i--)
            {
                var swap = PickIndex(seed, salt + i, i + 1);
                (indices[i], indices[swap]) = (indices[swap], indices[i]);
            }
        }

        /// <summary>Salts for each seeded choice, kept distinct so no two draws move together.</summary>
        /// <remarks>
        ///     DISTINCT AND ODD. <see cref="Mix"/> decorrelates a seed from a salt, but two choices sharing a salt
        ///     would share an answer — the same failure this file's own note records for <c>Seed + roleIndex</c>,
        ///     where neighbouring seeds moved two decisions together. Nothing here may reuse a value.
        /// </remarks>
        private const int FamilySalt = 1301;
        private const int CupboardSalt = 1303;
        private const int OvenSalt = 1307;
        private const int FridgeSalt = 1319;
        private const int BasinSalt = 1321;
        private const int HobSalt = 1327;
        private const int HoodSalt = 1361;

        /// <summary>The appliance kind a prefab name declares, or null when it declares none.</summary>
        /// <remarks>
        ///     <para>
        ///     THE NAME AFTER THE FAMILY PREFIX IS WHAT CARRIES THE KIND. These prefabs are <c>CabinetBase_A01</c>
        ///     and <c>CabinetBase_A_Sink</c>: everything before the underscore is the family and everything after
        ///     is the piece, so testing only the whole string would file a sink cabinet as plumbing-less — which is
        ///     how the required set once came out with no sink in it.
        ///     </para>
        ///     <para>
        ///     THE PIECE IS TESTED FIRST AND THE WHOLE NAME SECOND, and the fallback is what lets an appliance be
        ///     named with its kind in the FIRST word. <c>GasStove_059x033x013_Black</c> has its piece as
        ///     <c>059x033x013_Black</c>, which declares nothing; without the fallback, naming an appliance to say
        ///     what it is would be the thing that stopped it being recognised as one. Every name that resolved
        ///     before still resolves to the same answer, because the piece is still consulted first.
        ///     </para>
        ///     <para>
        ///     THE ORDER OF THESE TESTS IS THE REST OF THE FUNCTION. "MicrowaveOven" contains "oven", so an oven
        ///     test placed first would file every microwave as a second oven; the more specific name goes first.
        ///     "GasStove" is the hob — the thing a hood is centred over.
        ///     </para>
        /// </remarks>
        private static string ApplianceKind(string prefab)
        {
            if (string.IsNullOrEmpty(prefab))
                return null;

            var underscore = prefab.IndexOf('_');
            var piece = underscore >= 0 && underscore + 1 < prefab.Length
                ? prefab.Substring(underscore + 1)
                : prefab;

            return ApplianceKindIn(piece) ?? ApplianceKindIn(prefab);
        }

        /// <summary>
        ///     The appliance kind a string declares, or null.
        /// </summary>
        /// <remarks>
        ///     PUBLIC SO THERE IS ONLY ONE OF IT. The planner and the builder each had their own copy of this
        ///     test and they had already drifted — one accepted "hood" as a synonym for an extractor and the other
        ///     did not — so a piece could be planned as one kind and reported as another. The builder now calls
        ///     this rather than restating it.
        /// </remarks>
        public static string ApplianceKindIn(string text)
        {
            if (string.IsNullOrEmpty(text))
                return null;

            var n = text.ToLowerInvariant();

            if (n.Contains("microwave")) return "microwave";
            if (n.Contains("exhaust") || n.Contains("hood")) return "hood";
            if (n.Contains("oven")) return "oven";
            if (n.Contains("stove")) return "hob";
            if (n.Contains("fridge") || n.Contains("refrigerator")) return "fridge";
            if (n.Contains("sink")) return "sink";
            if (n.Contains("dishwasher")) return "dishwasher";
            return null;
        }

        /// <summary>
        ///     The counter family a kitchen is built from: one carrying a base run, a wall unit, a corner unit and a
        ///     sink cabinet, DRAWN FROM THE SEED among the largest such families.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE DOOR STYLE IS THE MOST VISIBLE THING ABOUT A KITCHEN and it used to be a constant. The seven
        ///     families here are otherwise identical — every plain base unit measures 0.4207 of run and 0.6001 of
        ///     depth — so they differ only in finish, and a fixed rule meant every kitchen in the game was style A.
        ///     </para>
        ///     <para>
        ///     A FAMILY HAS TO SUPPLY ALL FOUR THINGS OR THE KITCHEN MIXES FINISHES. Base units alone are not
        ///     enough: the wall cupboards draw from the same families, a cornered shape needs a corner cabinet in the
        ///     same door, and a sink cabinet comes in one finish per family. A family missing any of them would leave
        ///     the caller filtering part of the kitchen to nothing and falling back to whatever hangs.
        ///     </para>
        ///     <para>
        ///     ONLY THE LARGEST FAMILIES ARE CANDIDATES, which is what keeps a seed from changing whether a kitchen
        ///     is buildable. A family with three cabinets cannot dress a 5 m wall; the draw is over families that can,
        ///     so it changes how a room looks and never whether it fits.
        ///     </para>
        /// </remarks>
        private static string PickCounterFamily(IReadOnlyList<RoomPropModule> catalog, int seed, int salt)
        {
            var bases = new Dictionary<string, int>(8);
            var walls = new Dictionary<string, int>(8);
            var corners = new Dictionary<string, int>(2);
            var sinks = new Dictionary<string, int>(2);

            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (!module.IsValid)
                    continue;

                var family = ModuleFamily(module.Prefab);
                if (family == null)
                    continue;

                if (module.IsCornerUnit)
                {
                    if (!module.StandsOnFloor)
                        continue;

                    corners.TryGetValue(family, out var c);
                    corners[family] = c + 1;
                    continue;
                }

                if (!module.StandsOnFloor)
                {
                    walls.TryGetValue(family, out var w);
                    walls[family] = w + 1;
                    continue;
                }

                var table = ApplianceKind(module.Prefab) == "sink" ? sinks : bases;
                table.TryGetValue(family, out var n);
                table[family] = n + 1;
            }

            var mostBases = 0;
            foreach (var pair in bases)
                if (pair.Value > mostBases)
                    mostBases = pair.Value;

            var eligible = new List<string>(8);
            foreach (var pair in bases)
            {
                if (!walls.ContainsKey(pair.Key) || !corners.ContainsKey(pair.Key) || !sinks.ContainsKey(pair.Key))
                    continue;

                if (pair.Value < mostBases)
                    continue;

                eligible.Add(pair.Key);
            }

            if (eligible.Count == 0)
                return FallbackFamily(bases, walls);

            eligible.Sort(System.StringComparer.Ordinal);
            return eligible[PickIndex(seed, salt, eligible.Count)];
        }

        /// <summary>The largest family offering both a base run and a wall unit, when none offers all four.</summary>
        private static string FallbackFamily(Dictionary<string, int> bases, Dictionary<string, int> walls)
        {
            string best = null;
            var bestCount = 0;

            foreach (var pair in bases)
            {
                // No wall unit in this family means the uppers could not match it.
                if (!walls.ContainsKey(pair.Key))
                    continue;

                if (pair.Value > bestCount ||
                    (pair.Value == bestCount && best != null && string.CompareOrdinal(pair.Key, best) < 0))
                {
                    best = pair.Key;
                    bestCount = pair.Value;
                }
            }

            // A pack with no family carrying both still needs an answer: fall back to the largest base family.
            if (best != null)
                return best;

            foreach (var pair in bases)
                if (pair.Value > bestCount)
                {
                    best = pair.Key;
                    bestCount = pair.Value;
                }

            return best;
        }
    }
}
#endif
