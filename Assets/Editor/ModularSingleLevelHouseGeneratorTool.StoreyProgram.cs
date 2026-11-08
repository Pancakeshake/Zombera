#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    // Multi-storey programme planning: splits one template programme across storeys, fits each
    // storey's minimum room cells, and anchors the stair landing/foot in a circulation room.
    // Single-floor and skyscraper plans never enter this partial.
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private sealed class StoreyCirculationAnchor
        {
            public readonly List<(int ix, int iz)> Cells;
            public readonly RoomType? Host;
            public StoreyCirculationAnchor(List<(int ix, int iz)> cells, RoomType? host)
            {
                Cells = cells;
                Host = host;
            }
        }

        // Level 0 keeps the public/working rooms and one Hallway; upper storeys share the bedrooms.
        private static List<RoomSlot>[] SplitSlotsPerStorey(
            List<RoomSlot> slots, ResidentialHouseTemplate template, GenerationPlan plan,
            RoomSettings roomSettings)
        {
            if (UsesHouseProgram(template))
                return SplitHouseProgramPerStorey(slots, plan, roomSettings);

            var levels = new List<RoomSlot>[plan.FloorCount];
            for (var level = 0; level < levels.Length; level++)
                levels[level] = new List<RoomSlot>();

            if (levels.Length < 2)
            {
                levels[0].AddRange(slots);
                return levels;
            }

            var upperLevelCount = levels.Length - 1;
            var firstBathroom = true;
            var firstHallway = true;
            var spareHallways = new List<RoomSlot>();

            foreach (var slot in slots)
            {
                if (slot.Type == RoomType.Bedroom)
                    continue;
                if (slot.Type == RoomType.Bathroom)
                {
                    if (!firstBathroom)
                        continue;
                    firstBathroom = false;
                    levels[0].Add(slot);
                    continue;
                }
                if (slot.Type == RoomType.Hallway)
                {
                    if (firstHallway)
                    {
                        firstHallway = false;
                        levels[0].Add(slot);
                    }
                    else
                    {
                        spareHallways.Add(slot);
                    }
                    continue;
                }
                levels[0].Add(slot);
            }

            DealUpperSlots(slots, levels, upperLevelCount);
            AddUpperHallways(levels, spareHallways, upperLevelCount, roomSettings);
            FitAllStoreys(levels, plan, roomSettings, RequiredMinByType(template));
            return levels;
        }

        private static void DealUpperSlots(List<RoomSlot> slots, List<RoomSlot>[] levels, int upperLevelCount)
        {
            if (upperLevelCount <= 0)
                return;

            var dealt = 0;
            var bathroomIndex = 0;
            foreach (var slot in slots)
            {
                if (slot.Type == RoomType.Bedroom)
                {
                    levels[1 + dealt % upperLevelCount].Add(slot);
                    dealt++;
                    continue;
                }
                if (slot.Type != RoomType.Bathroom)
                    continue;

                bathroomIndex++;
                // Level 0 already took the first bathroom in the first pass.
                if (bathroomIndex == 1)
                    continue;
                levels[1 + dealt % upperLevelCount].Add(slot);
                dealt++;
            }
        }

        private static void AddUpperHallways(List<RoomSlot>[] levels, List<RoomSlot> spareHallways,
            int upperLevelCount, RoomSettings roomSettings)
        {
            var pct = HallwayTargetPct(roomSettings);
            for (var i = 0; i < upperLevelCount; i++)
            {
                if (i < spareHallways.Count)
                    levels[i + 1].Add(spareHallways[i]);
                else
                    levels[i + 1].Add(new RoomSlot(RoomType.Hallway, pct));
            }

            // More template hallways than upper storeys: keep the surplus rather than lose a required room.
            for (var i = upperLevelCount; i < spareHallways.Count; i++)
                levels[0].Add(spareHallways[i]);
        }

        private static int HallwayTargetPct(RoomSettings roomSettings) =>
            roomSettings == null ? 5 : roomSettings.GetConfig(RoomType.Hallway).FloorPercentageMin;

        // Duplicate template entries for one type are alternatives in the checker (it counts rooms by
        // type), so the largest MinCount is the effective building minimum for that type.
        private static Dictionary<RoomType, int> RequiredMinByType(ResidentialHouseTemplate template)
        {
            var required = new Dictionary<RoomType, int>();
            if (template.RequiredRooms == null)
                return required;

            foreach (var entry in template.RequiredRooms)
            {
                var min = Mathf.Max(0, entry.MinCount);
                if (required.TryGetValue(entry.RoomType, out var existing))
                    required[entry.RoomType] = Mathf.Max(existing, min);
                else
                    required[entry.RoomType] = min;
            }
            return required;
        }

        private static void FitAllStoreys(List<RoomSlot>[] levels, GenerationPlan plan,
            RoomSettings roomSettings, Dictionary<RoomType, int> requiredMin)
        {
            var totalCounts = CountSlotsByType(levels);
            for (var level = 0; level < levels.Length; level++)
            {
                var available = AvailableCellsForLevel(plan, level);
                FitStorey(levels[level], level, available, roomSettings, requiredMin, totalCounts);
            }
        }

        private static Dictionary<RoomType, int> CountSlotsByType(List<RoomSlot>[] levels)
        {
            var counts = new Dictionary<RoomType, int>();
            foreach (var level in levels)
            foreach (var slot in level)
            {
                counts.TryGetValue(slot.Type, out var count);
                counts[slot.Type] = count + 1;
            }
            return counts;
        }

        private static int AvailableCellsForLevel(GenerationPlan plan, int level)
        {
            var width = plan.SkyscraperMode ? plan.FloorWidths[level] : plan.Width;
            var depth = plan.SkyscraperMode ? plan.FloorDepths[level] : plan.Depth;
            var blocked = CollectDoorwayBlockedCellsForLevel(
                plan.StairTransitions, plan.SkipUpperLandingFloors, level, width, depth);

            var blockedInBounds = 0;
            foreach (var cell in blocked)
                if (cell.x >= 0 && cell.x < width && cell.y >= 0 && cell.y < depth)
                    blockedInBounds++;
            return width * depth - blockedInBounds;
        }

        private static void FitStorey(List<RoomSlot> slots, int level, int available,
            RoomSettings roomSettings, Dictionary<RoomType, int> requiredMin,
            Dictionary<RoomType, int> totalCounts)
        {
            var wanted = SumMinTiles(slots, roomSettings);
            while (wanted > available)
            {
                var drop = FindDropIndex(slots, level, requiredMin, totalCounts);
                if (drop < 0) return;

                var type = slots[drop].Type;
                Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Storey program L{level}: dropped {type} ({wanted}>{available} cells).");
                slots.RemoveAt(drop);
                totalCounts[type] = totalCounts[type] - 1;
                wanted = SumMinTiles(slots, roomSettings);
            }
        }

        private static int SumMinTiles(List<RoomSlot> slots, RoomSettings roomSettings)
        {
            var sum = 0;
            foreach (var slot in slots)
                sum += Mathf.Max(1, roomSettings != null ? roomSettings.MinTilesFor(slot.Type) : 1);
            return sum;
        }

        private static int FindDropIndex(List<RoomSlot> slots, int level,
            Dictionary<RoomType, int> requiredMin, Dictionary<RoomType, int> totalCounts)
        {
            for (var i = 0; i < slots.Count; i++)
            {
                var type = slots[i].Type;
                if (requiredMin.ContainsKey(type)) continue;
                // A Hallway is the upper storey's circulation spine, not an optional extra.
                if (level > 0 && type == RoomType.Hallway) continue;
                return i;
            }

            for (var i = slots.Count - 1; i >= 0; i--)
            {
                if (slots[i].Type != RoomType.Bedroom) continue;
                totalCounts.TryGetValue(RoomType.Bedroom, out var total);
                requiredMin.TryGetValue(RoomType.Bedroom, out var required);
                if (total > required) return i;
            }

            // Surplus required-type rooms are droppable while the building keeps its minimum elsewhere
            // (typically the second bathroom on a tight upper storey).
            for (var i = slots.Count - 1; i >= 0; i--)
            {
                var type = slots[i].Type;
                if (level > 0 && type == RoomType.Hallway) continue;
                totalCounts.TryGetValue(type, out var total);
                requiredMin.TryGetValue(type, out var required);
                if (total > required) return i;
            }
            return -1;
        }

        private static StoreyCirculationAnchor BuildStoreyCirculationAnchor(GenerationPlan plan, int level,
            int width, int depth, List<RoomSlot> slots, RoomSettings roomSettings)
        {
            var cells = new List<(int ix, int iz)>();
            var upper = level > 0 && AddLandingAnchors(plan.StairTransitions, level, width, depth, cells);
            if (!upper)
                AddFootNeighbourAnchors(plan.StairTransitions, level, width, depth, cells);
            if (cells.Count == 0)
                return null;

            var host = level > 0
                ? PickUpperCirculationHost(slots)
                : PickLowerCirculationHost(slots, roomSettings);
            return host.HasValue ? new StoreyCirculationAnchor(cells, host) : null;
        }

        private static bool AddLandingAnchors(StairTransition[] transitions, int level, int width,
            int depth, List<(int ix, int iz)> cells)
        {
            if (transitions == null) return false;

            var added = false;
            foreach (var tr in transitions)
            {
                if (tr.LowerLevel != level - 1) continue;
                if (!TryGetForwardNeighborCell(tr.Ix, tr.Iz, tr.RotationY, width, depth, out var fx, out var fz))
                    continue;

                var landing = (ix: 2 * tr.Ix - fx, iz: 2 * tr.Iz - fz);
                if (!InGrid(landing.ix, landing.iz, width, depth)) continue;
                AddCell(cells, landing);
                added = true;
            }
            return added;
        }

        private static void AddFootNeighbourAnchors(StairTransition[] transitions, int level, int width,
            int depth, List<(int ix, int iz)> cells)
        {
            if (transitions == null) return;

            foreach (var tr in transitions)
            {
                if (tr.LowerLevel != level) continue;
                if (!TryGetForwardNeighborCell(tr.Ix, tr.Iz, tr.RotationY, width, depth, out var fx, out var fz))
                    continue;

                // Prefer the cell beyond the foot, then the foot's other neighbours.
                var stepX = fx - tr.Ix;
                var stepZ = fz - tr.Iz;
                AddFootNeighbour(cells, fx + stepX, fz + stepZ, tr.Ix, tr.Iz, width, depth);
                foreach (var (dx, dz) in s_NeighbourOffsets)
                    AddFootNeighbour(cells, fx + dx, fz + dz, tr.Ix, tr.Iz, width, depth);
            }
        }

        private static void AddFootNeighbour(List<(int ix, int iz)> cells, int ix, int iz,
            int stairIx, int stairIz, int width, int depth)
        {
            if (!InGrid(ix, iz, width, depth)) return;
            if (ix == stairIx && iz == stairIz) return;
            AddCell(cells, (ix, iz));
        }

        private static void AddCell(List<(int ix, int iz)> cells, (int ix, int iz) cell)
        {
            if (cells.Contains(cell)) return;
            cells.Add(cell);
        }

        private static bool InGrid(int ix, int iz, int width, int depth) =>
            ix >= 0 && ix < width && iz >= 0 && iz < depth;

        private static RoomType? PickUpperCirculationHost(List<RoomSlot> slots)
        {
            if (HasType(slots, RoomType.Hallway)) return RoomType.Hallway;
            if (HasType(slots, RoomType.LivingRoom)) return RoomType.LivingRoom;
            if (HasType(slots, RoomType.Dining)) return RoomType.Dining;
            return null;
        }

        private static RoomType? PickLowerCirculationHost(List<RoomSlot> slots, RoomSettings roomSettings)
        {
            var hostCapable = 0;
            var hallways = 0;
            var livingRooms = 0;
            var diningRooms = 0;
            foreach (var slot in slots)
            {
                if (roomSettings != null && roomSettings.CanHostFrontDoor(slot.Type)) hostCapable++;
                if (slot.Type == RoomType.Hallway) hallways++;
                else if (slot.Type == RoomType.LivingRoom) livingRooms++;
                else if (slot.Type == RoomType.Dining) diningRooms++;
            }

            // Leave at least one front-door host: the front-door anchor still has to work on level 0.
            if (hallways > 0 && hostCapable > 1) return RoomType.Hallway;
            if (livingRooms > 0 && hostCapable > 1) return RoomType.LivingRoom;
            if (diningRooms > 0) return RoomType.Dining;
            return null;
        }

        private static bool HasType(List<RoomSlot> slots, RoomType type)
        {
            foreach (var slot in slots)
                if (slot.Type == type)
                    return true;
            return false;
        }

        private static bool IsCirculationHost(RoomType type, RoomType? circulationHost) =>
            circulationHost.HasValue && type == circulationHost.Value;

        // A stair landing touches the stair hole, so a 1×2 Hallway seed can be unable to cover the
        // landing without also covering the blocked stair cell. Try the swapped aspect and a single
        // cell before abandoning the anchor; flood fill grows a one-cell seed afterwards.
        private static (int w, int d) ChooseCirculationHostDim((int w, int d) dim, bool[,] occupied,
            List<(int ix, int iz)> cells, int gridWidth, int gridDepth)
        {
            if (CanPlaceCirculationAnchor(dim, occupied, cells, gridWidth, gridDepth))
                return dim;

            var swapped = (w: dim.d, d: dim.w);
            if (CanPlaceCirculationAnchor(swapped, occupied, cells, gridWidth, gridDepth))
                return swapped;

            var single = (w: 1, d: 1);
            if (CanPlaceCirculationAnchor(single, occupied, cells, gridWidth, gridDepth))
                return single;
            return dim;
        }

        private static bool CanPlaceCirculationAnchor((int w, int d) dim, bool[,] occupied,
            List<(int ix, int iz)> cells, int gridWidth, int gridDepth)
        {
            if (cells == null) return false;

            foreach (var cell in cells)
            {
                for (var ox = 0; ox < dim.w; ox++)
                for (var oz = 0; oz < dim.d; oz++)
                {
                    var ix = cell.ix - ox;
                    var iz = cell.iz - oz;
                    if (ix < 0 || iz < 0 || ix + dim.w > gridWidth || iz + dim.d > gridDepth) continue;
                    if (IsRectFree(occupied, ix, iz, dim.w, dim.d, gridWidth, gridDepth))
                        return true;
                }
            }
            return false;
        }

        // Ordered anchor search: the foot's beyond-cell is tried before its side neighbours, which is
        // why this cannot reuse TryPlaceAnchoredRoom.
        private static Vector2Int TryPlaceCirculationAnchor(bool[,] occupied,
            List<(int ix, int iz)> cells, (int w, int d) dim, int gridWidth, int gridDepth)
        {
            if (cells == null)
                return new Vector2Int(-1, -1);

            foreach (var cell in cells)
            {
                for (var ox = 0; ox < dim.w; ox++)
                for (var oz = 0; oz < dim.d; oz++)
                {
                    var ix = cell.ix - ox;
                    var iz = cell.iz - oz;
                    if (ix < 0 || iz < 0 || ix + dim.w > gridWidth || iz + dim.d > gridDepth) continue;
                    if (IsRectFree(occupied, ix, iz, dim.w, dim.d, gridWidth, gridDepth))
                        return new Vector2Int(ix, iz);
                }
            }
            return new Vector2Int(-1, -1);
        }

        // Gives each stair foot cell to an adjacent circulation room before the generic blocked-cell
        // claim can hand it to a bedroom or bathroom.
        private static void ClaimStairFootCellsToCirculation(List<RoomRegion> rooms, int[,] roomAt,
            StairTransition[] transitions, int level, int width, int depth, RoomSettings roomSettings)
        {
            if (rooms == null || roomAt == null || transitions == null) return;

            foreach (var tr in transitions)
            {
                if (tr.LowerLevel != level) continue;
                if (!TryGetForwardNeighborCell(tr.Ix, tr.Iz, tr.RotationY, width, depth, out var fx, out var fz))
                    continue;
                ClaimFootCell(rooms, roomAt, fx, fz, width, depth, roomSettings);
            }
        }

        private static void ClaimFootCell(List<RoomRegion> rooms, int[,] roomAt, int ix, int iz,
            int width, int depth, RoomSettings roomSettings)
        {
            if (!InGrid(ix, iz, width, depth) || roomAt[ix, iz] >= 0) return;

            var fallback = -1;
            foreach (var type in new[] { RoomType.Hallway, RoomType.LivingRoom, RoomType.Dining })
            {
                foreach (var (dx, dz) in s_NeighbourOffsets)
                {
                    var nx = ix + dx;
                    var nz = iz + dz;
                    if (!InGrid(nx, nz, width, depth)) continue;

                    var room = roomAt[nx, nz];
                    if (room < 0 || rooms[room].RoomType != type) continue;
                    if (!ClaimBreaksAvoidRule(rooms, roomAt, new Vector2Int(ix, iz), room, width, depth, roomSettings))
                    {
                        roomAt[ix, iz] = room;
                        return;
                    }
                    if (fallback < 0)
                        fallback = room;
                }
            }
            if (fallback >= 0)
                roomAt[ix, iz] = fallback;
        }
    }
}
#endif
