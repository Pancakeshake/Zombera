// Plans and installs fixture sets for typed commercial rooms.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
        internal static PlacementResult PlaceCommercialFurniture(Session session, RoomScan.RoomCandidate room,
            string roomType, int seed, bool clothingShop, string dedicated = null,
            IReadOnlyList<(string Kind, Rect Bounds, float Yaw)> industrialAreas = null)
        {
            var catalog = dedicated == null ? RoomPropPlacer.CommercialModules(roomType, clothingShop)
                : RoomPropPlacer.StoreProfileModules(roomType, dedicated);
            var modules = ReadCommercialFixtures(catalog, out var prefabs);
            var request = new RoomPlacementRequest
            {
                Interior = new Rect(0f, 0f, room.Interior.width, room.Interior.height),
                FloorParts = room.FloorParts,
                IndustrialFixtureAreas = industrialAreas,
                WallSolid = room.WallSolid,
                Doorways = room.Doorways,
                Windows = room.Windows,
                Seed = seed,
                DoorBand = .85f,
                DoorFrontClearance = .85f,
                WallBackGap = .03f,
            };
            var placements = new List<RoomPropPlacement>();
            var planned = dedicated == null
                ? RoomPropPlacer.TryPlanCommercialFurniture(request, modules, roomType, placements)
                : RoomPropPlacer.TryPlanDedicatedRetail(request, modules, roomType, dedicated, placements);
            if (!planned && roomType is "CommercialKitchen" or "CafeKitchen" or "RestaurantKitchen")
            {
                const string compactType = "CommercialKitchen";
                modules = ReadCommercialFixtures(RoomPropPlacer.CompactBuildingModules(compactType), out prefabs);
                planned = RoomPropPlacer.TryPlanCompactBuildingRoom(request, compactType, modules, placements);
            }

            if (!planned)
                return new PlacementResult { Reason = "no accessible commercial fixture set fits" };

            var folder = ReplaceContainer(session, room);
            if (folder == null)
                return new PlacementResult { Reason = "could not create fixture folder" };

            var house = session.Root.transform;
            var made = 0;
            foreach (var placement in placements)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[placement.Guid], folder.transform);
                if (instance == null)
                    continue;
                instance.transform.SetPositionAndRotation(room.ToWorld(house, placement.Pivot),
                    house.rotation * Quaternion.Euler(0f, placement.Yaw, 0f));
                made++;
            }

            HousePropTagStamper.StampHouse(session, modules);
            return new PlacementResult { Ok = made == placements.Count, Placed = made, Placements = placements,
                Reason = $"placed {made} of {placements.Count} commercial fixtures" };
        }

        private static List<RoomPropModule> ReadCommercialFixtures(IReadOnlyList<RoomPropModule> catalog,
            out Dictionary<string, GameObject> prefabs)
        {
            prefabs = new Dictionary<string, GameObject>();
            var modules = new List<RoomPropModule>();
            foreach (var module in catalog)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(module.Guid));
                if (prefab == null || !RoomPropMeasure.TryMeasure(prefab, out var measure))
                    continue;
                modules.Add(new RoomPropModule(module.Prefab, module.Role, measure.Run, measure.Protrusion,
                    measure.BehindPivot, measure.BelowPivot, module.WallBacked, module.MountHeight, module.Guid,
                    measure.MinAlongRun, measure.MaxAlongRun, measure.MinDepth, measure.MaxDepth,
                    module.FrontIsNegativeZ, module.Freestanding));
                prefabs.Add(module.Guid, prefab);
            }

            return modules;
        }
    }
}
#endif
