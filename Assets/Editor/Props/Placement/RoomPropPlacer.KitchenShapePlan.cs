#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Turns a chosen <see cref="LayoutKind"/> into arms that can actually be built: which wall each arm
    ///     stands on, how much of it is filled, and which appliances stand where.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     SHAPE CHOICE AND SHAPE FEASIBILITY ARE SEPARATE QUESTIONS, and this file is the second one.
    ///     <see cref="PlanShapes"/> answers "does the geometry admit an L here" — wall length, doorways, corner
    ///     rotation. It cannot answer "can this L hold a sink, an oven and a fridge and still read as a kitchen",
    ///     because that depends on the PALETTE: how wide the appliances are, how many cupboards a family offers,
    ///     and which pieces a hob can stand on. So the shape is chosen first and then PROVEN here, and a shape
    ///     that fails to prove is skipped rather than built short.
    ///     </para>
    ///     <para>
    ///     THE ESSENTIALS ARE ASSIGNED BEFORE ANY CUPBOARD IS PLACED. This is the same inversion the single-wall
    ///     planner uses and for the same measured reason: fill the arms with cupboards first and the sink becomes
    ///     whatever did not fit. Across three arms the temptation is stronger, because each arm looks like it has
    ///     room right up until the appliance that will not go in it.
    ///     </para>
    ///     <para>
    ///     ARMS ARE FILLED TO A RANDOMISED FRACTION, which is a request rather than a derivation — a kitchen that
    ///     fills every wall it touches to the last millimetre is the one layout this generator can produce over
    ///     and over. The fraction is drawn from the seed, so it is reproducible, and it only ever SHORTENS an arm:
    ///     the interval the arm may occupy still comes from the door-free wall.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>One wall of a shaped kitchen, with the pieces that will stand on it.</summary>
        public readonly struct ShapedArmPlan
        {
            /// <summary>The wall this arm stands against.</summary>
            public readonly int WallId;

            /// <summary>The yaw a prop needs to face into the room from this wall.</summary>
            public readonly float WallYaw;

            /// <summary>Room-local coordinate of the wall face the arm backs onto.</summary>
            public readonly float WallCoord;

            /// <summary>Where the arm may begin, along the wall.</summary>
            public readonly float From;

            /// <summary>Where it may end.</summary>
            public readonly float To;

            /// <summary>True when this is the wall the corner unit's BACK stands on.</summary>
            public readonly bool IsBack;

            /// <summary>True when the corner end of this wall is its <c>RunStart</c>.</summary>
            public readonly bool CornerAtRunStart;

            /// <summary>The pieces, in the order they are chained OUTWARD FROM THE CORNER.</summary>
            public readonly List<KitchenRunPiece> Pieces;

            /// <summary>
            ///     How many of <see cref="Pieces"/> are the required appliances, which occupy the first slots because
            ///     they are laid before any cupboard.
            /// </summary>
            /// <remarks>
            ///     THE BUDGET TRIM NEEDS THIS, and only this. A sink, an oven and a fridge are what make the room a
            ///     kitchen, so a trim that took one of them to satisfy a prop count would trade the requirement for
            ///     the limit — a kitchen with a bare wall where the oven should be, and a count that looks fine.
            /// </remarks>
            public readonly int EssentialCount;

            internal ShapedArmPlan(int wallId, float wallYaw, float wallCoord, float from, float to, bool isBack,
                bool cornerAtRunStart, List<KitchenRunPiece> pieces, int essentialCount)
            {
                WallId = wallId;
                WallYaw = wallYaw;
                WallCoord = wallCoord;
                From = from;
                To = to;
                IsBack = isBack;
                CornerAtRunStart = cornerAtRunStart;
                Pieces = pieces;
                EssentialCount = essentialCount;
            }

            /// <summary>Run available to this arm, in metres.</summary>
            public float Length => Mathf.Max(0f, To - From);

            /// <summary>False for an arm with nothing on it, which is not an arm.</summary>
            public bool Ok => Pieces != null && Pieces.Count > 0;
        }

        /// <summary>A whole shaped kitchen, ready to build.</summary>
        public readonly struct ShapedKitchenPlan
        {
            /// <summary>Straight, L or U.</summary>
            public readonly LayoutKind Kind;

            /// <summary>The corner the shape turns on. Default for a straight run.</summary>
            public readonly PlannedCorner Corner;

            /// <summary>One entry per wall, the back wall first for a cornered shape.</summary>
            public readonly List<ShapedArmPlan> Arms;

            /// <summary>Base corner unit to stand in the corner, or -1 when the shape has no corner.</summary>
            public readonly int CornerModuleIndex;

            /// <summary>Wall corner unit to hang above it, or -1 when the palette offers none.</summary>
            public readonly int WallCornerModuleIndex;

            /// <summary>The door-style family every piece shares.</summary>
            public readonly string Family;

            /// <summary>An island, when the room can be walked round one.</summary>
            public readonly List<int> Freestanding;

            /// <summary>Wall the free-standing storage is seated on, or -1.</summary>
            public readonly int StorageWallId;

            /// <summary>Which arm the hob goes on — the one with the most worktop to straddle — or -1.</summary>
            public readonly int HobArmIndex;

            /// <summary>True when an island was planned.</summary>
            public readonly bool HasIsland;

            /// <summary>Why an island was not planned, when one was not.</summary>
            public readonly string IslandReason;

            /// <summary>What was planned and why, for the log.</summary>
            public readonly string Note;

            internal ShapedKitchenPlan(LayoutKind kind, in PlannedCorner corner, List<ShapedArmPlan> arms,
                int cornerModuleIndex, int wallCornerModuleIndex, string family, List<int> freestanding,
                int storageWallId, int hobArmIndex, string islandReason, string note)
            {
                Kind = kind;
                Corner = corner;
                Arms = arms;
                CornerModuleIndex = cornerModuleIndex;
                WallCornerModuleIndex = wallCornerModuleIndex;
                Family = family;
                Freestanding = freestanding;
                StorageWallId = storageWallId;
                HobArmIndex = hobArmIndex;
                HasIsland = freestanding != null && freestanding.Count > 0;
                IslandReason = islandReason;
                Note = note;
            }

            /// <summary>Total run across every arm, in metres.</summary>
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

            /// <summary>True when there is something to build.</summary>
            public bool Ok => Arms != null && Arms.Count > 0;

            /// <summary>The same plan with extra provenance appended to its note.</summary>
            /// <remarks>
            ///     THE PLAN CARRIES WHY IT IS NOT SOMETHING ELSE. A refusal logged to the console is gone the moment
            ///     the console scrolls, and it cannot be asserted against — which is exactly how a U that was
            ///     planned, tried, and refused for a measured reason read as "this room offers no U". Putting it in
            ///     the note means the artifact the caller already writes states it.
            /// </remarks>
            internal ShapedKitchenPlan WithNote(string extra) =>
                new ShapedKitchenPlan(Kind, Corner, Arms, CornerModuleIndex, WallCornerModuleIndex, Family,
                    Freestanding, StorageWallId, HobArmIndex, IslandReason, Note + extra);
        }

        /// <summary>
        ///     Plans a shaped kitchen, or a default plan when no shape in this room can hold the essentials.
        /// </summary>
        /// <remarks>
        ///     THE SEEDED SHAPE IS TRIED FIRST AND THE REST IN TURN. That keeps the promise that a seed reproduces
        ///     a layout — the draw is the same draw <see cref="ChooseShape"/> makes — while adding the guarantee
        ///     that a shape which cannot be filled is not returned half-built. A room whose first draw is a U it
        ///     cannot stock falls back to its L, and only then to the straight run, which is the last resort
        ///     because a single wall with one cabinet on it is still a kitchen.
        /// </remarks>
        public static ShapedKitchenPlan TryPlanShapedKitchen(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog, float jointOverlap,
            float runDepth, int islandModuleIndex, int salt)
        {
            if (catalog == null || catalog.Count == 0)
                return default;

            var family = PickCounterFamily(catalog, request.Seed, FamilySalt);
            var counters = CollectIndices(catalog, RoomPropRole.Counter, family);
            if (counters.Count == 0)
                return default;

            // THE MIXTURE WITHIN THE FINISH, dealt from the seed. Every plain base unit in a family measures the
            // same 0.4207 of run, so the order changes which drawers and doors appear where and nothing about fit.
            ShuffleFromSeed(counters, request.Seed, CupboardSalt);

            // THE PITCH IS THE CABINET'S, NOT THE FRIDGE'S: it is only used to decide whether an arm is worth
            // planning at all, and the exact widths are accumulated when the arm is laid.
            var pitch = SmallestPitch(catalog, counters);
            var shapes = PlanShapes(request, pitch, jointOverlap);
            if (shapes.Count == 0)
                return default;

            // THE APPLIANCES ARE DRAWN AFTER THE SHAPES, because how much variety a room can take is a fact about
            // its arms. The longest arm in the best shape is the most run the essentials could ever share; the
            // slack above the smallest possible set of the three is what the draws may spend.
            var headroom = Mathf.Max(0f,
                LongestArm(shapes) - SmallestEssentialSpan(catalog, family, jointOverlap));

            var essentials = PickEssentials(catalog, family, request.Seed, headroom);
            if (essentials.Count == 0)
                return default;

            var first = PickIndex(request.Seed, ShapeSalt + salt, shapes.Count);
            var refused = new List<string>(2);

            for (var k = 0; k < shapes.Count; k++)
            {
                var candidate = shapes[(first + k) % shapes.Count];
                if (TryLayShape(request, candidate, catalog, counters, essentials, family, jointOverlap,
                        runDepth, islandModuleIndex, salt, out var plan, out var refusal))
                    return refused.Count == 0
                        ? plan
                        : plan.WithNote(" | refused first: " + string.Join("; ", refused));

                // WHY A SHAPE WAS SKIPPED IS KEPT, in the plan that is returned rather than only in the console.
                // The fallback is silent by design — the room gets its next-best layout — and the reason travels in
                // the plan's note, which the builder writes into its artifact. A U is refused on every placement by
                // design now, so logging it per attempt would be console noise for a decision already taken.
                if (string.IsNullOrEmpty(refusal))
                    continue;

                refused.Add($"{candidate.Kind} — {refusal}");
            }

            if (refused.Count > 0)
                Debug.LogWarning($"[PropPlacement] no shape could be built from {shapes.Count} candidate(s): " +
                                 string.Join(" | ", refused));

            return default;
        }

        /// <summary>Builds one candidate shape, or returns false so the caller can try the next.</summary>
        private static bool TryLayShape(
            in RoomPlacementRequest request, in PlannedKitchen shape, IReadOnlyList<RoomPropModule> catalog,
            List<int> counters, List<int> essentials, string family, float jointOverlap, float runDepth,
            int islandModuleIndex, int salt, out ShapedKitchenPlan plan, out string refusal)
        {
            plan = default;
            refusal = null;
            var pitch = SmallestPitch(catalog, counters);

            // ── A U IS PLANNED BUT NOT YET BUILT, AND THE REASON IS THE ASSET PACK RATHER THAN THE ROOM ──────
            //
            // A U has TWO corners, so its middle arm spans between two corner units and must CLOSE on both. The
            // distance between those units is fixed by the room, and this pack offers exactly ONE base cabinet
            // width — measured across all seven families, every plain base unit is 0.4207 or 0.4182
            // (`artifacts/kitchen-cabinet-inventory.txt`). A run of n of them is 0.4107n + 0.01 long, so it lands
            // on an arbitrary wall by chance only: the 4x6 kitchen's middle arm is 4.339 m and ten cabinets fill
            // 4.117 of it, leaving a 222 mm hole against the far corner unit.
            //
            // THE THREE WAYS OUT ALL NEED A DECISION THAT IS NOT THIS PLANNER'S TO MAKE, which is why they are
            // recorded rather than picked: a scribe filler at the corner (standard joinery, and what the user
            // rejected once — though for a different reason, as a substitute for correct maths); a made-to-measure
            // end unit scaled to 232 mm of run (a real cupboard width, but it stretches a prefab); or a
            // deliberately open stretch. Returning the U anyway would ship a hole and call it a kitchen.
            if (shape.Kind == LayoutKind.U)
            {
                var mid = shape.Arms.Count > 1 ? shape.Arms[1].Length : 0f;
                var step = Mathf.Max(pitch, 0.01f) + jointOverlap;

                // THE LARGEST COUNT THAT FITS, NOT THE NEAREST. `filled(n) = n*pitch + (n-1)*jointOverlap`, so
                // `filled(n) <= mid` solves to `n <= (mid + jointOverlap) / (pitch + jointOverlap)` — with
                // jointOverlap NEGATIVE. Adding its magnitude instead gave the first count that overshoots, and
                // the 4.00 x 3.60 m room reported a residual of MINUS 12 mm: five cabinets in a 2.039 m gap.
                var closable = Mathf.Max(0f, Mathf.Floor((mid + jointOverlap) / step));
                var filled = closable > 0f ? closable * step - jointOverlap : 0f;

                refusal = $"a U's middle arm spans between two corner units and cannot close: " +
                          $"{mid:F3} m between them, {closable:F0} plain cabinet(s) fill {filled:F3} m, " +
                          $"leaving {mid - filled:F3} m open. This pack offers ONE base cabinet width " +
                          $"({pitch:F4} m), so a uniform run lands on the wall by chance only — closing it " +
                          $"needs a decision (scribe filler at the corner, a made-to-measure end unit, or a " +
                          $"composition chosen from the wider sink/oven/fridge to tune the total)";
                return false;
            }

            var buckets = DistributeEssentials(essentials, shape.Arms, catalog, jointOverlap);
            if (buckets == null)
            {
                refusal = $"{shape.Kind}: the appliances do not fit the arms — " +
                          $"{string.Join(" + ", Lengths(shape.Arms))} m against " +
                          $"{EssentialRunLength(pitch, jointOverlap):F3} m needed";
                return false;
            }

            var runs = BuildWallRuns(request.Interior);
            var sink = SmallestOfKind(catalog, RoomPropRole.Counter, "sink", family);
            var arms = new List<ShapedArmPlan>(shape.Arms.Count);
            var pieced = 0;

            for (var i = 0; i < shape.Arms.Count; i++)
            {
                var run = WallById(runs, shape.Arms[i].WallId);
                if (run.Id != shape.Arms[i].WallId)
                {
                    refusal = $"{shape.Kind}: wall {shape.Arms[i].WallId} is not one of this room's";
                    return false;
                }

                if (!TryLayArm(shape.Arms[i], run, shape.Corner.CornerPoint, catalog, counters, buckets[i], sink,
                        jointOverlap, ArmFillLimit(shape.Arms[i].Length, pitch, request.Seed, salt, i), out var arm))
                {
                    refusal = $"{shape.Kind}: arm {i} on wall {shape.Arms[i].WallId} cannot take its " +
                              $"{buckets[i].Count} assigned appliance(s) in {shape.Arms[i].Length:F3} m";
                    return false;
                }

                arms.Add(arm);
                pieced += arm.Pieces.Count;
            }

            // ── THE 40-PROP BUDGET, ENFORCED ON THE PLAN RATHER THAN DISCOVERED IN THE SCENE ──────────────
            //
            // A kitchen is judged against a budget of 40 props, and the count is roughly `2 * base + overhead`:
            // one wall cupboard per base piece, two corner units, a hob, a hood and a basin. Measured before this
            // existed, the 8.80 m kitchen on `Residential_1_Bedroom_3x5` came out at 42, 42 and 44 props across
            // three seeds — over budget on a plan that was otherwise correct, because nothing in the planner had
            // ever been told there was a limit.
            TrimToBudget(arms);

            // A SHAPE NEEDS A HOB, AND A HOB NEEDS TWO ADJACENT CABINETS. Without a joint there is nothing for the
            // cooktop to straddle, so the run would come out with a worktop and no way to cook on it.
            var hobArm = PickHobArm(arms);
            if (hobArm < 0)
            {
                refusal = $"{shape.Kind}: no arm holds two adjacent cabinets, so there is no joint for a hob";
                return false;
            }

            var corner = shape.NeedsCornerUnit ? ChooseCornerModule(catalog, true, family) : -1;
            if (shape.NeedsCornerUnit && corner < 0)
            {
                refusal = $"{shape.Kind}: the palette offers no base corner unit";
                return false;
            }

            var wallCorner = shape.NeedsCornerUnit ? ChooseCornerModule(catalog, false, family) : -1;

            var freestanding = new List<int>(2);
            var storageWall = -1;
            var islandReason = "the palette offers no island module";

            if (islandModuleIndex >= 0 && islandModuleIndex < catalog.Count)
            {
                var islandDepth = catalog[islandModuleIndex].MaxDepth - catalog[islandModuleIndex].MinDepth;
                if (CanTakeIsland(request.Interior, runDepth, islandDepth))
                {
                    freestanding.Add(islandModuleIndex);
                    islandReason = null;
                }
                else
                {
                    islandReason = $"room is {Mathf.Min(request.Interior.width, request.Interior.height):F2} m " +
                                   $"across, needs {runDepth + 2f * DefaultMinAisle + islandDepth:F2} m for a " +
                                   $"{runDepth:F2} run, two {DefaultMinAisle:F2} aisles and a {islandDepth:F2} island";
                }
            }

            // STORAGE ON ANOTHER WALL IS ONLY OFFERED TO A STRAIGHT RUN. A cornered shape has already claimed the
            // walls it turns onto, and this planner has no way to prove a fourth run would clear their arms.
            if (shape.Kind == LayoutKind.Straight)
                storageWall = PickStorageWall(request, runs, shape.Arms[0].WallId);

            var note = $"{shape.Kind} kitchen: {shape.Note}; built {arms.Count} arm(s) over " +
                       $"{TotalOf(arms):F2} m, {pieced} run piece(s), style {family ?? "mixed"}, " +
                       $"essentials {buckets[0].Count}";

            plan = new ShapedKitchenPlan(shape.Kind, shape.Corner, arms, corner, wallCorner, family, freestanding,
                storageWall, hobArm, islandReason, note);
            return true;
        }

        /// <summary>The most props a fitted kitchen may place, matching the budget it is judged against.</summary>
        public const int MaxKitchenProps = 40;

        /// <summary>
        ///     Props a shaped kitchen spends besides its base run and the wall cupboards over it: two corner units,
        ///     a hob, a hood and a basin.
        /// </summary>
        private const int ShapeOverhead = 5;

        /// <summary>
        ///     Drops cupboards from the arms until the whole kitchen fits the prop budget.
        /// </summary>
        /// <remarks>
        ///     THE LONGEST ARM SHEDS FIRST, so the trim is spread rather than taken out of one wall. Nothing that is
        ///     a REQUIRED APPLIANCE is ever removed — see <see cref="ShapedArmPlan.EssentialCount"/> — and no arm is
        ///     emptied, because an arm with nothing on it is not a kitchen wall and the builder refuses it.
        ///     When nothing can be taken without breaking either rule the trim stops, having done what it can: a
        ///     shape that cannot fit the budget is better reported by the builder than silently malformed here.
        /// </remarks>
        private static void TrimToBudget(List<ShapedArmPlan> arms)
        {
            // One wall cupboard per base piece, so the base run gets the budget's larger half.
            var cap = (MaxKitchenProps - ShapeOverhead) / 2;
            var total = 0;
            for (var i = 0; i < arms.Count; i++)
                total += arms[i].Pieces.Count;

            while (total > cap)
            {
                var pick = -1;
                var most = 0;
                for (var i = 0; i < arms.Count; i++)
                {
                    var floor = Mathf.Max(arms[i].EssentialCount, 1);
                    if (arms[i].Pieces.Count <= floor || arms[i].Pieces.Count <= most)
                        continue;

                    most = arms[i].Pieces.Count;
                    pick = i;
                }

                if (pick < 0)
                    return;

                arms[pick].Pieces.RemoveAt(arms[pick].Pieces.Count - 1);
                total--;
            }
        }

        /// <summary>The arms' lengths as formatted text, for a refusal that names its own numbers.</summary>
        private static List<string> Lengths(IReadOnlyList<PlannedArm> arms)
        {
            var text = new List<string>(arms.Count);
            for (var i = 0; i < arms.Count; i++)
                text.Add(arms[i].Length.ToString("F3"));

            return text;
        }

        /// <summary>Lays one arm: its essentials at the corner end, then cupboards out to a fraction of it.</summary>
        /// <remarks>
        ///     PACKED FROM THE CORNER END, which is the opposite of what a single wall wants. A lone run packs back
        ///     from the far corner so its leftover lands in the corner where a scribe strip hides it; an arm's
        ///     remainder lands at the far end of the arm, because the corner end is occupied by the corner unit and
        ///     cannot absorb anything. The essentials go first so the plumbing and the oven sit beside the corner,
        ///     which is where the services of a real kitchen are.
        /// </remarks>
        private static bool TryLayArm(
            in PlannedArm arm, in WallRun run, Vector2 cornerPoint, IReadOnlyList<RoomPropModule> catalog,
            List<int> counters, List<int> essentials, int sinkIndex, float jointOverlap, float fillLimit,
            out ShapedArmPlan plan)
        {
            plan = default;

            var capacity = arm.Length;
            if (capacity <= Epsilon || counters.Count == 0)
                return false;

            // WHICH END THE CORNER IS AT DECIDES WHICH WAY THE ARM GROWS, and it is measured from the corner's own
            // point rather than inferred from the wall index — the same distinction that cost two corners when it
            // was tabulated. `atStart` false means the arm fills BACK from `arm.To` toward `arm.From`.
            var atStart = CornerAtRunStart(run, cornerPoint);
            var pieces = new List<KitchenRunPiece>(16);
            var used = 0f;

            foreach (var index in essentials)
                if (!TryAdd(pieces, index, catalog, ref used, arm.From, arm.To, atStart, capacity, jointOverlap,
                        true))
                    return false;

            // One cupboard at the least, inside the arm's own capacity: an arm of bare appliances has no worktop to
            // work on and no joint for the hob, and would still be reported as a kitchen.
            if (pieces.Count == essentials.Count &&
                !TryAppendCupboard(pieces, counters, catalog, sinkIndex, ref used, arm.From, arm.To, atStart,
                    capacity, jointOverlap))
                return false;

            // AN ABSOLUTE LENGTH, NOT A FRACTION. It was written as `capacity * fillFraction` while the caller
            // passed metres, so the product always exceeded the arm and `Min` always returned the full capacity —
            // the randomisation was silently inert and six seeds in a row produced an identical run.
            var limit = Mathf.Min(capacity, fillLimit);

            for (var i = 0; i < counters.Count * MaxCupboardRepeats; i++)
            {
                var index = counters[i % counters.Count];
                if (index == sinkIndex)
                    continue;

                var before = used;
                if (!TryAdd(pieces, index, catalog, ref used, arm.From, arm.To, atStart, limit, jointOverlap,
                        false))
                {
                    used = before;
                    break;
                }
            }

            plan = new ShapedArmPlan(run.Id, run.Yaw, run.WallCoord, arm.From, arm.To, arm.IsBack, atStart,
                pieces, essentials.Count);
            return true;
        }

        /// <summary>Appends one piece if the arm still has room for it, and reports whether it did.</summary>
        /// <remarks>
        ///     THE CURSOR IS COMPUTED FROM THE CORNER OUTWARD, in the arm's own along-wall coordinates, so it means
        ///     the same thing at either end of the room. A piece added while <paramref name="atStart"/> is false
        ///     occupies <c>[To - used - pitch, To - used]</c>: the arm is filled from the far end back toward the
        ///     corner unit, which is the only way a run that grows in the negative direction can be laid out in a
        ///     frame whose coordinates increase the other way.
        /// </remarks>
        private static bool TryAdd(List<KitchenRunPiece> pieces, int index, IReadOnlyList<RoomPropModule> catalog,
            ref float used, float from, float to, bool atStart, float capacity, float jointOverlap, bool required)
        {
            var pitch = catalog[index].AxisFootprint;
            if (pitch <= 0f)
                return !required;

            var step = used > 0f ? pitch + jointOverlap : pitch;
            if (used + step > capacity + Epsilon)
                return !required;

            var lowEdge = atStart ? from + used : to - used - pitch;
            pieces.Add(new KitchenRunPiece(index, catalog[index].Role, pitch, lowEdge, false));
            used += step;
            return true;
        }

        /// <summary>Appends the family's first usable cupboard, if there is room for one.</summary>
        private static bool TryAppendCupboard(List<KitchenRunPiece> pieces, List<int> counters,
            IReadOnlyList<RoomPropModule> catalog, int sinkIndex, ref float used, float from, float to,
            bool atStart, float capacity, float jointOverlap)
        {
            foreach (var index in counters)
            {
                if (index == sinkIndex)
                    continue;

                var before = used;
                if (TryAdd(pieces, index, catalog, ref used, from, to, atStart, capacity, jointOverlap, false))
                    return true;

                used = before;
            }

            return false;
        }

        /// <summary>
        ///     Shares the required appliances out among the arms, or returns null when they do not fit.
        /// </summary>
        /// <remarks>
        ///     SPREADING IS THE POINT OF HAVING A SECOND ARM. Assigning everything to the longest arm and leaving the
        ///     others to cupboards would put an L's sink, oven and fridge in one line against one wall — which is
        ///     the straight run this shape exists to replace. The tie-break is by remaining length, and the length
        ///     test is what stops an appliance being assigned to a wall that cannot hold it.
        /// </remarks>
        private static List<List<int>> DistributeEssentials(List<int> essentials, IReadOnlyList<PlannedArm> arms,
            IReadOnlyList<RoomPropModule> catalog, float jointOverlap)
        {
            var buckets = new List<List<int>>(arms.Count);
            var used = new float[arms.Count];
            for (var i = 0; i < arms.Count; i++)
                buckets.Add(new List<int>(2));

            foreach (var index in essentials)
            {
                var pitch = catalog[index].AxisFootprint;
                if (pitch <= 0f)
                    continue;

                var pick = -1;
                var pickCount = int.MaxValue;
                var pickSlack = 0f;

                for (var a = 0; a < arms.Count; a++)
                {
                    var step = used[a] > 0f ? pitch + jointOverlap : pitch;
                    var slack = arms[a].Length - used[a] - step;
                    if (slack < -Epsilon)
                        continue;

                    var carrying = buckets[a].Count;
                    if (pick < 0 || carrying < pickCount || (carrying == pickCount && slack > pickSlack))
                    {
                        pick = a;
                        pickCount = carrying;
                        pickSlack = slack;
                    }
                }

                if (pick < 0)
                    return null;

                buckets[pick].Add(index);
                used[pick] += used[pick] > 0f ? pitch + jointOverlap : pitch;
            }

            return buckets;
        }

        /// <summary>The required appliances of a fitted kitchen: a sink cabinet, an oven and a fridge.</summary>
        /// <remarks>
        ///     <para>
        ///     THE FRIDGE IS NOT AN APPLIANCE IN THIS PALETTE — it is filed as Storage, so a required set built
        ///     from the Appliance role alone silently has no refrigeration in it.
        ///     </para>
        ///     <para>
        ///     EACH IS DRAWN FROM THE SEED AMONG THE SMALLER VARIANTS, where the room has slack for one. The pack
        ///     offers seven of every appliance and they are alternatives rather than a set — a 0.74 m fridge beside
        ///     a 0.93 m one — so a kitchen dressed from "smallest of each kind" was the same kitchen every time.
        ///     The slack is spent in turn and each draw is bounded by what is left, so a narrow wall keeps the
        ///     narrow pieces rather than being gambled against a wider one.
        ///     </para>
        ///     <para>
        ///     THE SINK CABINET IS THE ONE THAT HAS TO MATCH THE FINISH. It is a cabinet with a cutout, so it comes
        ///     in one door per family; an oven and a fridge carry no family letter and are drawn from the palette.
        ///     </para>
        /// </remarks>
        private static List<int> PickEssentials(IReadOnlyList<RoomPropModule> catalog, string family, int seed,
            float headroom)
        {
            var sink = SmallestOfKind(catalog, RoomPropRole.Counter, "sink", family);
            var smallOven = SmallestOfKind(catalog, RoomPropRole.Appliance, "oven");
            var smallFridge = SmallestOfKind(catalog, RoomPropRole.Storage, "fridge");

            var oven = DrawVariant(catalog, VariantsOfKind(catalog, "oven", null, true), seed, OvenSalt,
                headroom);
            headroom -= Widened(catalog, smallOven, oven);

            var fridge = DrawVariant(catalog, VariantsOfKind(catalog, "fridge", null, true), seed, FridgeSalt,
                headroom);

            var essentials = new List<int>(3);
            if (sink >= 0)
                essentials.Add(sink);
            if (oven >= 0)
                essentials.Add(oven);
            if (fridge >= 0)
                essentials.Add(fridge);

            return essentials;
        }

        /// <summary>The longest arm offered by any candidate shape, in metres.</summary>
        private static float LongestArm(List<PlannedKitchen> shapes)
        {
            var best = 0f;
            for (var i = 0; i < shapes.Count; i++)
                for (var a = 0; a < shapes[i].Arms.Count; a++)
                    best = Mathf.Max(best, shapes[i].Arms[a].Length);

            return best;
        }

        /// <summary>The run the three required appliances need at their narrowest, joints included.</summary>
        private static float SmallestEssentialSpan(IReadOnlyList<RoomPropModule> catalog, string family,
            float jointOverlap) =>
            EssentialSpan(catalog, SmallestOfKind(catalog, RoomPropRole.Counter, "sink", family),
                SmallestOfKind(catalog, RoomPropRole.Appliance, "oven"),
                SmallestOfKind(catalog, RoomPropRole.Storage, "fridge"), jointOverlap);

        /// <summary>Narrowest footprint among a set of modules, for a cheap "is this arm worth planning" test.</summary>
        private static float SmallestPitch(IReadOnlyList<RoomPropModule> catalog, List<int> indices)
        {
            var best = float.MaxValue;
            foreach (var index in indices)
            {
                var pitch = catalog[index].AxisFootprint;
                if (pitch > 0f && pitch < best)
                    best = pitch;
            }

            return best == float.MaxValue ? 0f : best;
        }

        /// <summary>The arm best able to carry a hob: the one with the most pieces, if any has two.</summary>
        private static int PickHobArm(List<ShapedArmPlan> arms)
        {
            var best = -1;
            var bestCount = 0;

            for (var i = 0; i < arms.Count; i++)
                if (arms[i].Pieces.Count > bestCount)
                {
                    bestCount = arms[i].Pieces.Count;
                    best = i;
                }

            return bestCount >= 2 ? best : -1;
        }

        /// <summary>
        ///     A corner unit of the stated layer and the kitchen's own door style, or -1.
        /// </summary>
        /// <remarks>
        ///     THE FAMILY MATTERS AS MUCH HERE AS ANYWHERE. A corner cabinet is the most visible piece in the room
        ///     and the pack offers seven finishes of it, so a corner in a different finish from the run beside it is
        ///     the one place a mixed kitchen cannot hide.
        /// </remarks>
        private static int ChooseCornerModule(IReadOnlyList<RoomPropModule> catalog, bool onFloor, string family)
        {
            var best = -1;
            var bestRank = -1;

            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (!module.IsValid || !module.IsCornerUnit || module.StandsOnFloor != onFloor)
                    continue;

                // Ranked: the kitchen's own family (2) beats any family (1), and within a rank the narrowest wins.
                var rank = family != null && ModuleFamily(module.Prefab) == family ? 2 : 1;
                if (rank > bestRank || (rank == bestRank && module.AxisFootprint < catalog[best].AxisFootprint))
                {
                    best = i;
                    bestRank = rank;
                }
            }

            return best;
        }

        /// <summary>The longest unreserved wall other than the run's own, or -1.</summary>
        private static int PickStorageWall(in RoomPlacementRequest request, List<WallRun> runs, int runWallId)
        {
            var best = -1;
            var bestLength = 0f;

            for (var i = 0; i < runs.Count; i++)
            {
                if (runs[i].Id == runWallId || IsWallReserved(request.BlockedWalls, runs[i].Id))
                    continue;

                if (runs[i].Length <= bestLength || runs[i].Length < DefaultMinRunForIsland)
                    continue;

                best = runs[i].Id;
                bestLength = runs[i].Length;
            }

            return best;
        }

        /// <summary>
        ///     How much of an arm the cupboards may fill: the whole of it, or one or two cupboards less.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     COUNTED IN CUPBOARDS, NOT AS A FRACTION OF THE WALL, and that is the difference between variety and
        ///     an unfinished kitchen. A fraction of the RUN sounds equivalent and is not: the essentials are wider
        ///     than a cupboard (a sink cabinet is 0.8415 against a cupboard's 0.4207), so a 0.75 floor on a 5.22 m
        ///     arm left 1.20 m of bare plaster at the far end while the same fraction on a 2.12 m arm left 0.69 m —
        ///     two rooms that look wrong by different amounts. "One or two cupboards short" is the same decision in
        ///     both, and it is the decision a person actually makes.
        ///     </para>
        ///     <para>
        ///     A 0.60 FLOOR REMAINS as a backstop for a very short arm, where even one cupboard's worth of
        ///     shortfall would be most of the run.
        ///     </para>
        /// </remarks>
        private static float ArmFillLimit(float capacity, float pitch, int seed, int salt, int armIndex)
        {
            // UP TO THREE CUPBOARDS SHORT. Two was not enough to be visible: the essentials plus the cupboards that
            // fit leave a remainder smaller than one cupboard on an arm of this size, so "one short" and "full" land
            // on the same count — measured, five seeds in a row produced an identical 4.848 m run.
            var shortBy = Mix(seed, ShapeSalt + salt + 31 * (armIndex + 1)) % 4;
            return Mathf.Max(capacity - shortBy * pitch, capacity * 0.60f);
        }

        private static float TotalOf(List<ShapedArmPlan> arms)
        {
            var total = 0f;
            for (var i = 0; i < arms.Count; i++)
                total += arms[i].Length;

            return total;
        }
    }
}
#endif
