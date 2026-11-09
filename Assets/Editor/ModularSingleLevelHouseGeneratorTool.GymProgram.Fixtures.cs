#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private const string GymTreadmillKind = "SM_MetalStorageRack_A";
        private const string GymBikeKind = "SM_MetalStorageRack_B";
        private const string GymPowerRackKind = "SM_Racks01 Variant Variant";
        private const string GymBenchKind = "SM_Bench";
        private const string GymDumbbellRackKind = "SM_Racks02 Variant Variant";
        private const string GymRigKind = "SM_Crane01 Variant";
        private const string GymBallRackKind = "SM_RacksBox01 Variant Variant";
        private const string GymPlyoBoxKind = "SM_WoodenBox_A";
        private const string GymMachineKind = "SM_DrillPress Variant";
        private const string GymFoamRollerKind = "SM_Racks03 Variant Variant";
        private const string GymMatKind = "Fabric01_URP Variant";
        private const string GymMirrorKind = "SM_MetalSheet_A";
        private const string GymShelfKind = "Shelf1m_URP Variant";
        private const string GymSpinBikeKind = "SM_Bench02 Variant Variant";
        private const string GymWaterKind = "Sink_094x045x113_Black";
        private const string GymReceptionDeskKind = "SM_Desk";
        private const string GymDeskKind = "Table20";
        private const string GymTableKind = "Table24";
        private const string GymKitchenetteKind = "KitchenOven_066x047x070_White";
        private const string GymFirstAidBedKind = "SM_Bed_A";
        private const string GymCleaningShelfKind = "Shelf2m_URP Variant";
        private const string GymWcKind = "Toilet02";
        private const string GymShowerKind = "ShowerSystem02";
        private const string GymLockerKind = "Locker02Closed_URP Variant";
        private const string GymSinkKind = "WashBasin02";

        /// <summary>The reference fixture cells, using real prefab stand-ins from the shipped palettes.</summary>
        private static List<LargeFixture> PlaceGymFixtures(GenerationContext context, int level,
            List<RoomRegion> rooms, int[,] roomAt)
        {
            var fixtures = new List<LargeFixture>();
            if (level != 0 || context?.Plan == null || context.Plan.Width != 16 || context.Plan.Depth != 11)
                return fixtures;

            AddGymTrainingFloor(fixtures);
            AddGymStudios(fixtures);
            AddGymPublicRooms(fixtures);
            AddGymSupportRooms(fixtures);
            AddGymChangingRooms(fixtures);
            return fixtures;
        }

        private static void AddGymTrainingFloor(List<LargeFixture> fixtures)
        {
            AddGymRun(fixtures, GymTreadmillKind, 0f, 0.4f,
                0, 0, 1, 0, 2, 0, 3, 0, 4, 0);
            AddGymRun(fixtures, GymBikeKind, 0f, 0.4f,
                0, 2, 1, 2, 2, 2, 3, 2);
            AddGymRun(fixtures, GymPowerRackKind, 180f, 0.4f,
                1, 10, 2, 10, 3, 10);
            AddGymRun(fixtures, GymBenchKind, 0f, 0.4f,
                2, 7, 2, 8, 2, 9);
            AddGymRun(fixtures, GymDumbbellRackKind, 90f, 0.4f,
                0, 7, 0, 8);
            AddGymRun(fixtures, GymFoamRollerKind, 90f, 0.4f,
                0, 4, 0, 5);
            AddGymRun(fixtures, GymMatKind, 0f, 0.3f,
                1, 3, 2, 3, 1, 4, 2, 4);
            AddGymRect(fixtures, GymRigKind, 180f, 0.4f, new RectInt(5, 10, 2, 1));
            AddGymRun(fixtures, GymBallRackKind, 180f, 0.4f, 7, 10);
            AddGymRun(fixtures, GymPlyoBoxKind, 0f, 0.4f, 5, 9);

            // x=7 is inside the 0.5-cell approach of the x=8 open seam, so these two machines
            // move into the strength zone's z=6 row (MOVED in the report).
            AddGymRun(fixtures, GymMachineKind, 180f, 0.4f,
                3, 3, 4, 3, 5, 3, 6, 3,
                3, 5, 4, 5, 5, 5, 6, 5,
                5, 6, 6, 6);
        }

        private static void AddGymStudios(List<LargeFixture> fixtures)
        {
            AddGymRun(fixtures, GymMirrorKind, 180f, 0.3f, 8, 10, 9, 10, 10, 10);
            AddGymRun(fixtures, GymMatKind, 180f, 0.3f,
                9, 8, 10, 8, 11, 8,
                8, 9, 9, 9, 10, 9, 11, 9);
            AddGymRun(fixtures, GymSpinBikeKind, 0f, 0.4f,
                9, 7, 10, 7, 11, 7,
                10, 6, 11, 6,
                9, 5, 10, 5, 11, 5);
        }

        private static void AddGymPublicRooms(List<LargeFixture> fixtures)
        {
            AddGymRun(fixtures, GymWaterKind, 180f, 0.4f, 10, 4);
            AddGymRun(fixtures, GymBenchKind, 180f, 0.4f, 11, 4);
            AddGymRect(fixtures, GymReceptionDeskKind, 0f, 0.5f, new RectInt(5, 0, 2, 1));
            AddGymRun(fixtures, GymDeskKind, 0f, 0.4f, 10, 0);
            AddGymRun(fixtures, GymBenchKind, 0f, 0.4f, 10, 1);
        }

        private static void AddGymSupportRooms(List<LargeFixture> fixtures)
        {
            AddGymRun(fixtures, GymDeskKind, 0f, 0.4f, 11, 0);
            AddGymRun(fixtures, GymTableKind, 0f, 0.4f, 14, 0);
            AddGymRect(fixtures, GymKitchenetteKind, 270f, 0.4f, new RectInt(15, 0, 1, 2));
            AddGymRun(fixtures, GymFirstAidBedKind, 180f, 0.4f, 13, 0);
            AddGymRun(fixtures, GymCleaningShelfKind, 180f, 0.4f, 12, 3);
            AddGymRun(fixtures, GymShelfKind, 180f, 0.4f, 14, 3);
            AddGymRun(fixtures, GymWcKind, 270f, 0.4f, 15, 4);
            AddGymRun(fixtures, GymSinkKind, 180f, 0.4f, 14, 4);
        }

        private static void AddGymChangingRooms(List<LargeFixture> fixtures)
        {
            AddGymChangingRoom(fixtures, 5);
            AddGymChangingRoom(fixtures, 8);
        }

        private static void AddGymChangingRoom(List<LargeFixture> fixtures, int z)
        {
            AddGymRun(fixtures, GymShowerKind, 180f, 0.4f,
                13, z + 2, 14, z + 2, 15, z + 2);
            AddGymRun(fixtures, GymLockerKind, 90f, 0.4f, 13, z);
            AddGymRun(fixtures, GymBenchKind, 0f, 0.4f, 14, z + 1);
            AddGymRun(fixtures, GymSinkKind, 0f, 0.4f, 14, z);
            AddGymRun(fixtures, GymWcKind, 270f, 0.4f, 15, z, 15, z + 1);
        }

        private static void AddGymRun(List<LargeFixture> into, string kind, float yaw, float depthCells,
            params int[] cells)
        {
            for (var i = 0; i + 1 < cells.Length; i += 2)
                into.Add(new LargeFixture(new RectInt(cells[i], cells[i + 1], 1, 1), kind, yaw, depthCells));
        }

        private static void AddGymRect(List<LargeFixture> into, string kind, float yaw, float depthCells,
            RectInt cells)
        {
            into.Add(new LargeFixture(cells, kind, yaw, depthCells));
        }
    }
}
#endif
