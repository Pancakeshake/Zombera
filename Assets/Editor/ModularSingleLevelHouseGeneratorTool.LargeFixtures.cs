#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>One large-program fixture: plan cells on a level, a prefab name, and its open-side yaw.</summary>
        internal readonly struct LargeFixture
        {
            public readonly RectInt Cells;
            public readonly string Kind;
            /// <summary>0/90/180/270; 0 faces +z and names the fixture's open (customer) side.</summary>
            public readonly float Yaw;
            /// <summary>Share of a cell the prefab is deep, 0..1; less than 1 leaves aisle behind it.</summary>
            public readonly float DepthCells;

            public LargeFixture(RectInt cells, string kind, float yaw, float depthCells = 1f)
            {
                Cells = cells;
                Kind = kind;
                Yaw = yaw;
                DepthCells = depthCells > 0f && depthCells <= 1f ? depthCells : 1f;
            }
        }

        /// <summary>Cell shift for a fixture's true depth: opposite its yaw, half the leftover cell.</summary>
        internal static Vector3 FixtureDepthOffset(float yaw, float depthCells)
        {
            var shift = (1f - depthCells) / 2f * CellSize;
            switch (Mathf.RoundToInt(Mathf.Repeat(yaw, 360f) / 90f) % 4)
            {
                case 0: return new Vector3(0f, 0f, -shift);
                case 1: return new Vector3(-shift, 0f, 0f);
                case 2: return new Vector3(0f, 0f, shift);
                default: return new Vector3(shift, 0f, 0f);
            }
        }

        /// <summary>Lab-only hook: a level's fixtures, null in production.</summary>
        private static Func<GenerationPlan, int, List<LargeFixture>> LabFixturesOverride;

        /// <summary>Per-type dispatcher for the large-program fixtures. Default is none.</summary>
        private static List<LargeFixture> PlaceLargeProgramFixtures(GenerationContext context, int level,
            List<RoomRegion> rooms, int[,] roomAt)
        {
            var overridden = LabFixturesOverride?.Invoke(context.Plan, level);
            if (overridden != null)
                return overridden;
            if (UsesBankProgram(context.ActiveTemplate))
                return PlaceBankFixtures(context, level, rooms, roomAt); // bank dispatch
            if (UsesWarehouseProgram(context.ActiveTemplate)) return WarehouseFixtures(level); // warehouse dispatch
            if (UsesFactoryProgram(context.ActiveTemplate)) // factory dispatch
                return FactoryFixtures(level);
            if (UsesRestaurantProgram(context.ActiveTemplate))
                return PlaceRestaurantFixtures(context, level, rooms, roomAt); // restaurant dispatch
            if (UsesPostOfficeProgram(context.ActiveTemplate))
                return PlacePostOfficeFixtures(context, level, rooms, roomAt); // post-office dispatch
            if (UsesSupermarketProgram(context.ActiveTemplate))
                return PlaceSupermarketFixtures(context, level, rooms, roomAt); // supermarket dispatch
            if (UsesGymProgram(context.ActiveTemplate))
                return PlaceGymFixtures(context, level, rooms, roomAt); // gym dispatch
            if (UsesGunStoreProgram(context.ActiveTemplate))
                return GunStoreFixtures(level); // gun-store dispatch
            if (UsesOfficeProgram(context.ActiveTemplate))
                return OfficeFixtures(context, level, rooms, roomAt); // office-building dispatch
            if (UsesLibraryProgram(context.ActiveTemplate))
                return LibraryFixtures(level); // library dispatch
            if (UsesChurchProgram(context.ActiveTemplate))
                return PlaceChurchFixtures(context, level, rooms, roomAt); // church dispatch
            // <chat> dispatch
            return new List<LargeFixture>();
        }

        /// <summary>Ring segment index to its owned cell and the outside cell it faces.</summary>
        private static (Vector2Int owned, Vector2Int outside) VehicleDoorEdge(int index, int width, int depth)
        {
            int ix, iz;
            if (index < width) { ix = index; iz = 0; }
            else if (index < 2 * width) { ix = index - width; iz = depth - 1; }
            else if (index < 2 * width + depth) { ix = 0; iz = index - 2 * width; }
            else { ix = width - 1; iz = index - 2 * width - depth; }

            if (index < width) return (new Vector2Int(ix, iz), new Vector2Int(ix, -1));
            if (index < 2 * width) return (new Vector2Int(ix, iz), new Vector2Int(ix, depth));
            if (index < 2 * width + depth) return (new Vector2Int(ix, iz), new Vector2Int(-1, iz));
            return (new Vector2Int(ix, iz), new Vector2Int(width, iz));
        }

        // The lab build has no prop catalogue; this stage only runs in the Unity editor.
