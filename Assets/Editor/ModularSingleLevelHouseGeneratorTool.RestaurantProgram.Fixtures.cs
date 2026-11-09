#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private const string RsBoothKind = "SM_Bench";
        private const string RsWaitingBenchKind = "SM_Bench01 Variant Variant";
        private const string RsTable4Kind = "Table20";
        private const string RsTable6Kind = "Table24";
        private const string RsTable2Kind = "Table25";
        private const string RsLongTableKind = "Table11 Variant";
        private const string RsHostStandKind = "SM_Desk";
        private const string RsServiceCounterKind = "CabinetBase_E01_042x060x092_White";
        private const string RsCookingLineKind = "KitchenOven_066x047x070_White";
        private const string RsPrepIslandKind = "CabinetBase_E03_042x060x092_White";
        private const string RsPassCounterKind = "CabinetBase_E04_042x060x092_White";
        private const string RsPrepBenchKind = "CabinetBase_ECorner01_078x078x092_White";
        private const string RsBarCounterKind = "CabinetBase_E02_042x060x092_White";
        private const string RsBackBarKind = "Shelf3m_URP Variant";
        private const string RsStoolKind = "SM_Bar_Stool";
        private const string RsArmchairKind = "SM_Chair_A Variant";
        private const string RsShelfKind = "Shelf1m_URP Variant";
        private const string RsWashLineKind = "Sink_094x045x113_Black";
        private const string RsLockerRunKind = "Locker01Closed_URP Variant";
        private const string RsDeskKind = "Table43";

        /// <summary>The reference fixture cells, using real prefab names from the shipped prop palettes.</summary>
        private static List<LargeFixture> PlaceRestaurantFixtures(GenerationContext context, int level,
            List<RoomRegion> rooms, int[,] roomAt)
        {
            var fixtures = new List<LargeFixture>();
            if (level != 0 || context?.Plan == null || context.Plan.Width != 14 || context.Plan.Depth != 12)
                return fixtures;

            AddRestaurantFrontOfHouse(fixtures);
            AddRestaurantKitchen(fixtures);
            AddRestaurantBackOfHouse(fixtures);
            AddRestaurantBar(fixtures);
            return fixtures;
        }

        private static void AddRestaurantFrontOfHouse(List<LargeFixture> fixtures)
        {
            PlaceBooths(fixtures, RsBoothKind, 0f, 0.4f,
                new RectInt(0, 3, 1, 1), new RectInt(0, 4, 1, 1),
                new RectInt(0, 5, 1, 1), new RectInt(0, 6, 1, 1));
            PlaceTableGrid(fixtures, RsTable4Kind, 0f, 0.4f,
                new RectInt(1, 3, 1, 1), new RectInt(3, 3, 1, 1), new RectInt(6, 3, 1, 1),
                new RectInt(1, 4, 1, 1), new RectInt(3, 4, 1, 1), new RectInt(6, 4, 1, 1),
                new RectInt(1, 5, 1, 1), new RectInt(4, 4, 1, 1));
            PlaceTableGrid(fixtures, RsTable6Kind, 0f, 0.4f,
                new RectInt(5, 5, 1, 1), new RectInt(6, 5, 1, 1));
            PlaceTableGrid(fixtures, RsTable2Kind, 0f, 0.4f, new RectInt(8, 1, 1, 1));
            fixtures.Add(new LargeFixture(new RectInt(0, 0, 2, 1), RsLongTableKind, 0f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(4, 1, 1, 1), RsHostStandKind, 0f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(6, 1, 1, 1), RsWaitingBenchKind, 0f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(4, 7, 1, 1), RsServiceCounterKind, 270f, 0.4f));
        }

        private static void AddRestaurantKitchen(List<LargeFixture> fixtures)
        {
            fixtures.Add(new LargeFixture(new RectInt(4, 11, 5, 1), RsCookingLineKind, 180f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(5, 9, 3, 1), RsPrepIslandKind, 0f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(5, 7, 2, 1), RsPassCounterKind, 0f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(3, 8, 1, 1), RsPrepBenchKind, 0f, 0.4f));
        }

        private static void AddRestaurantBackOfHouse(List<LargeFixture> fixtures)
        {
            fixtures.Add(new LargeFixture(new RectInt(0, 10, 1, 1), RsShelfKind, 90f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(0, 9, 1, 1), RsShelfKind, 90f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(0, 8, 1, 1), RsShelfKind, 90f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(11, 11, 3, 1), RsWashLineKind, 180f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(9, 7, 3, 1), RsLockerRunKind, 0f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(12, 7, 2, 1), RsDeskKind, 0f, 0.4f));
        }

        private static void AddRestaurantBar(List<LargeFixture> fixtures)
        {
            // Column 8 is the dining arch, (10,2) the terrace door: both stay clear.
            PlaceBarCounter(fixtures, RsBarCounterKind, 0f, 0.4f, new RectInt(9, 3, 1, 1));
            PlaceBarCounter(fixtures, RsStoolKind, 0f, 0.4f,
                new RectInt(9, 2, 1, 1), new RectInt(9, 4, 1, 1), new RectInt(10, 3, 1, 1),
                new RectInt(10, 4, 1, 1));
        }

        /// <summary>Freestanding tables, one prefab per cell; the prefab kind is the caller's.</summary>
        private static void PlaceTableGrid(List<LargeFixture> into, string kind, float yaw, float depthCells,
            params RectInt[] cells)
        {
            foreach (var cell in cells)
                into.Add(new LargeFixture(cell, kind, yaw, depthCells));
        }

        /// <summary>A row of booths along a wall; the prefab kind is the caller's.</summary>
        private static void PlaceBooths(List<LargeFixture> into, string kind, float yaw, float depthCells,
            params RectInt[] cells)
        {
            foreach (var cell in cells)
                into.Add(new LargeFixture(cell, kind, yaw, depthCells));
        }

        /// <summary>A bar or counter run; the prefab kind is the caller's.</summary>
        private static void PlaceBarCounter(List<LargeFixture> into, string kind, float yaw, float depthCells,
            params RectInt[] cells)
        {
            foreach (var cell in cells)
                into.Add(new LargeFixture(cell, kind, yaw, depthCells));
        }
    }
}
#endif
