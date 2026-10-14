#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The LOUNGE half of the room placer: seating arranged as a spread that POINTS AT the television, rather
    ///     than a piece centred on the floor.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     IT RUNS AFTER THE FREE-STANDING PASS AND BEFORE THE SEAT GROUP. The free-standing pass is what puts a
    ///     seat in the room at all — it knows how to size one to the floor — so this rearranges what is there
    ///     rather than duplicating the choice, and it takes its focus from a piece that is already placed.
    ///     </para>
    ///     <para>
    ///     THE FOCUS IS THE TABLE, NOT THE TELEVISION. The television is a CHILD of the table — it is carried to
    ///     the wall by the table's own wall run and connected by a socket — so at packing time it has no placement
    ///     of its own to aim at. The table's facing is the television's facing to within the socket's own
    ///     alignment, which is what makes this a question about a placed prop and not about a spawned one.
    ///     </para>
    ///     <para>
    ///     EVERY SPREAD IS A LIST OF SLOTS IN A VIEWING FRAME, and a slot that does not fit is DROPPED rather than
    ///     forced. That is what lets the same four spreads serve a 5.8 x 11.8 m lounge and a 2.9 x 2.9 m box: the
    ///     frame scales with the room, the slots are tried against the floor, the doorways and everything already
    ///     placed, and a spread that fits nothing leaves the original seat exactly where it was.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>Salt for the spread choice, kept off every other phase's.</summary>
        private const int LoungeSalt = 6151;

        /// <summary>How many spreads there are. The seed picks one.</summary>
        public const int LoungeSpreadCount = 4;

        /// <summary>Sideways clearance between the main seat and a companion beside it, in metres.</summary>
        private const float CompanionGap = 0.30f;

        /// <summary>
        ///     The furthest a seat is ever put from the television, in metres.
        /// </summary>
        /// <remarks>
        ///     3.2 m, which is about right for the 1.59 m panel this pack ships: the usual guide is 1.2-1.6 times
        ///     the screen's width for a comfortable seat, and beyond it a lounge stops reading as arranged around
        ///     the screen. It is a CAP and not a target — a room with less depth puts the seat nearer.
        /// </remarks>
        private const float LoungeMaxDistance = 3.2f;

        /// <summary>Where a seat goes, in the television's own viewing frame.</summary>
        /// <param name="Right">Metres along the television's run axis; negative is to its left.</param>
        /// <param name="Forward">Metres out from the television into the room.</param>
        /// <param name="YawOffset">
        ///     Degrees added to "square on to the screen". Positive turns a seat clockwise seen from above, which
        ///     is the direction a seat on the LEFT has to turn to look at the screen.
        /// </param>
        private readonly struct LoungeSlot
        {
            public readonly float Right;
            public readonly float Forward;
            public readonly float YawOffset;

            public LoungeSlot(float right, float forward, float yawOffset)
            {
                Right = right;
                Forward = forward;
                YawOffset = yawOffset;
            }
        }

        /// <summary>The spreads, by name, so a report can say which one a room got.</summary>
        public static string LoungeSpreadName(int spread)
        {
            switch (spread)
            {
                case 0: return "square on";
                case 1: return "sofa and two chairs";
                case 2: return "sofa and a corner chair";
                case 3: return "a converging pair";
                default: return "none";
            }
        }

        /// <summary>
        ///     Rearranges the room's seating into a spread aimed at its focus piece, and returns how many seats
        ///     ended up placed.
        /// </summary>
        private static int ArrangeLounge(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into)
        {
            if (!request.HasLoungeGroup)
                return 0;

            // CLEARED HERE SO A SPREAD DRAW CANNOT INHERIT THE LAST SHAPE'S REFUSAL. The field is a diagnostic
            // for whichever modular shape was tried LAST, and a caller that reads it after a seed which drew a
            // spread would otherwise be told about a shape that seed never asked for.
            LastModularFailure = null;

            if (!TryFindFocus(request, catalog, into, out var focus, out var focusModule))
                return 0;

            // The seats already in the room are the pool the spread draws from, and are taken OUT while the
            // spread is built so a candidate is never tested against the seat it is replacing.
            //
            // THE KIT IS SET ASIDE, NOT POOLED. A spread is a NON-SOCKETED arrangement — loose seats turned to
            // face a screen — and a modular piece is half a joint with an arm on one end and nothing beside it to
            // explain either. It is held in `spare` so a spread that places nothing still gives the room its seat
            // back, but it is never a candidate.
            var pool = new List<RoomPropPlacement>(4);
            var poolModules = new List<RoomPropModule>(4);
            var spare = new List<RoomPropPlacement>(2);

            for (var i = into.Count - 1; i >= 0; i--)
            {
                var module = ModuleOf(catalog, into[i]);
                if (!module.IsValid || module.Role != request.LoungeRole)
                    continue;

                if (IsModularPiece(module.Prefab))
                    spare.Add(into[i]);
                else
                {
                    pool.Add(into[i]);
                    poolModules.Add(module);
                }

                into.RemoveAt(i);
            }

            // THE SHAPE SPACE IS THE SPREADS AND THE ASSEMBLED LOUNGES TOGETHER, drawn from one seed. A spread
            // dresses the room with the loose seats it already has; an assembled shape joins the socketed kit
            // into a run. Both are answers to the same question, so the seed picks between them rather than one
            // being a fallback for the other — and a room whose assembled shape will not fit still gets a spread,
            // because a shape that places nothing is treated as no shape at all.
            var shape = PickIndex(request.Seed, LoungeSalt, LoungeSpreadCount + ModularShapeCount);
            var made = shape < LoungeSpreadCount
                ? FillSpread(request, LooseSeats(catalog), into, focus, focusModule, pool, poolModules, shape)
                : AssembleModularLounge(request, catalog, into, focus, focusModule, shape - LoungeSpreadCount);

            // EVERY PIECE OF THIS LOUNGE CARRIES THE SAME GROUP, so the cushion rule can dress the whole lounge
            // in ONE cushion instead of one per seat. The group is the room's seed mixed with the lounge salt, so
            // two rooms differ and a re-place of the same room reproduces the same cushions.
            if (made > 0)
            {
                var group = Mix(request.Seed, LoungeSalt);
                for (var i = Mathf.Max(0, into.Count - made); i < into.Count; i++)
                    into[i] = into[i].InGroup(group);
            }

            // NOTHING FITTED, SO NOTHING CHANGES. The room keeps the seat the free-standing pass chose rather
            // than coming out with a lounge and no chair in it.
            if (made == 0)
            {
                for (var i = spare.Count - 1; i >= 0; i--)
                    into.Add(spare[i]);

                for (var i = pool.Count - 1; i >= 0; i--)
                    into.Add(pool[i]);
            }
            else
            {
                var what = shape < LoungeSpreadCount
                    ? $"spread '{LoungeSpreadName(shape)}'"
                    : $"shape '{ModularShapeName(LastModularShape)}'";

                Debug.Log($"[PropPlacement] {request.Label}: lounge {what}, " +
                          $"{made} piece(s) facing the '{request.LoungeFocusRole}'.");
            }

            return made;
        }

        /// <summary>The piece a lounge is arranged around — the table the television stands on.</summary>
        private static bool TryFindFocus(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into,
            out RoomPropPlacement focus,
            out RoomPropModule focusModule)
        {
            focus = default;
            focusModule = default;

            for (var i = 0; i < into.Count; i++)
            {
                var module = ModuleOf(catalog, into[i]);
                if (!module.IsValid || module.Role != request.LoungeFocusRole)
                    continue;

                focus = into[i];
                focusModule = module;
                return true;
            }

            return false;
        }

        /// <summary>Builds the chosen spread slot by slot, keeping only the seats that fit.</summary>
        private static int FillSpread(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into,
            in RoomPropPlacement focus,
            in RoomPropModule focusModule,
            List<RoomPropPlacement> pool,
            List<RoomPropModule> poolModules,
            int spread)
        {
            var slots = new List<LoungeSlot>(3);
            var run = MainSeatRun(poolModules, catalog, request);

            // THE FRAME IS THE FOCUS'S OWN: 'forward' is the way the table faces, which is the way the screen
            // faces. Only the distance is needed here — the slots are offsets and `TrySpread` turns them into
            // positions, once per orientation.
            var forward = FacingDirection(focus.Yaw, focusModule.FrontIsNegativeZ);
            var box = FootprintOf(focus, focusModule);
            var distance = ViewingDistance(request.Interior, box.center, forward);

            BuildSlots(spread, run, distance, slots);

            // THE SPREAD IS TRIED BOTH WAYS ROUND, because the table is not necessarily centred on its wall: the
            // packer puts it where the run allows, so one side of the room is often deeper than the other and a
            // two-chair spread that loses its right-hand chair fits perfectly mirrored. The better of the two is
            // kept, and a tie goes to the unmirrored one so the result stays stable across runs.
            var best = new List<RoomPropPlacement>(3);
            TrySpread(request, catalog, into, focus, focusModule, slots, false, pool, poolModules, best);

            if (slots.Count > 1)
            {
                var mirrored = new List<RoomPropPlacement>(3);
                TrySpread(request, catalog, into, focus, focusModule, slots, true, pool, poolModules, mirrored);

                if (mirrored.Count > best.Count)
                    best = mirrored;
            }

            for (var i = 0; i < best.Count; i++)
                into.Add(best[i]);

            return best.Count;
        }

        /// <summary>Tries every slot once and collects the seats that fit, without touching the room.</summary>
        /// <remarks>
        ///     IT WORKS ON A SCRATCH COPY so a failed attempt leaves no trace. A seat accepted by this attempt has
        ///     to be visible to the next slot's clash test — two chairs either side of a sofa must not be allowed
        ///     to overlap each other — but nothing may be committed until the caller has compared both
        ///     orientations.
        /// </remarks>
        private static void TrySpread(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into,
            in RoomPropPlacement focus,
            in RoomPropModule focusModule,
            List<LoungeSlot> slots,
            bool mirrored,
            List<RoomPropPlacement> pool,
            List<RoomPropModule> poolModules,
            List<RoomPropPlacement> accepted)
        {
            var forward = FacingDirection(focus.Yaw, focusModule.FrontIsNegativeZ);
            var right = new Vector3(forward.z, 0f, -forward.x);
            var box = FootprintOf(focus, focusModule);
            var centre = new Vector3(box.center.x, 0f, box.center.y);
            var distance = ViewingDistance(request.Interior, box.center, forward);

            // THE FAMILY IS THE MAIN SEAT'S, taken from the same module the spread is sized around, so the
            // companions match the piece they are arranged beside rather than each other.
            var family = poolModules.Count > 0 && poolModules[0].IsValid
                ? FamilyOf(poolModules[0].Prefab)
                : FamilyOf(PickFittingModule(catalog, request.LoungeRole, float.MaxValue, request.Interior,
                    Mix(request.Seed, LoungeSalt + 3)).Prefab);

            accepted.Clear();
            var scratch = new List<RoomPropPlacement>(into);

            for (var i = 0; i < slots.Count; i++)
            {
                var module = SeatForSlot(request, catalog, poolModules, i, accepted.Count, family);
                if (!module.IsValid)
                    continue;

                var slot = slots[i];
                var sign = mirrored ? -1f : 1f;

                // THE TURN IS MIRRORED FOR A PROP WHOSE FRONT IS LOCAL -Z, and getting that wrong turned every
                // companion seat AWAY from the screen. `FacingYaw` folds a half-turn into the yaw, so for such a
                // prop the facing is `Rot(yaw) * back` — and increasing the yaw therefore swings the FRONT toward
                // −right, the opposite of a prop whose front is +Z. Measured before the fix: a chair placed 0.8 m
                // to the left of the screen, turned 26 degrees inward, came out 44 degrees off it instead of 9.
                var turn = (module.FrontIsNegativeZ ? -slot.YawOffset : slot.YawOffset) * sign;
                var yaw = Mathf.Repeat(BaseYaw(module, forward) + turn, 360f);

                var at = centre + forward * slot.Forward + right * (slot.Right * sign);
                var placement = PlaceGeometryAt(request, catalog, module, at, yaw);

                if (!LoungeSeatFits(request, catalog, scratch, placement, module))
                    continue;

                scratch.Add(placement);
                accepted.Add(placement);
            }
        }

        /// <summary>How wide the piece the spread is built around is, so its companions clear it.</summary>
        private static float MainSeatRun(
            List<RoomPropModule> pool, IReadOnlyList<RoomPropModule> catalog, in RoomPlacementRequest request)
        {
            if (pool.Count > 0 && pool[0].IsValid)
                return pool[0].AxisFootprint;

            var fallback = PickFittingModule(catalog, request.LoungeRole, float.MaxValue, request.Interior,
                Mix(request.Seed, LoungeSalt + 3));

            return fallback.IsValid ? fallback.AxisFootprint : 1.60f;
        }

        /// <summary>
        ///     How far out to put the main seat: a little over half the floor available in front of the screen,
        ///     capped so a very deep room does not put the sofa against the far wall.
        /// </summary>
        /// <remarks>
        ///     MEASURED AGAINST THE ROOM RATHER THAN ASSUMED, because these rooms run from 2.9 m square to 11.8 m
        ///     long and one number cannot serve both. The walk stops at whichever of the four walls the ray
        ///     reaches first, which is exact for an axis-aligned rectangle and needs no sampling.
        /// </remarks>
        private static float ViewingDistance(in Rect interior, Vector2 from, Vector3 forward)
        {
            var toX = float.MaxValue;
            if (Mathf.Abs(forward.x) > 1e-4f)
                toX = (forward.x > 0f ? interior.xMax - from.x : interior.xMin - from.x) / forward.x;

            var toZ = float.MaxValue;
            if (Mathf.Abs(forward.z) > 1e-4f)
                toZ = (forward.z > 0f ? interior.yMax - from.y : interior.yMin - from.y) / forward.z;

            var available = Mathf.Max(0f, Mathf.Min(toX, toZ));
            return Mathf.Clamp(available * 0.55f, 0.9f, LoungeMaxDistance);
        }

        /// <summary>The four spreads, as offsets in the viewing frame.</summary>
        private static void BuildSlots(int spread, float mainRun, float distance, List<LoungeSlot> slots)
        {
            slots.Clear();
            var beside = mainRun * 0.5f + CompanionGap;

            switch (spread)
            {
                case 0:
                    slots.Add(new LoungeSlot(0f, distance, 0f));
                    break;

                case 1:
                    slots.Add(new LoungeSlot(0f, distance, 0f));
                    slots.Add(new LoungeSlot(-(beside + 0.30f), distance - 0.35f, 26f));
                    slots.Add(new LoungeSlot(beside + 0.30f, distance - 0.35f, -26f));
                    break;

                case 2:
                    slots.Add(new LoungeSlot(0f, distance, 0f));
                    slots.Add(new LoungeSlot(beside + 0.50f, distance + 0.30f, -38f));
                    break;

                default:
                    slots.Add(new LoungeSlot(-0.62f, distance - 0.20f, 17f));
                    slots.Add(new LoungeSlot(0.62f, distance - 0.20f, -17f));
                    break;
            }
        }

        /// <summary>
        ///     The module for one slot: the seats already in the room first, then a chair-sized piece off the
        ///     shelf — IN THE SAME FAMILY as the piece the spread is built around.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE EXTRA SEATS ARE CAPPED AT CHAIR SIZE, and that is a judgement about what a lounge is. The first
        ///     slot carries the piece the room was already given, which may be a three-metre sofa; the ones
        ///     flanking it have to be armchairs, or the spread is three sofas in a heap rather than a room
        ///     arranged around a screen.
        ///     </para>
        ///     <para>
        ///     THE COMPANIONS MATCH THE MAIN SEAT'S COLOUR AND RANGE. An orange armchair against a white sofa is
        ///     the first thing a person sees in a room and no clearance check can object to it, so it has to be a
        ///     rule here rather than something a fit test happens to catch. The family filter GIVES WAY when this
        ///     spread has no matching chair — a mismatched chair is a worse room than two matching ones, and a
        ///     room with no second chair at all is worse than both.
        ///     </para>
        /// </remarks>
        private static RoomPropModule SeatForSlot(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropModule> pool,
            int slot,
            int alreadyPlaced,
            in PropFamily family)
        {
            var index = alreadyPlaced;
            if (index < pool.Count && pool[index].IsValid)
                return pool[index];

            var cap = slot == 0 ? float.MaxValue : CompanionMaxRun;
            var matching = FittingInFamily(catalog, request.LoungeRole, cap, family);
            if (matching.Count > 0)
                return matching[PickIndex(Mix(request.Seed, LoungeSalt + 11 + slot), 0, matching.Count)];

            return PickFittingModule(catalog, request.LoungeRole, cap, request.Interior,
                Mix(request.Seed, LoungeSalt + 11 + slot));
        }

        /// <summary>Widest a companion seat may be, in metres. A lounge of three sofas is not a lounge.</summary>
        private const float CompanionMaxRun = 0.95f;

        /// <summary>The yaw that turns a piece's own FRONT at the screen.</summary>
        private static float BaseYaw(in RoomPropModule module, Vector3 forward)
        {
            var look = new Vector2(-forward.x, -forward.z);

            // A prop whose front is local -Z is turned a further 180 degrees by FacingYaw, so the yaw that aims
            // it at the screen is the one whose own +Z is the inward normal it would have on a wall behind it.
            return InwardYaw(module.FrontIsNegativeZ ? -look : look);
        }

        /// <summary>
        ///     The direction a placed prop's FRONT looks, on the floor plane.
        /// </summary>
        /// <remarks>
        ///     THE FLAG HAS TO BE UNDONE HERE. A wall placement's yaw is the wall's INWARD yaw, turned a further
        ///     180 degrees for a prop authored with its front on local −Z — so a prop's local +Z is the way it
        ///     faces only when the flag is clear, and is the way its BACK faces when it is set. Reading
        ///     <c>Quaternion.Euler(0, yaw, 0) * Vector3.forward</c> regardless is how a lounge ends up arranged
        ///     around the wall behind the television.
        /// </remarks>
        private static Vector3 FacingDirection(float yaw, bool frontIsNegativeZ)
        {
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            return rotation * (frontIsNegativeZ ? Vector3.back : Vector3.forward);
        }

        /// <summary>The pivot that lands a module's measured GEOMETRY centred on a point, not its pivot.</summary>
        private static RoomPropPlacement PlaceGeometryAt(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog,
            in RoomPropModule module, Vector3 at, float yaw)
        {
            var rad = yaw * Mathf.Deg2Rad;
            var cos = Mathf.Cos(rad);
            var sin = Mathf.Sin(rad);

            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minZ = float.MaxValue;
            var maxZ = float.MinValue;

            for (var corner = 0; corner < 4; corner++)
            {
                var lx = (corner & 1) == 0 ? module.MinAlongRun : module.MaxAlongRun;
                var lz = (corner & 2) == 0 ? module.MinDepth : module.MaxDepth;

                var wx = lx * cos + lz * sin;
                var wz = -lx * sin + lz * cos;

                minX = Mathf.Min(minX, wx);
                maxX = Mathf.Max(maxX, wx);
                minZ = Mathf.Min(minZ, wz);
                maxZ = Mathf.Max(maxZ, wz);
            }

            var y = module.MountHeight > 0f
                ? module.MountHeight + module.BelowPivot
                : module.BelowPivot;

            return new RoomPropPlacement(
                module.Prefab,
                new Vector3(at.x - (minX + maxX) * 0.5f, y, at.z - (minZ + maxZ) * 0.5f),
                Mathf.Repeat(yaw, 360f),
                request.LoungeRole,
                IndexOfModule(catalog, module.Prefab),
                module.Guid);
        }

        /// <summary>Inside the room, out of every doorway, and clear of everything else in it.</summary>
        private static bool LoungeSeatFits(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into,
            in RoomPropPlacement seat,
            in RoomPropModule module)
        {
            var footprint = FootprintOf(seat, module);

            const float slack = 0.001f;
            if (footprint.xMin < request.Interior.xMin - slack ||
                footprint.xMax > request.Interior.xMax + slack ||
                footprint.yMin < request.Interior.yMin - slack ||
                footprint.yMax > request.Interior.yMax + slack)
                return false;

            return !ClashesWithAny(request, footprint, into, catalog);
        }
    }
}
#endif
