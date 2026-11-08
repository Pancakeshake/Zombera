#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal readonly struct HouseRoomLimit
        {
            internal readonly RoomType Type;
            internal readonly int TargetCount;
            internal readonly int MaxCount;
            internal readonly int MinCells;
            internal readonly int MinSide;

            internal HouseRoomLimit(RoomType type, int targetCount, int maxCount, int minCells, int minSide)
            {
                Type = type;
                TargetCount = targetCount;
                MaxCount = maxCount;
                MinCells = minCells;
                MinSide = minSide;
            }
        }

        // user's program for multi-storey houses (2026-11-08 verdict); user decides
        internal static readonly HouseRoomLimit[] MultiStoreyHouseProgram =
        {
            new HouseRoomLimit(RoomType.Bedroom, 5, 5, 4, 2),
            new HouseRoomLimit(RoomType.LivingRoom, 2, 2, 4, 2),
            new HouseRoomLimit(RoomType.Kitchen, 1, 1, 3, 2),
            new HouseRoomLimit(RoomType.Bathroom, 2, 2, 2, 1),
            new HouseRoomLimit(RoomType.Utility, 1, 1, 1, 1),
            new HouseRoomLimit(RoomType.Dining, 0, 1, 3, 2)
        };

        // LotType is the only category field on ResidentialHouseTemplate; the 4-floor Hospital is
        // LotType.Hospital, so it keeps the old storey split unchanged.
        internal static bool UsesHouseProgram(ResidentialHouseTemplate template) =>
            template != null && template.LotType == CityDistrictType.Residential;

        // Large buildings (hospital, city core, industrial) keep the pre-E storey layout; their owner plans them separately.
        internal static bool UsesStoreySplit(ResidentialHouseTemplate template) =>
            template == null || (template.LotType != CityDistrictType.Hospital
                                 && template.LotType != CityDistrictType.CityCore
                                 && template.LotType != CityDistrictType.Industrial);

        private static List<RoomSlot>[] SplitHouseProgramPerStorey(List<RoomSlot> slots, GenerationPlan plan,
            RoomSettings roomSettings)
        {
            var normalised = NormaliseHouseProgram(slots, roomSettings);
            var levels = new List<RoomSlot>[plan.FloorCount];
            for (var level = 0; level < levels.Length; level++)
                levels[level] = new List<RoomSlot>();

            if (levels.Length < 2)
            {
                levels[0].AddRange(normalised);
                return levels;
            }

            var upperLevelCount = levels.Length - 1;
            var bedrooms = new List<RoomSlot>();
            var extraBathrooms = new List<RoomSlot>();
            var spareHallways = new List<RoomSlot>();
            RoomSlot? secondLiving = null;

            RouteHouseSlots(normalised, levels, bedrooms, extraBathrooms, spareHallways,
                ref secondLiving);

            for (var i = 0; i < bedrooms.Count; i++)
                levels[1 + i % upperLevelCount].Add(bedrooms[i]);

            if (extraBathrooms.Count > 0)
                levels[1].Add(extraBathrooms[0]);

            if (secondLiving.HasValue)
                levels[PickSecondLivingLevel(levels, plan, roomSettings)].Add(secondLiving.Value);

            if (!HasType(levels[0], RoomType.Hallway))
                levels[0].Add(new RoomSlot(RoomType.Hallway, HallwayTargetPct(roomSettings)));
            AddUpperHallways(levels, spareHallways, upperLevelCount, roomSettings);

            FitHouseStoreys(levels, plan, roomSettings);
            return levels;
        }

        private static void RouteHouseSlots(List<RoomSlot> normalised, List<RoomSlot>[] levels,
            List<RoomSlot> bedrooms, List<RoomSlot> extraBathrooms, List<RoomSlot> spareHallways,
            ref RoomSlot? secondLiving)
        {
            var firstBathroom = true;
            var firstHallway = true;
            var firstLiving = true;
            foreach (var slot in normalised)
            {
                if (slot.Type == RoomType.Bedroom)
                {
                    bedrooms.Add(slot);
                    continue;
                }
                if (slot.Type == RoomType.Hallway)
                {
                    RouteFirstHouseRoom(slot, ref firstHallway, levels[0], spareHallways);
                    continue;
                }
                if (slot.Type == RoomType.Bathroom)
                {
                    RouteFirstHouseRoom(slot, ref firstBathroom, levels[0], extraBathrooms);
                    continue;
                }
                if (slot.Type == RoomType.LivingRoom)
                {
                    if (firstLiving)
                    {
                        firstLiving = false;
                        levels[0].Add(slot);
                    }
                    else
                    {
                        secondLiving = slot;
                    }
                    continue;
                }
                levels[0].Add(slot);
            }
        }

        private static void RouteFirstHouseRoom(RoomSlot slot, ref bool first, List<RoomSlot> level0,
            List<RoomSlot> extras)
        {
            if (first)
            {
                first = false;
                level0.Add(slot);
                return;
            }
            extras.Add(slot);
        }

        private static List<RoomSlot> NormaliseHouseProgram(List<RoomSlot> slots, RoomSettings roomSettings)
        {
            var counts = new Dictionary<RoomType, int>();
            var result = new List<RoomSlot>(slots.Count);
            foreach (var slot in slots)
            {
                if (TryGetHouseLimit(slot.Type, out var limit))
                {
                    counts.TryGetValue(slot.Type, out var seen);
                    if (seen >= limit.MaxCount)
                        continue;
                    counts[slot.Type] = seen + 1;
                }
                result.Add(slot);
            }

            foreach (var limit in MultiStoreyHouseProgram)
            {
                if (!FillsToTarget(limit.Type))
                    continue;
                counts.TryGetValue(limit.Type, out var have);
                for (var i = have; i < limit.TargetCount; i++)
                    result.Add(new RoomSlot(limit.Type, HouseTargetPct(limit.Type, roomSettings)));
            }
            return result;
        }

        private static bool FillsToTarget(RoomType type) =>
            type == RoomType.Kitchen || type == RoomType.LivingRoom ||
            type == RoomType.Bathroom || type == RoomType.Utility;

        private static int HouseTargetPct(RoomType type, RoomSettings roomSettings) =>
            roomSettings == null ? 5 : roomSettings.GetConfig(type).FloorPercentageMin;

        internal static bool TryGetHouseLimit(RoomType type, out HouseRoomLimit limit)
        {
            foreach (var candidate in MultiStoreyHouseProgram)
            {
                if (candidate.Type != type) continue;
                limit = candidate;
                return true;
            }
            limit = default;
            return false;
        }

        private static int PickSecondLivingLevel(List<RoomSlot>[] levels, GenerationPlan plan,
            RoomSettings roomSettings)
        {
            var best = 0;
            var bestSpare = AvailableCellsForLevel(plan, 0) - SumEffectiveMinTiles(levels[0], roomSettings);
            for (var level = 1; level < levels.Length; level++)
            {
                var spare = AvailableCellsForLevel(plan, level) - SumEffectiveMinTiles(levels[level], roomSettings);
                if (spare < bestSpare) continue;
                best = level;
                bestSpare = spare;
            }
            return best;
        }

        private static void FitHouseStoreys(List<RoomSlot>[] levels, GenerationPlan plan, RoomSettings roomSettings)
        {
            for (var level = 0; level < levels.Length; level++)
                FitHouseStorey(levels, level, AvailableCellsForLevel(plan, level), roomSettings);
        }

        private static void FitHouseStorey(List<RoomSlot>[] levels, int level, int available,
            RoomSettings roomSettings)
        {
            var slots = levels[level];
            var wanted = SumEffectiveMinTiles(slots, roomSettings);
            while (wanted > available)
            {
                var drop = FindHouseDropIndex(levels, level);
                if (drop < 0)
                {
                    Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Storey program L{level}: still over by " +
                              $"{wanted - available} cells");
                    return;
                }

                var type = slots[drop].Type;
                Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Storey program L{level}: dropped {type} " +
                          $"({wanted}>{available} cells).");
                slots.RemoveAt(drop);
                wanted = SumEffectiveMinTiles(slots, roomSettings);
            }
        }

        private static int FindHouseDropIndex(List<RoomSlot>[] levels, int level)
        {
            var slots = levels[level];

            var index = LastIndex(slots, RoomType.Dining);
            if (index >= 0) return index;

            index = DropSecondOfType(levels, level, RoomType.LivingRoom);
            if (index >= 0) return index;

            index = LastIndex(slots, RoomType.Utility);
            if (index >= 0) return index;

            index = DropBedroomsAbove(levels, slots, 3);
            if (index >= 0) return index;

            index = DropSecondOfType(levels, level, RoomType.Bathroom);
            if (index >= 0) return index;

            return DropBedroomsAbove(levels, slots, 1);
        }

        private static int DropSecondOfType(List<RoomSlot>[] levels, int level, RoomType type)
        {
            if (CountSlots(levels, type) <= 1) return -1;
            var index = LastGlobalIndex(levels, type, out var owner);
            return index >= 0 && owner == level ? index : -1;
        }

        private static int DropBedroomsAbove(List<RoomSlot>[] levels, List<RoomSlot> slots, int floor)
        {
            if (CountSlots(levels, RoomType.Bedroom) <= floor) return -1;
            return LastIndex(slots, RoomType.Bedroom);
        }

        private static int LastIndex(List<RoomSlot> slots, RoomType type)
        {
            for (var i = slots.Count - 1; i >= 0; i--)
                if (slots[i].Type == type)
                    return i;
            return -1;
        }

        private static int LastGlobalIndex(List<RoomSlot>[] levels, RoomType type, out int ownerLevel)
        {
            ownerLevel = -1;
            var found = -1;
            for (var level = 0; level < levels.Length; level++)
            for (var i = 0; i < levels[level].Count; i++)
            {
                if (levels[level][i].Type != type) continue;
                found = i;
                ownerLevel = level;
            }
            return found;
        }

        private static int CountSlots(List<RoomSlot>[] levels, RoomType type)
        {
            var count = 0;
            foreach (var level in levels)
                count += CountSlots(level, type);
            return count;
        }

        private static int CountSlots(List<RoomSlot> slots, RoomType type)
        {
            var count = 0;
            foreach (var slot in slots)
                if (slot.Type == type)
                    count++;
            return count;
        }

        private static int SumEffectiveMinTiles(List<RoomSlot> slots, RoomSettings roomSettings)
        {
            var sum = 0;
            foreach (var slot in slots)
                sum += EffectiveMinCells(slot.Type, roomSettings);
            return sum;
        }

        private static int EffectiveMinCells(RoomType type, RoomSettings roomSettings)
        {
            var min = roomSettings != null ? roomSettings.MinTilesFor(type) : 0;
            if (TryGetHouseLimit(type, out var limit))
                min = Mathf.Max(min, limit.MinCells);
            return Mathf.Max(1, min);
        }

        private static int EffectiveMinSide(RoomType type, RoomSettings roomSettings)
        {
            var min = roomSettings != null ? roomSettings.MinTileSideFor(type) : 1;
            if (TryGetHouseLimit(type, out var limit))
                min = Mathf.Max(min, limit.MinSide);
            return Mathf.Max(1, min);
        }

        // The seed is the minimum rectangle, not the target: flood fill later grows it toward the target.
        private static (int w, int d) HouseSeedDim(RoomType type, int gridWidth, int gridDepth,
            RoomSettings roomSettings)
        {
            var side = EffectiveMinSide(type, roomSettings);
            var cells = EffectiveMinCells(type, roomSettings);
            var longSide = Mathf.Max(1, Mathf.CeilToInt(cells / (float)side));
            return (Mathf.Min(side, gridWidth), Mathf.Min(longSide, gridDepth));
        }

        private static Vector2Int ChooseHouseSeedOrigin(
            RoomSlot slot, (int w, int d) dim, bool[,] occupied, int gridWidth, int gridDepth,
            RoomSettings roomSettings, List<RoomSlot> placedRooms, HashSet<(int ix, int iz)> frontDoorCells,
            int[,] ownerOfCell, List<(int ix, int iz)> circulationCells, RoomType? circulationHost,
            ref bool anchored, ref bool circulationAnchored, out (int w, int d) placedDim)
        {
            placedDim = dim;
            var origin = ChooseSeedOrigin(slot, dim, occupied, gridWidth, gridDepth, roomSettings,
                placedRooms, frontDoorCells, ownerOfCell, circulationCells, circulationHost,
                ref anchored, ref circulationAnchored);
            if (origin.x >= 0 || dim.w == dim.d) return origin;

            var swapped = (w: dim.d, d: dim.w);
            origin = ChooseSeedOrigin(slot, swapped, occupied, gridWidth, gridDepth, roomSettings,
                placedRooms, frontDoorCells, ownerOfCell, circulationCells, circulationHost,
                ref anchored, ref circulationAnchored);
            if (origin.x >= 0) placedDim = swapped;
            return origin;
        }

        private static bool ShouldDropHouseRoom(bool useHouseMinima, RoomType type, int level, int index,
            List<RoomSlot> ordered, Vector2Int origin, (int w, int d) dim)
        {
            if (!useHouseMinima || origin.x >= 0 || !IsDroppableHouseRoom(type, level, index, ordered))
                return false;
            Debug.Log($"[ModularSingleLevelHouseGeneratorTool] House placement L{level}: " +
                      $"dropped {type}: no {dim.w}x{dim.d} free");
            return true;
        }

        private static bool IsDroppableHouseRoom(RoomType type, int level, int index,
            List<RoomSlot> ordered)
        {
            switch (type)
            {
                case RoomType.Dining:
                case RoomType.Utility:
                    return true;
                case RoomType.Bedroom:
                    return HasEarlierType(ordered, index, RoomType.Bedroom);
                case RoomType.LivingRoom:
                    return level > 0 || HasEarlierType(ordered, index, RoomType.LivingRoom);
                case RoomType.Bathroom:
                    return level > 0 || HasEarlierType(ordered, index, RoomType.Bathroom);
                default:
                    return false;
            }
        }

        private static bool HasEarlierType(List<RoomSlot> ordered, int index, RoomType type)
        {
            for (var i = 0; i < index; i++)
                if (ordered[i].Type == type)
                    return true;
            return false;
        }

        private static bool WouldUndercutHouseMinimum(RoomType type, int side,
            RoomSettings roomSettings) =>
            side < EffectiveMinSide(type, roomSettings) ||
            side * side < EffectiveMinCells(type, roomSettings);
    }
}
#endif
