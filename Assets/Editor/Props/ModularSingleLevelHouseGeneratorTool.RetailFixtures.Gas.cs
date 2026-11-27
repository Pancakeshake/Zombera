#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>A kind's storefront-window rule over one perimeter ring segment.</summary>
        private delegate bool RetailWindowRule(GenerationPlan plan, int level, int segmentIndex,
            int levelWidth, int levelDepth);

        private static readonly Dictionary<string, RetailKind> RetailKinds = new(StringComparer.Ordinal)
        {
            ["Gas Station"] = new("gas-station", CityDistrictType.Commercial,
                WantsStorefrontWindow, BuildGasPlan),
            ["Pharmacy"] = new("pharmacy", CityDistrictType.Commercial,
                WantsPharmacyStorefrontWindow, BuildPharmacyPlan), // pharmacy dispatch
            ["Restaurant"] = new("restaurant", CityDistrictType.Commercial,
                RestaurantWindows, _ => new RetailFixturePlan()), // restaurant dispatch
            ["Gym"] = new("gym", CityDistrictType.Commercial,
                GymWindows, _ => new RetailFixturePlan()), // gym dispatch
            ["Gun Store"] = new("gun-store", CityDistrictType.Commercial,
                WantsStorefrontWindow, BuildGunStorePlan),
            ["Hardware Store"] = new("hardware-store", CityDistrictType.Commercial,
                WantsHardwareWindow, BuildHardwarePlan), // hardware-store dispatch
            ["Hotel"] = new("hotel", CityDistrictType.CityCore, null, BuildHotelPlan), // hotel dispatch
            [OfficeDisplayName] = new("office", CityDistrictType.CityCore, OfficeWindows, _ => new RetailFixturePlan()), // office-building dispatch
            ["Library"] = new("library", CityDistrictType.CityCore,
                LibraryWindowSegment, _ => new RetailFixturePlan()) // library dispatch
        };

        private static readonly RetailPrefab GasChiller = new("GasChiller",
            "Refrigerator_093x093x185_White",
            "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Refrigerator_093x093x185_White.prefab",
            "cd4199ccc375bdf448a3657265959402", 0.3f, 0.3f, 0.3055f);

        private static readonly RetailPrefab GasGondola = new("GasGondola", "Shelf3m_URP Variant",
            "Assets/02_Shared/Prefabs/Props Library/Shelves/Shelf3m_URP Variant.prefab",
            "fd31aa4274dea0c4cbc6f32378f1ac17", 0.5f, 1.7f, 0f);

        private static readonly RetailPrefab GasCheckout = new("GasCheckout", "SM_Desk",
            "Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Prefabs/SM_Desk.prefab",
            "b7052a38bd42d7b429593bf311e2225c", 0.75f, 0.2f, 0f);

        private static readonly RetailPrefab GasCounter = new("GasCoffeeCounter",
            "CabinetBase_E01_042x060x092_White",
            "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_E01_042x060x092_White.prefab",
            "fec02892bb3e93843861d4933d9e6abc", 0.2f, 0.6f, 0.6f);

        private static readonly RetailPrefab GasTable = new("GasTable", "Table20",
            "Assets/02_Shared/Prefabs/Props Library/Tables/Table20.prefab",
            "6d93daa4a577dbd45802498b5f3f5322", 0.4f, 0.4f, 0f);

        private static readonly RetailPrefab GasChair = new("GasChair", "Chair04",
            "Assets/02_Shared/Prefabs/Props Library/Chairs/Chair04.prefab",
            "f67dcd098116f564e9254a36dabc3092", 0.2f, 0.2f, 0f);

        internal static string RetailKindFor(ResidentialHouseTemplate template) =>
            !UsesPharmacyProgram(template) && !UsesGasStationProgram(template) && !UsesHardwareStoreProgram(template) &&
            !UsesHotelProgram(template) &&
            TryRetailKindFor(template, out var kind) ? kind.Kind : null;

        internal static string RetailKindForDisplayName(string displayName) =>
            displayName != null && RetailKinds.TryGetValue(displayName, out var kind) ? kind.Kind : null;

        internal static bool UsesRetailFixtures(ResidentialHouseTemplate template) =>
            RetailKindFor(template) != null;

        private static RetailWindowRule WindowRuleFor(ResidentialHouseTemplate template) =>
            UsesPostOfficeProgram(template) ? PostOfficeWindowRule : // post-office dispatch
            UsesSupermarketProgram(template) ? WantsStorefrontWindow : // supermarket dispatch
            TryRetailKindFor(template, out var kind) ? kind.Windows : null;

        private static RetailWindowRule WindowRuleFor(string displayName) =>
            IsPostOfficeDisplayName(displayName) ? PostOfficeWindowRule : // post-office dispatch
            displayName == SupermarketDisplayName ? WantsStorefrontWindow : // supermarket dispatch
            displayName != null && RetailKinds.TryGetValue(displayName, out var kind) ? kind.Windows : null;

        private static bool TryRetailKindFor(ResidentialHouseTemplate template, out RetailKind kind)
        {
            kind = default;
            return template != null && template.DisplayName != null &&
                   RetailKinds.TryGetValue(template.DisplayName, out kind) &&
                   template.LotType == kind.LotType;
        }

        /// <summary>Front windows only, over the retail fronts and never on a door.</summary>
        private static bool WantsStorefrontWindow(GenerationPlan plan, int level, int segmentIndex,
            int levelWidth, int levelDepth)
        {
            if (level != 0 || segmentIndex < 0 || segmentIndex >= levelWidth)
                return false;

            foreach (var floor in plan.FloorRoomPlans)
            {
                if (floor.Level != 0 || floor.RoomAt == null)
                    continue;
                var room = floor.RoomAt[segmentIndex, 0];
                if (room < 0 || room >= floor.Rooms.Count)
                    return false;
                var type = floor.Rooms[room].RoomType;
                return type == RoomType.SalesFloor || type == RoomType.CommercialKitchen;
            }

            return false;
        }

        internal static RetailFixturePlan BuildPlan(string kind, IReadOnlyList<RetailRoomRect> rooms)
        {
            if (kind == null || rooms == null)
                return new RetailFixturePlan();
            foreach (var entry in RetailKinds.Values)
                if (entry.Kind == kind)
                    return entry.Layout(rooms);
            return new RetailFixturePlan();
        }

        private static RetailFixturePlan BuildGasPlan(IReadOnlyList<RetailRoomRect> rooms)
        {
            if (!TryFindRetailRoom(rooms, RoomType.SalesFloor, out var salesFloor) ||
                !TryFindRetailRoom(rooms, RoomType.CommercialKitchen, out var coffee))
                return new RetailFixturePlan();

            var plan = new RetailFixturePlan();
            var builder = new RetailFixtureBuilder(GasGondola, GasTable, GasChair);

            plan.Placements.AddRange(builder.PlaceWallCases(salesFloor, RetailFixtureWall.North,
                4f, 9.5f, GasChiller));

            var gondolaZone = new RetailRoomRect(RoomType.SalesFloor, 4f, 1.6f, 9.5f, 3.3f);
            plan.Placements.AddRange(builder.PlaceGondolaRuns(gondolaZone, 3, 1.7f,
                RetailFixtureAxis.Z, new[] { 5.4f, 7f, 8.7f }));

            plan.Placements.AddRange(builder.PlaceCheckouts(salesFloor, 4, RetailFixtureWall.South,
                8f, 11f, GasCheckout));

            plan.Placements.AddRange(builder.PlaceWallCounter(coffee, RetailFixtureWall.West,
                new RetailSpan(0.1f, 1.9f), GasCounter));

            var seatZone = new RetailSeatZone(new[] { 1.2f, 2.4f }, 0.5f);
            plan.Placements.AddRange(builder.PlaceSeating(
                new RetailRoomRect(RoomType.CommercialKitchen, 0f, 0f, 3.5f, 1.5f), 2, 2, seatZone));

            AddGasZones(plan);
            return plan;
        }

        private static bool TryFindRetailRoom(IReadOnlyList<RetailRoomRect> rooms, RoomType type,
            out RetailRoomRect room)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Type == type)
                {
                    room = rooms[i];
                    return true;
                }

            room = default;
            return false;
        }

        private static void AddGasZones(RetailFixturePlan plan)
        {
            plan.Zones.Add(new RetailFixtureZone
            {
                Role = "GasChiller",
                Kind = RetailFixtureZoneKind.WallRun,
                XMin = 4f,
                XMax = 9f,
                Anchor = 5.5f,
                Tolerance = 0.5f,
                MinCoverage = 0.7f,
                Axis = RetailFixtureAxis.X
            });
            plan.Zones.Add(new RetailFixtureZone
            {
                Role = "GasGondola",
                Kind = RetailFixtureZoneKind.RunSet,
                Count = 3,
                Centres = new[] { 5.4f, 7f, 8.7f },
                Tolerance = 0.5f,
                Axis = RetailFixtureAxis.Z
            });
            plan.Zones.Add(new RetailFixtureZone
            {
                Role = "GasCheckout",
                Kind = RetailFixtureZoneKind.Checkout,
                XMin = 8f,
                XMax = 11f,
                Anchor = 0f,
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
                XMin = 0f,
                XMax = 3f,
                ZMin = 0f,
                ZMax = 1.5f,
                Count = 2
            });
        }
    }
    /// <summary>Generator-owned entry points used by the prop pass and the lab recorder.</summary>
    internal static class RetailFixtures
    {
        internal static string RetailKindFor(ResidentialHouseTemplate template) =>
            ModularSingleLevelHouseGeneratorTool.RetailKindFor(template);

        internal static string RetailKindForDisplayName(string displayName) =>
            ModularSingleLevelHouseGeneratorTool.RetailKindForDisplayName(displayName);

        internal static bool UsesRetailFixtures(ResidentialHouseTemplate template) =>
            ModularSingleLevelHouseGeneratorTool.UsesRetailFixtures(template);

        internal static RetailFixturePlan BuildPlan(string kind, IReadOnlyList<RetailRoomRect> rooms) =>
            ModularSingleLevelHouseGeneratorTool.BuildPlan(kind, rooms);

        /// <summary>
        ///     Index into <paramref name="rooms"/> of the room that holds this placement's centre, or -1.
        ///     Bounds are half-open: [X0-0.5, X1) because X0 is the first cell centre, so the room's real
        ///     near face is half a cell before it. A centre exactly on a shared face belongs to the room
        ///     that starts there and to exactly one room. The first match wins if rects overlap. Placement
        ///     X/Z are world units (cells * 3); the room rects are cell units, so the centre is divided by
        ///     <see cref="RetailFixtureBuilder.CellSize"/>.
        /// </summary>
        internal static int RoomIndexForPlacement(IReadOnlyList<RetailRoomRect> rooms,
            in RetailFixturePlacement placement)
        {
            if (rooms == null)
                return -1;

            var x = placement.X / RetailFixtureBuilder.CellSize;
            var z = placement.Z / RetailFixtureBuilder.CellSize;
            for (var i = 0; i < rooms.Count; i++)
            {
                var room = rooms[i];
                if (room.Type != placement.RoomType)
                    continue;
                if (x >= room.X0 - 0.5f && x < room.X1 && z >= room.Z0 - 0.5f && z < room.Z1)
                    return i;
            }

            return -1;
        }
    }
}
#endif
