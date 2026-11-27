// Dresses bedroom nightstands and a separate living room coffee table after the room's main set.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
        internal static PlacementResult PlaceWithResidentialClutter(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette, bool avoidDoorWall,
            int seed, bool isFireStation = false, bool reserveAllDoorWalls = false)
        {
            var result = Place(session, room, palette, avoidDoorWall, seed, isFireStation, reserveAllDoorWalls);
            if (!result.Ok || !UsesResidentialClutter(room.RoomName))
                return result;

            var folder = FindRoomFolder(session, room);
            if (folder == null)
                return result;

            var modules = palette.BuildModules();
            if (!IsLivingRoom(room.RoomName))
            {
                DecorateNightstands(folder, room.RoomName, seed, modules, session.Root.transform);
                return result;
            }

            var request = BuildRequest(room, palette, avoidDoorWall, seed, reserveAllDoorWalls);
            if (!TryPlanResidentialCoffeeTable(room.RoomName, request, modules, result.Placements, out var table))
                return result;

            var position = room.ToWorld(session.Root.transform, table.Pivot);
            var rotation = session.Root.transform.rotation * Quaternion.Euler(0f, table.Yaw, 0f);
            if (CreateCoffeeTable(folder, position, rotation, seed, session.Root.transform))
            {
                result.Placements.Add(table);
                result.Placed++;
                HousePropTagStamper.StampHouse(session, modules);
            }

            return result;
        }

        private static bool UsesResidentialClutter(string roomType) =>
            IsLivingRoom(roomType) ||
            (roomType != null && roomType.StartsWith(nameof(RoomType.Bedroom), StringComparison.OrdinalIgnoreCase));

        private static void DecorateNightstands(
            Transform folder, string roomType, int seed, List<RoomPropModule> modules, Transform house)
        {
            for (var index = 0; index < folder.childCount; index++)
            {
                var instance = folder.GetChild(index).gameObject;
                var props = RoomPropClutter.Select(roomType, instance.name, seed + index, out var surface);
                if (props.IsEmpty)
                    continue;

                var module = modules.Find(entry => entry.Prefab == instance.name);
                if (module.IsValid)
                    CreateSurfaceProps(instance.transform, module, surface, props, house);
            }
        }

        internal static bool TryPlanResidentialCoffeeTable(
            string roomType, RoomPlacementRequest request, List<RoomPropModule> modules,
            List<RoomPropPlacement> placements, out RoomPropPlacement table)
        {
            table = default;
            ApplyLivingRoomArchetype(roomType, ref request);
            request.DoorFrontClearance = request.DoorBand;
            return IsLivingRoom(roomType) &&
                   RoomPropPlacer.TryPlaceAccessibleCoffeeTable(request, modules, placements, out table);
        }

        private static bool CreateCoffeeTable(
            Transform parent, Vector3 position, Quaternion rotation, int seed, Transform house = null)
        {
            var module = RoomPropPlacer.CoffeeTable;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(module.Guid));
            if (prefab == null)
                return false;

            var table = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            table.transform.SetPositionAndRotation(position, rotation);
            var props = RoomPropClutter.Select(nameof(RoomType.LivingRoom), module.Prefab, seed, out var surface);
            CreateSurfaceProps(table.transform, module, surface, props, house);
            return true;
        }
    }
}
#endif
