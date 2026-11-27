// Instantiates the room-local floor plan under its own room folder.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
        internal const string FloorClutterGroupName = "Floor clutter";

        internal static PlacementResult PlaceFromPanel(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette, bool avoidDoorWall, int seed)
        {
            var tidiness = RoomPropPlacer.TidinessFor(seed);
            if (RoomPropPlacer.AddsResidentialFloorClutter(FloorFurnishingType(room, palette), tidiness))
                return PlaceWithFloorClutter(session, room, palette, avoidDoorWall, seed,
                    tidiness);
            if (UsesFurnitureAccess(room.RoomName))
                return PlaceFurniture(session, room, palette, seed, avoidDoorWall);
            return PlaceWithResidentialClutter(session, room, palette, avoidDoorWall, seed);
        }

        internal static PlacementResult PlaceWithFloorClutter(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette, bool avoidDoorWall,
            int roomSeed, RoomPropPlacer.HouseTidiness tidiness, bool reserveAllDoorWalls = false)
        {
            var furnishingType = FloorFurnishingType(room, palette);
            var checkedFurniture = RoomPropPlacer.UsesCheckedFloorFurniture(furnishingType);
            var request = BuildRequest(room, palette, avoidDoorWall, roomSeed, reserveAllDoorWalls);
            ApplyLivingRoomArchetype(room.RoomName, ref request);
            var modules = palette.BuildModules();
            var result = checkedFurniture
                ? PlaceCirculationFurniture(session, room, palette, request, modules, furnishingType)
                : PlaceWithResidentialClutter(session, room, palette, avoidDoorWall, roomSeed,
                    reserveAllDoorWalls: reserveAllDoorWalls);
            if (!result.Ok || result.Placements == null)
                return result;

            if (result.Placements.Exists(placement => placement.Prefab == RoomPropPlacer.CoffeeTable.Prefab))
                modules.Add(RoomPropPlacer.CoffeeTable);
            var plan = RoomPropPlacer.PlanFloorClutter(request, furnishingType, roomSeed, tidiness,
                modules, result.Placements);
            var folder = FindRoomFolder(session, room);
            if (folder != null)
                result.Placed += CreateFloorClutter(folder, session.Root.transform, room.LocalOrigin, plan);
            return result;
        }

        private static string FloorFurnishingType(RoomScan.RoomCandidate room, RoomPropPalette palette) =>
            palette.roomTypeName is RoomPropPlacer.LaundryRoom or RoomPropPlacer.PantryRoom
                ? palette.roomTypeName : room.RoomName;

        private static PlacementResult PlaceCirculationFurniture(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette, RoomPlacementRequest request,
            List<RoomPropModule> modules, string furnishingType)
        {
            var placements = new List<RoomPropPlacement>(4);
            request.DoorFrontClearance = request.DoorBand;
            RoomPropPlacer.PlanCirculationFurniture(request, palette, modules, placements, furnishingType);
            if (!RoomPropPlacer.HasWalkableAccess(request, modules, placements))
                return new PlacementResult { Reason = "no connected walking route through the room" };

            if (RoomPropPlacer.IsHouseStorage(furnishingType) &&
                placements.Count == 0 && palette.RequiredRoles.Count > 0)
                return new PlacementResult { Reason = "no usable fixture or storage fits the room" };

            var folder = ReplaceContainer(session, room);
            var prefabs = placements.FindAll(placement => placement.Prefab != RoomPropPlacer.WasherPlaceholder);
            var made = InstantiateAll(folder.transform, session.Root.transform, room, palette, prefabs);
            foreach (var placement in placements)
            {
                if (placement.Prefab != RoomPropPlacer.WasherPlaceholder)
                    continue;
                var house = session.Root.transform;
                CreateWasher(folder.transform, room.ToWorld(house, placement.Pivot),
                    house.rotation * Quaternion.Euler(0f, placement.Yaw, 0f));
                made++;
            }
            HousePropTagStamper.StampHouse(session, modules);
            return new PlacementResult { Ok = true, Placed = made, Placements = placements };
        }

        private static void CreateWasher(Transform parent, Vector3 position, Quaternion rotation)
        {
            // shortcut: use a 600 × 650 × 850 mm front-loader envelope until the library has an appliance mesh.
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = RoomPropPlacer.WasherPlaceholder;
            body.transform.SetParent(parent, false);
            body.transform.SetPositionAndRotation(position + rotation * new Vector3(0f, .425f, 0f), rotation);
            body.transform.localScale = new Vector3(.60f, .85f, .65f);
        }

        private static int CreateFloorClutter(
            Transform parent, Transform house, Vector3 roomOrigin, List<RoomPropPlacer.FloorItem> plan,
            bool authoredHouseSpace = true)
        {
            if (plan.Count == 0)
                return 0;

            var group = new GameObject(FloorClutterGroupName);
            group.transform.SetParent(parent, false);
            foreach (var item in plan)
            {
                var instance = GameObject.CreatePrimitive(PrimitiveType.Cube);
                instance.name = item.Prop.Name;
                var position = roomOrigin + new Vector3(item.Centre.x, item.Prop.Height * .5f, item.Centre.y);
                instance.transform.SetPositionAndRotation(house.TransformPoint(position),
                    house.rotation * Quaternion.Euler(0f, item.Yaw, 0f));
                instance.transform.localScale = new Vector3(item.Prop.Width, item.Prop.Height, item.Prop.Depth);
                instance.transform.SetParent(group.transform, true);
                ConfigureClutterPickup(instance, item.Prop.Name, authoredHouseSpace ? house : null);
            }

            return plan.Count;
        }
    }
}
#endif