#if !LARGE_PROGRAM
        /// <summary>Places one prefab per fixture cell and marks its room dressed so no placer adds more.</summary>
        private static void PlaceLargeFixtureProps(GenerationContext context, Transform root,
            HashSet<string> dressedRooms)
        {
            var plan = context?.Plan;
            var config = context?.Settings?.RoomSettings?.PropConfig;
            if (plan?.LargeFixtures == null || plan.LargeFixtures.Count == 0 || config == null ||
                UsesSupermarketProgram(context.ActiveTemplate) || UsesRestaurantProgram(context.ActiveTemplate) ||
                UsesBankProgram(context.ActiveTemplate) || UsesPostOfficeProgram(context.ActiveTemplate) ||
                UsesWarehouseProgram(context.ActiveTemplate) || UsesFactoryProgram(context.ActiveTemplate) ||
                UsesLibraryProgram(context.ActiveTemplate) || UsesGymProgram(context.ActiveTemplate) ||
                UsesChurchProgram(context.ActiveTemplate) || UsesOfficeProgram(context.ActiveTemplate) ||
                UsesGunStoreProgram(context.ActiveTemplate))
                return;

            GameObject fixturesRoot = null;
            var unknownKinds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in plan.LargeFixtures)
            {
                var floor = FindFloorRoomPlan(context, entry.Key);
                if (floor?.RoomAt == null)
                    continue;

                var origin = GetFloorOriginOffset(context, entry.Key);
                var floorY = LevelFloorSurfaceY(entry.Key);
                foreach (var fixture in entry.Value)
                {
                    var roomIndex = RoomIndexAtFixture(floor.RoomAt, fixture.Cells);
                    if (roomIndex < 0 || roomIndex >= floor.Rooms.Count)
                        continue;

                    var room = floor.Rooms[roomIndex];
                    var prefab = FindFixturePrefab(config, room.RoomType, fixture.Kind);
                    if (prefab == null && UsesRestaurantProgram(context.ActiveTemplate) &&
                        RestaurantPrefabs.TryGetValue(fixture.Kind, out var restaurantPrefab))
                        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(restaurantPrefab.Path); // restaurant dispatch
                    if (prefab == null && UsesSupermarketProgram(context.ActiveTemplate))
                        prefab = SupermarketFixturePrefab(fixture.Kind); // supermarket dispatch
                    if (prefab == null && UsesGymProgram(context.ActiveTemplate) &&
                        GymPrefabs.TryGetValue(fixture.Kind, out var gymPrefab))
                        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(gymPrefab.Path); // gym dispatch
                    if (prefab == null)
                    {
                        if (unknownKinds.Add(fixture.Kind))
                            Debug.LogWarning("[LargeFixtures] L" + entry.Key + " has unknown fixture kind '" +
                                             fixture.Kind + "'.");
                        continue;
                    }

                    if (fixturesRoot == null)
                    {
                        fixturesRoot = new GameObject("LargeFixtures");
                        fixturesRoot.transform.SetParent(root, false);
                    }

                    PlaceFixtureCells(fixturesRoot.transform, prefab, fixture, origin, floorY);
                    var typeName = Zombera.Data.RoomFloorSkinConfig.RoomTypeNameFromIndex((int)room.RoomType);
                    dressedRooms?.Add(RoomKey(typeName, entry.Key,
                        RoomCentreOfCells(floor.RoomAt, floor.FloorPlanWidth, floor.FloorPlanDepth, roomIndex) + origin));
                }
            }
        }

        private static void PlaceFixtureCells(Transform parent, GameObject prefab, in LargeFixture fixture,
            Vector3 origin, float floorY)
        {
            var rotation = Quaternion.Euler(0f, fixture.Yaw, 0f);
            var offset = FixtureDepthOffset(fixture.Yaw, fixture.DepthCells);
            for (var x = fixture.Cells.x; x < fixture.Cells.x + fixture.Cells.width; x++)
            for (var z = fixture.Cells.y; z < fixture.Cells.y + fixture.Cells.height; z++)
            {
                var go = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
                if (go == null) continue;
                go.transform.localPosition = new Vector3(x * CellSize + origin.x + offset.x, floorY,
                    z * CellSize + origin.z + offset.z);
                go.transform.localRotation = rotation;
            }
        }

        /// <summary>The room owning every fixture cell, or -1 when the rect is outside or spans rooms.</summary>
        private static int RoomIndexAtFixture(int[,] roomAt, RectInt cells)
        {
            if (roomAt == null || cells.width <= 0 || cells.height <= 0)
                return -1;
            if (cells.x < 0 || cells.y < 0 ||
                cells.x + cells.width > roomAt.GetLength(0) ||
                cells.y + cells.height > roomAt.GetLength(1))
                return -1;

            var room = roomAt[cells.x, cells.y];
            if (room < 0)
                return -1;
            for (var x = cells.x; x < cells.x + cells.width; x++)
            for (var z = cells.y; z < cells.y + cells.height; z++)
                if (roomAt[x, z] != room)
                    return -1;
            return room;
        }

        private static FloorRoomPlan FindFloorRoomPlan(GenerationContext context, int level)
        {
            foreach (var floor in context.Plan.FloorRoomPlans)
                if (floor.Level == level)
                    return floor;
            return null;
        }

        private static GameObject FindFixturePrefab(InteriorPropConfig config, RoomType roomType, string kind)
        {
            var entry = config.GetEntryForRoom(roomType);
            if (entry.HasValue)
            {
                var prefab = FindPropPrefab(entry.Value.props, kind);
                if (prefab != null)
                    return prefab;
            }

            return FindPropPrefab(config.fallbackProps, kind);
        }

        private static GameObject FindPropPrefab(PropPlacement[] props, string kind)
        {
            if (props == null)
                return null;
            foreach (var placement in props)
                if (placement.prefab != null && placement.prefab.name == kind)
                    return placement.prefab;
            return null;
        }
#endif
    }
}
#endif
