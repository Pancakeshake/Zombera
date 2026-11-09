#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>How a reference fixture rect becomes retail placements.</summary>
        private enum HardwarePlaceMode
        {
            WholeCellRun,
            Checkout,
            CounterRun,
            TableRun
        }

        // Wall-adjacent row edges pull 0.06 m in so they clear the lab's 0.05 m room inset.
        private const float WallClearanceCells = 0.06f / RetailFixtureBuilder.CellSize;

        private readonly struct HardwareFixtureRow
        {
            internal readonly HardwarePlaceMode Mode;
            internal readonly RetailPrefab Prefab;
            internal readonly float X0;
            internal readonly float Z0;
            internal readonly float X1;
            internal readonly float Z1;

            internal HardwareFixtureRow(HardwarePlaceMode mode, RetailPrefab prefab,
                float x0, float z0, float x1, float z1)
            {
                Mode = mode;
                Prefab = prefab;
                X0 = x0;
                Z0 = z0;
                X1 = x1;
                Z1 = z1;
            }
        }

        /// <summary>The approved fixture rects, converted to retail placements by the table's mode.</summary>
        private static HardwareFixtureRow[] HardwareFixtureRows() => new HardwareFixtureRow[]
        {
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 6f, 5f, 9.4f, 5.3f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 11f, 5f, 14.4f, 5.3f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 6f, 6.7f, 9.4f, 7f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 11f, 6.7f, 14.4f, 7f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 6f, 8.4f, 9.4f, 8.7f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 11f, 8.4f, 14.4f, 8.7f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 6f, 10.1f, 9.4f, 10.4f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 11f, 10.1f, 14.4f, 10.4f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 6f, 11.8f, 9.4f, 12.1f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 11f, 11.8f, 14.4f, 12.1f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 7.5f, 3.9f, 10.5f, 4.2f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 11.5f, 3.9f, 15f, 4.2f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 5f, 4f, 5.3f, 5f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 5f, 6f, 5.3f, 13.6f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 5.3f, 13.7f, 7f, 14f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 8f, 13.7f, 15f, 14f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 18.7f, 4f, 19f, 7f),
            new(HardwarePlaceMode.Checkout, GasCheckout, 8.2f, 2.2f, 8.6f, 3.3f),
            new(HardwarePlaceMode.Checkout, GasCheckout, 9.8f, 2.2f, 10.2f, 3.3f),
            new(HardwarePlaceMode.Checkout, GasCheckout, 11.4f, 2.2f, 11.8f, 3.3f),
            new(HardwarePlaceMode.CounterRun, GasCounter, 13.4f, 2.3f, 15.4f, 3f),
            new(HardwarePlaceMode.CounterRun, GasCounter, 17f, 9f, 19f, 9.3f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 16.1f, 10.2f, 16.4f, 13.8f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 17f, 13.6f, 18.9f, 13.9f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 18.6f, 10.2f, 18.9f, 13.4f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 0.2f, 10f, 2.8f, 12.4f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 0.2f, 7f, 2.8f, 9.4f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 0.2f, 4f, 2.8f, 6.4f),
            new(HardwarePlaceMode.TableRun, GasTable, 19.6f, 4f, 21f, 5f),
            new(HardwarePlaceMode.TableRun, GasTable, 19.6f, 6.5f, 21f, 7.5f),
            new(HardwarePlaceMode.TableRun, GasTable, 19.6f, 9f, 21f, 10f),
            new(HardwarePlaceMode.TableRun, GasTable, 21.6f, 4f, 23f, 5f),
            new(HardwarePlaceMode.TableRun, GasTable, 21.6f, 6.5f, 23f, 7.5f),
            new(HardwarePlaceMode.TableRun, GasTable, 21.6f, 9f, 23f, 10f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 23.6f, 3f, 23.9f, 9f),
            new(HardwarePlaceMode.WholeCellRun, GasGondola, 21.8f, 11f, 23f, 12.5f)
        };

        /// <summary>Front windows on the sales/entry frontage only; yard and cut cells get none.</summary>
        private static bool WantsHardwareWindow(GenerationPlan plan, int level, int segmentIndex,
            int levelWidth, int levelDepth)
        {
            if (level != 0 || segmentIndex < 0 || segmentIndex >= levelWidth)
                return false;
            if (plan.GroundDoorIndices.Contains(segmentIndex))
                return false;

            foreach (var floor in plan.FloorRoomPlans)
            {
                if (floor.Level != 0 || floor.RoomAt == null)
                    continue;
                var room = floor.RoomAt[segmentIndex, 0];
                if (room < 0 || room >= floor.Rooms.Count)
                    return false;
                var type = floor.Rooms[room].RoomType;
                return type == RoomType.SalesFloor || type == RoomType.Reception || type == RoomType.Entry;
            }

            return false;
        }

        private static RetailFixturePlan BuildHardwarePlan(IReadOnlyList<RetailRoomRect> rooms)
        {
            var plan = new RetailFixturePlan();
            if (!TryFindRetailRoom(rooms, RoomType.Yard, out _) ||
                !TryFindRetailRoom(rooms, RoomType.SalesFloor, out _) ||
                !TryFindRetailRoom(rooms, RoomType.Reception, out _) ||
                !TryFindRetailRoom(rooms, RoomType.Workshop, out _) ||
                !TryFindRetailRoom(rooms, RoomType.Entry, out _))
                return plan;

            foreach (var row in HardwareFixtureRows())
                AddHardwarePlacements(plan, rooms, row);
            return plan;
        }

        private static void AddHardwarePlacements(RetailFixturePlan plan,
            IReadOnlyList<RetailRoomRect> rooms, in HardwareFixtureRow row)
        {
            var x0 = InsetCellEdge(row.X0, false);
            var x1 = InsetCellEdge(row.X1, true);
            var z0 = InsetCellEdge(row.Z0, false);
            var z1 = InsetCellEdge(row.Z1, true);
            if (row.Mode == HardwarePlaceMode.Checkout)
            {
                AddHardwarePlacement(plan, rooms, row.Prefab, x0, z0, x1, z1);
                return;
            }

            var longX = x1 - x0 >= z1 - z0;
            var length = longX ? x1 - x0 : z1 - z0;
            var stride = row.Mode == HardwarePlaceMode.WholeCellRun
                ? 1f
                : row.Mode == HardwarePlaceMode.CounterRun || row.Mode == HardwarePlaceMode.TableRun
                    ? row.Prefab.Width
                    : 0f;
            if (stride <= 0f || length <= 0f)
                return;

            var count = Math.Max(1, (int)Math.Floor(length / stride + 1e-4f));
            var cell = row.Mode == HardwarePlaceMode.WholeCellRun ? length / count : stride;
            var start = (longX ? x0 : z0) + (length - cell * count) * 0.5f;
            for (var i = 0; i < count; i++)
            {
                var a = start + i * cell;
                var b = a + cell;
                if (longX)
                    AddHardwarePlacement(plan, rooms, row.Prefab, a, z0, b, z1);
                else
                    AddHardwarePlacement(plan, rooms, row.Prefab, x0, a, x1, b);
            }
        }

        private static float InsetCellEdge(float value, bool high)
        {
            if (Math.Abs(value - (float)Math.Round(value)) >= 1e-3f)
                return value;
            return value + (high ? -WallClearanceCells : WallClearanceCells);
        }

        private static void AddHardwarePlacement(RetailFixturePlan plan, IReadOnlyList<RetailRoomRect> rooms,
            RetailPrefab prefab, float x0, float z0, float x1, float z1)
        {
            // Fixture rows are cell-edge rects; the retail frame is cell-centre.
            x0 -= 0.5f; z0 -= 0.5f; x1 -= 0.5f; z1 -= 0.5f;
            var type = HardwareRoomTypeAt(rooms, (x0 + x1) * 0.5f, (z0 + z1) * 0.5f);
            plan.Placements.Add(new RetailFixturePlacement(prefab, type,
                x0 * RetailFixtureBuilder.CellSize, z0 * RetailFixtureBuilder.CellSize,
                x1 * RetailFixtureBuilder.CellSize, z1 * RetailFixtureBuilder.CellSize));
        }

        private static RoomType HardwareRoomTypeAt(IReadOnlyList<RetailRoomRect> rooms, float x, float z)
        {
            if (rooms != null)
                foreach (var room in rooms)
                    if (x >= room.X0 - 0.5f && x < room.X1 && z >= room.Z0 - 0.5f && z < room.Z1)
                        return room.Type;
            return RoomType.SalesFloor;
        }
    }
}
#endif
