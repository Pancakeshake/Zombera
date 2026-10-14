#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Chooses a WALL PER REQUIRED ROLE, instead of one wall for the whole room, and keeps the
    ///     resulting fixtures out of each other's way.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A WALL PER ROLE. Picking the longest clear run once put every fixture in the room on that one
    ///     wall — measured on the 5x5, all four props on +X. In a 3x6 m room the 6 m walls beat the 3 m end
    ///     walls by 3 m, which is far outside <c>WallChoiceTolerance</c>, so the longest won deterministically.
    ///     A hand-authored bathroom spreads its fixtures over several walls.
    ///     </para>
    ///     <para>
    ///     WHY THE OVERLAP PASS EXISTS — THIS WAS THE BUG THE SPREAD INTRODUCED. Every wall's run starts at
    ///     one of the room's four corners, and <c>AnchorAtStart</c> only ever considered the doorway, so two
    ///     walls could both lay their fixtures out FROM THE SAME CORNER. Measured on the 5x5: the toilet on
    ///     -X occupied x 0.02..0.66 / z 0.05..0.39 and the vanity on -Z occupied x 0.05..0.83 / z 0.02..0.50
    ///     — 0.61 x 0.34 m of shared floor. Neither the wall clearances nor the axis assignment can see
    ///     that, because both props were correctly seated on their own wall; only prop-against-prop can.
    ///     A corner mask catches the common case cheaply, and a measured footprint test catches the rest.
    ///     </para>
    ///     <para>
    ///     PREFER AN UNUSED WALL; DO NOT REQUIRE ONE. A role looks first for a wall carrying no fixture and
    ///     only then considers sharing, so a room with more roles than walls still packs.
    ///     </para>
    ///     <para>
    ///     ELIGIBILITY IS PER ROLE, WHICH IS WHAT MAKES A SHORT WALL SAFE TO OFFER. A wall is a candidate
    ///     for a role only when a module of that role actually FITS what is left of it, so a 1 m wall is
    ///     never offered for a 1.7 m tub — the failure that simply raising the tolerance would introduce.
    ///     </para>
    ///     <para>
    ///     SEATING IS UNCHANGED. Each wall's modules go through the same <c>EmitPlanned</c> and
    ///     <c>BuildPlacement</c> as before, so the trailing-edge clearance, the yaw and the floor seating
    ///     the harness measures are the same code, given a different wall.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>The shortest clear run worth offering a module. Below this it is not a wall any more.</summary>
        private const float MinRunLength = 1f;

        /// <summary>
        ///     How close a wall's laid-out end must be to a corner to count as occupying it. Roughly a
        ///     fixture's own depth, which is what reaches sideways into the corner square.
        /// </summary>
        private const float CornerUse = 0.8f;

        /// <summary>A wall, its clear run, and which end of that run fixtures are laid out from.</summary>
        private readonly struct WallSlot
        {
            internal readonly WallRun Run;
            internal readonly float FreeFrom;
            internal readonly float FreeTo;
            internal readonly bool AnchoredAtStart;
            internal readonly float Length;

            internal WallSlot(in WallRun run, float freeFrom, float freeTo, bool anchoredAtStart)
            {
                Run = run;
                FreeFrom = freeFrom;
                FreeTo = freeTo;
                AnchoredAtStart = anchoredAtStart;
                Length = freeTo - freeFrom;
            }
        }

        /// <summary>A placement with the module it came from, so its footprint can be measured.</summary>
        private readonly struct EmittedProp
        {
            internal readonly RoomPropPlacement Placement;
            internal readonly RoomPropModule Module;

            internal EmittedProp(in RoomPropPlacement placement, in RoomPropModule module)
            {
                Placement = placement;
                Module = module;
            }
        }

        /// <summary>What is planned onto one wall so far, and what is left of its run.</summary>
        private sealed class WallLoad
        {
            internal readonly WallSlot Slot;
            internal readonly List<PlannedModule> Planned = new(3);
            private float _occupied;

            internal WallLoad(in WallSlot slot) => Slot = slot;

            /// <summary>Run left after what is already planned here, gaps included.</summary>
            internal float Remaining => Slot.Length - _occupied;

            internal void Add(in RoomPropModule module, RoomPropRole role, float moduleGap)
            {
                Planned.Add(new PlannedModule(module, role));
                _occupied += module.FootprintOn(Slot.Run.RunsAlongX) + moduleGap;
            }
        }

        /// <summary>
        ///     Every wall furniture may use, longest clear run first so the best wall is offered first.
        /// </summary>
        private static List<WallSlot> CollectWallSlots(in RoomPlacementRequest request, List<WallRun> runs)
        {
            var slots = new List<WallSlot>(4);

            for (var i = 0; i < runs.Count; i++)
            {
                var run = runs[i];

                // A wall a doorway owns is not a candidate at all — removing only the doorway's own stretch
                // still allows furniture hard against it.
                if (IsWallReserved(request.BlockedWalls, run.Id))
                    continue;

                if (!TryGetFreeInterval(run, request.Doorways, request.DoorBand, request.DoorFrontClearance,
                        out var from, out var to))
                    continue;

                if (to - from < MinRunLength)
                    continue;

                // Anchored per WALL, from that wall's own nearest doorway, rather than once for the room.
                slots.Add(new WallSlot(run, from, to,
                    AnchorAtStart(run, from, to, request.Doorways, request.DoorBand)));
            }

            slots.Sort((a, b) =>
            {
                var byLength = b.Length.CompareTo(a.Length);
                return byLength != 0 ? byLength : a.Run.Id.CompareTo(b.Run.Id);
            });

            return slots;
        }

        /// <summary>
        ///     Seats every required role on the wall chosen for it, returning the cursor on
        ///     <paramref name="primary"/> so the optional roles still attach where they belong.
        /// </summary>
        /// <returns>
        ///     False when some role fits no wall at all — the same refusal the single-wall path makes, and
        ///     for the same reason: a bathroom with a bath and no toilet reads as broken, so nothing is
        ///     placed rather than a partial set.
        /// </returns>
        private static bool TrySeatRequiredAcrossWalls(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropRole> requiredRoles,
            List<WallSlot> slots,
            in WallSlot primary,
            List<RoomPropPlacement> into,
            out string reason,
            out float primaryCursor,
            out bool primaryAnchoredAtStart)
        {
            reason = null;
            primaryCursor = primary.AnchoredAtStart ? primary.FreeFrom : primary.FreeTo;
            primaryAnchoredAtStart = primary.AnchoredAtStart;

            var loads = new List<WallLoad>(slots.Count);
            for (var i = 0; i < slots.Count; i++)
                loads.Add(new WallLoad(slots[i]));

            for (var i = 0; i < requiredRoles.Count; i++)
            {
                var role = requiredRoles[i];
                if (!TryChooseWallForRole(request, catalog, role, loads, i, out var index, out var module))
                {
                    reason = $"no {role} module fits a wall in this room";
                    return false;
                }

                loads[index].Add(module, role, request.ModuleGap);
            }

            var emitted = new List<EmittedProp>(6);
            var mask = ChooseAnchors(request, loads, into, emitted);

            primaryAnchoredAtStart = ((mask >> IndexOfLoadedWall(loads, primary.Run.Id)) & 1) == 0
                ? primary.AnchoredAtStart
                : !primary.AnchoredAtStart;
            primaryCursor = CursorOnPrimaryWalls(request, loads, mask, primary);

            return true;
        }

        /// <summary>The wall's position in the load list, so a mask bit can be read back for it.</summary>
        private static int IndexOfLoadedWall(List<WallLoad> loads, int wallId)
        {
            for (var i = 0; i < loads.Count; i++)
                if (loads[i].Slot.Run.Id == wallId)
                    return i;

            return 0;
        }

        /// <summary>Where the required set ended on the primary wall, for the optional roles to grow from.</summary>
        private static float CursorOnPrimaryWalls(
            in RoomPlacementRequest request, List<WallLoad> loads, int mask, in WallSlot primary)
        {
            for (var i = 0; i < loads.Count; i++)
            {
                var load = loads[i];
                if (load.Slot.Run.Id != primary.Run.Id || load.Planned.Count == 0)
                    continue;

                var anchoredAtStart = ((mask >> i) & 1) == 0
                    ? load.Slot.AnchoredAtStart
                    : !load.Slot.AnchoredAtStart;

                var total = 0f;
                for (var k = 0; k < load.Planned.Count; k++)
                    total += load.Planned[k].Module.FootprintOn(load.Slot.Run.RunsAlongX) + request.ModuleGap;

                return anchoredAtStart ? load.Slot.FreeFrom + total : load.Slot.FreeTo - total;
            }

            return primary.AnchoredAtStart ? primary.FreeFrom : primary.FreeTo;
        }

        /// <summary>
        ///     Picks which end of each wall to lay its fixtures out from, by trying every combination and
        ///     keeping the one where no two fixtures share floor.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY A SEARCH AND NOT A RULE. Each wall's run belongs to one of the room's four corners and
        ///     the doorway fixes a PREFERRED end, but preferring ends independently is not enough: in the
        ///     5x5 the tub and the toilet sit on opposite long walls and do not touch, yet both were laid out
        ///     from the -Z end, so BOTH corners of the 3 m end wall were crowded and the vanity clashed
        ///     whichever end it took. Greedily picking the smaller clash kept the toilet-vs-vanity overlap
        ///     (0.207 m2) over the vanity-vs-tub one (0.265 m2) and left the room wrong.
        ///     </para>
        ///     <para>
        ///     IT IS BOUNDED AND DETERMINISTIC: at most four walls, so at most sixteen combinations,
        ///     evaluated in mask order. A clear arrangement always wins; among clear ones the one that least
        ///     disturbs the doorway-based choice wins, so a room with no conflict behaves exactly as before.
        ///     </para>
        /// </remarks>
        private static int ChooseAnchors(
            in RoomPlacementRequest request, List<WallLoad> loads, List<RoomPropPlacement> into,
            List<EmittedProp> emitted)
        {
            // EQUALLY GOOD ARRANGEMENTS ARE ALL KEPT, and the seed picks between them. Taking the first
            // (lowest mask) instead made this choice deterministic: masks that tie on clash and on flips are
            // the common case in a room with no conflict at all, so every seed produced the same pattern. The
            // ordering is still clash FIRST, so a clear arrangement can never lose to a clashing one.
            var bestClash = float.MaxValue;
            var bestFlips = int.MaxValue;
            var ties = new List<int>(4);

            var combinations = 1 << loads.Count;
            for (var mask = 0; mask < combinations; mask++)
            {
                RollBack(into, emitted, 0);
                EmitWithAnchors(request, loads, mask, into, emitted);

                var clash = TotalClash(emitted);
                var flips = CountFlips(mask);

                if (clash > bestClash || (clash >= bestClash && flips > bestFlips))
                    continue;

                if (clash < bestClash || flips < bestFlips)
                {
                    bestClash = clash;
                    bestFlips = flips;
                    ties.Clear();
                }

                ties.Add(mask);
            }

            var bestMask = ties.Count == 0 ? 0 : ties[PickIndex(request.Seed, 7, ties.Count)];

            RollBack(into, emitted, 0);
            EmitWithAnchors(request, loads, bestMask, into, emitted);
            return bestMask;
        }

        private static void EmitWithAnchors(
            in RoomPlacementRequest request, List<WallLoad> loads, int mask,
            List<RoomPropPlacement> into, List<EmittedProp> emitted)
        {
            for (var i = 0; i < loads.Count; i++)
            {
                var load = loads[i];
                if (load.Planned.Count == 0)
                    continue;

                var anchoredAtStart = ((mask >> i) & 1) == 0
                    ? load.Slot.AnchoredAtStart
                    : !load.Slot.AnchoredAtStart;

                var mark = into.Count;
                EmitPlanned(request, load.Slot.Run, load.Planned, load.Slot.FreeFrom, load.Slot.FreeTo,
                    anchoredAtStart, into);

                for (var k = mark; k < into.Count; k++)
                    emitted.Add(new EmittedProp(into[k], load.Planned[k - mark].Module));
            }
        }

        private static void RollBack(List<RoomPropPlacement> into, List<EmittedProp> emitted, int mark)
        {
            into.RemoveRange(mark, into.Count - mark);
            emitted.RemoveRange(mark, emitted.Count - mark);
        }

        /// <summary>Floor area shared by any two of the arranged fixtures; 0 means the room is clean.</summary>
        private static float TotalClash(List<EmittedProp> emitted)
        {
            var total = 0f;

            for (var i = 0; i < emitted.Count; i++)
            for (var j = i + 1; j < emitted.Count; j++)
                total += SharedArea(FootprintOf(emitted[i].Placement, emitted[i].Module),
                    FootprintOf(emitted[j].Placement, emitted[j].Module));

            return total;
        }

        private static int CountFlips(int mask)
        {
            var flips = 0;
            while (mask != 0)
            {
                flips += mask & 1;
                mask >>= 1;
            }

            return flips;
        }

        /// <summary>
        ///     The room-local XZ footprint of one prop, from its MEASURED run and depth extents and its yaw.
        /// </summary>
        private static Rect FootprintOf(in RoomPropPlacement p, in RoomPropModule m)
        {
            var rad = p.Yaw * Mathf.Deg2Rad;
            var cos = Mathf.Cos(rad);
            var sin = Mathf.Sin(rad);

            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minZ = float.MaxValue;
            var maxZ = float.MinValue;

            for (var corner = 0; corner < 4; corner++)
            {
                var lx = (corner & 1) == 0 ? m.MinAlongRun : m.MaxAlongRun;
                var lz = (corner & 2) == 0 ? m.MinDepth : m.MaxDepth;

                // Unity's yaw turns local +Z toward +X.
                var wx = p.Pivot.x + lx * cos + lz * sin;
                var wz = p.Pivot.z - lx * sin + lz * cos;

                minX = Mathf.Min(minX, wx);
                maxX = Mathf.Max(maxX, wx);
                minZ = Mathf.Min(minZ, wz);
                maxZ = Mathf.Max(maxZ, wz);
            }

            return Rect.MinMaxRect(minX, minZ, maxX, maxZ);
        }

        private static float SharedArea(in Rect a, in Rect b)
        {
            var w = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
            var h = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            return w <= 0f || h <= 0f ? 0f : w * h;
        }

        /// <summary>
        ///     The wall a role goes on: the longest that has room for it, preferring one carrying nothing.
        /// </summary>
        /// <remarks>
        ///     Scanned from a per-role offset, so the seed moves where the pattern starts and two rooms of one
        ///     size still differ. Without the offset the first role always takes the longest wall and the
        ///     pattern never moves; without the per-role preference every role takes the longest wall and the
        ///     spread does not happen at all. The offset is MIXED, not added, so which wall a role starts on
        ///     and which module it picks are independent — see <c>Mix</c>.
        /// </remarks>
        private static bool TryChooseWallForRole(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            RoomPropRole role,
            List<WallLoad> loads,
            int roleIndex,
            out int index,
            out RoomPropModule module)
        {
            index = -1;
            module = default;

            if (loads.Count == 0)
                return false;

            var start = PickIndex(request.Seed, 10 + roleIndex, loads.Count);

            for (var pass = 0; pass < 2; pass++)
            for (var step = 0; step < loads.Count; step++)
            {
                var candidate = (start + step) % loads.Count;

                // Pass 0 wants a wall carrying nothing; pass 1 will share one that still has room.
                if (pass == 0 && loads[candidate].Planned.Count > 0)
                    continue;

                var picked = PickFittingModule(catalog, role, loads[candidate].Remaining,
                    request.Interior, Mix(request.Seed, 100 + roleIndex));
                if (!picked.IsValid)
                    continue;

                index = candidate;
                module = picked;
                return true;
            }

            return false;
        }
    }
}
#endif
