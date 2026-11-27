// Routes named industrial rooms and translates their authored fixture envelopes into room space.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static string IndustrialRoomUse(string building, string name, string type) =>
            (building, name, type) switch
            {
                ("warehouse", "Warehouse floor", _) => "WarehouseFloor",
                ("factory", "Production hall", _) => "FactoryFloor",
                ("factory", "Receiving" or "Dispatch", _) => "IndustrialDock",
                (_, "Cart / pallet store" or "Staging", _) => "IndustrialStaging",
                (_, "Packing", _) => "IndustrialPacking",
                (_, "Equipment charging", _) => "IndustrialCharging",
                (_, _, "LockerRoom") => "IndustrialLocker",
                (_, _, "Reception") => "IndustrialReception",
                (_, _, "Storage" or "Stockroom") => "IndustrialStore",
                (_, _, "Workshop" or "Laboratory") => "IndustrialWorkshop",
                (_, _, "Briefing") => "ConferenceRoom",
                _ => type,
            };

        private static IReadOnlyList<(string Kind, Rect Bounds, float Yaw)> IndustrialFixtureAreas(
            GenerationContext context, RoomScan.RoomCandidate room, string use)
        {
            if (use is not ("WarehouseFloor" or "FactoryFloor") || context.Plan.LargeFixtures == null ||
                !context.Plan.LargeFixtures.TryGetValue(room.Volume.floorIndex, out var fixtures))
                return null;

            var offset = GetFloorOriginOffset(context, room.Volume.floorIndex);
            var origin = new Vector2(offset.x - room.Interior.xMin, offset.z - room.Interior.yMin);
            var areas = new List<(string Kind, Rect Bounds, float Yaw)>(fixtures.Count);
            foreach (var fixture in fixtures)
            {
                var cells = fixture.Cells;
                areas.Add((fixture.Kind, new Rect(origin.x + (cells.x - .5f) * CellSize,
                    origin.y + (cells.y - .5f) * CellSize, cells.width * CellSize, cells.height * CellSize),
                    fixture.Yaw));
            }
            return areas;
        }
    }
}
#endif
