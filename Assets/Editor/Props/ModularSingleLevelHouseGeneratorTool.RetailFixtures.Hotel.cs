#if UNITY_EDITOR
using System.Collections.Generic;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     Hotel ground-floor fixtures. A floor with no Reception is a guest floor, so it stays bare;
        ///     the three Dining rooms are told apart by position. // hotel dispatch
        /// </summary>
        private static RetailFixturePlan BuildHotelPlan(IReadOnlyList<RetailRoomRect> rooms)
        {
            if (!TryFindRetailRoom(rooms, RoomType.Reception, out var reception) ||
                !TryFindDiningRoom(rooms, 0f, 4f, out var restaurant) ||
                !TryFindDiningRoom(rooms, 0f, 0f, out var bar) ||
                !TryFindDiningRoom(rooms, 15f, 3f, out var breakfast))
                return new RetailFixturePlan();

            var plan = new RetailFixturePlan();
            var builder = new RetailFixtureBuilder(GasGondola, GasTable, GasChair);

            // Clear of the Lobby door cell (6,12); 7.48 keeps the desk inside the room's far-face inset.
            plan.Placements.AddRange(builder.PlaceCheckouts(reception, 1, RetailFixtureWall.South,
                6.73f, 7.48f, GasCheckout));

            foreach (var z in new[] { 4.8f, 5.8f, 6.8f, 7.8f })
                plan.Placements.AddRange(builder.PlaceSeating(restaurant, 1, 2,
                    new RetailSeatZone(new[] { 1f }, z)));

            plan.Placements.AddRange(builder.PlaceWallCounter(bar, RetailFixtureWall.West,
                new RetailSpan(0.1f, 1.9f), GasCounter));
            foreach (var z in new[] { 0.75f, 1.75f })
                plan.Placements.AddRange(builder.PlaceSeating(bar, 1, 2,
                    new RetailSeatZone(new[] { 1f }, z)));

            // The Breakfast door cell is (15,5), so the tables stop at z 4.2.
            foreach (var z in new[] { 3.3f, 4.2f })
                plan.Placements.AddRange(builder.PlaceSeating(breakfast, 1, 2,
                    new RetailSeatZone(new[] { 15f }, z)));

            AddHotelZones(plan);
            return plan;
        }

        private static bool TryFindDiningRoom(IReadOnlyList<RetailRoomRect> rooms, float x0, float z0,
            out RetailRoomRect room)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Type == RoomType.Dining && rooms[i].X0 == x0 && rooms[i].Z0 == z0)
                {
                    room = rooms[i];
                    return true;
                }

            room = default;
            return false;
        }

        /// <summary>Retail-zone data for the reception desk, bar counter and every hotel table.</summary>
        private static void AddHotelZones(RetailFixturePlan plan)
        {
            plan.Zones.Add(new RetailFixtureZone
            {
                Role = "GasCheckout",
                Kind = RetailFixtureZoneKind.Checkout,
                XMin = 6.73f,
                XMax = 7.48f,
                Anchor = 12f,
                Tolerance = 0.1f
            });
            plan.Zones.Add(new RetailFixtureZone
            {
                Role = "GasCoffeeCounter",
                Kind = RetailFixtureZoneKind.WallCounter,
                Anchor = 0f,
                Tolerance = 0.1f
            });
            plan.Zones.Add(new RetailFixtureZone
            {
                Role = "GasTable",
                Kind = RetailFixtureZoneKind.Seating,
                XMin = 0.9f,
                XMax = 15.1f,
                ZMin = 0.65f,
                ZMax = 7.95f,
                Count = 8
            });
        }
    }
}
#endif
