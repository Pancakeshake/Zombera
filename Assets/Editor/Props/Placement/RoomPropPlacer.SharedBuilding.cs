// Gives named building programs a checked profile for room types they share.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal static string CoverageRoomUse(string type) => type switch
        {
            "Storage" or "StorageUnit" or "Records" or "Evidence" or "Vault" => "Stockroom",
            "Waiting" or "Lounge" or "LivingRoom" => "StationLounge",
            "LockerRoom" => "StationLocker",
            "ProductionHall" => "IndustrialPacking",
            "Briefing" or "Interview" => "ConferenceRoom",
            "Gym" => "HotelFitness",
            _ => type,
        };

        private static readonly RoomPropModule _compactWashbasin = new("WashBasin_059x052x033_White",
            RoomPropRole.Washing, .59238f, .51806f, .22991f, 0f, true, 0f,
            "e3485d069b80ef840a21f63322255557", -.29619f, .29619f, -.22991f, .28815f, frontIsNegativeZ: true);

        private static readonly RoomPropModule _compactFridge = new("Refrigerator_074x080x172_White",
            RoomPropRole.Storage, .73548f, .79953f, .43179f, 0f, true, 0f,
            "cfe0b602a8e835949a29731998c49dfb", -.36774f, .36774f, -.43179f, .36774f, frontIsNegativeZ: true);

        internal static IReadOnlyList<RoomPropModule> CompactBuildingModules(string type) => type switch
        {
            "Bathroom" => new[] { _stationToilet, _compactWashbasin, _gymShower },
            "Restroom" => new[] { _stationToilet, _compactWashbasin },
            "Kitchen" or "CommercialKitchen" => new[] { _sink, _compactFridge, _oven, _prep },
            "Bedroom" => new[] { _examCouch, _stationCot },
            "ExamRoom" => new[] { _examCouch, _compactWashbasin },
            "Dining" or "Briefing" or "Classroom" => new[] { _diningTable, _diningChair },
            "Laboratory" => new[] { _sink, _prep },
            "Booking" => new[] { _checkout, _seat },
            "Office" => new[] { _checkout },
            "Workshop" => new[] { _prep, _wallShelf },
            "Utility" or "Storage" => new[] { _staffLocker },
            _ => System.Array.Empty<RoomPropModule>(),
        };

        internal static bool TryPlanCompactBuildingRoom(RoomPlacementRequest request, string type,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into)
        {
            into.Clear();
            if (modules.Count == 0)
                return false;

            if (type is "Dining" or "Briefing" or "Classroom")
            {
                request.SeatRole = RoomPropRole.Seating;
                request.SeatAnchorRole = RoomPropRole.Table;
                return TryPlanDiningGroups(request, modules, into, 1) ||
                    TryPlanCompactSeating(request, modules, new[] { RoomPropRole.Table }, 2, into);
            }

            var walls = BuildWallRuns(request);
            AddCommercialWallFixtures(request, modules, walls, type, into);
            if (!HasCompactEssentials(type, into))
            {
                into.Clear();
                var remaining = 900;
                SearchCompactWalls(request, modules, walls, type, into, 0, ref remaining);
            }
            if (HasCompactEssentials(type, into) && HasCommercialFixtureAccess(request, modules, into))
                return true;
            into.Clear();
            return false;
        }

        private static bool SearchCompactWalls(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<WallRun> walls, string type, List<RoomPropPlacement> into, int index, ref int remaining)
        {
            if (HasCompactEssentials(type, into))
                return true;
            if (index >= modules.Count || remaining <= 0)
                return false;

            var module = modules[index];
            foreach (var wall in walls)
            {
                if (SearchCompactWall(request, modules, walls, type, into, index, ref remaining, module, wall))
                    return true;
                if (remaining <= 0)
                    return false;
            }

            return type == "Bedroom" && SearchCompactWalls(request, modules, walls, type, into, index + 1, ref remaining);
        }

        private static bool SearchCompactWall(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<WallRun> walls, string type, List<RoomPropPlacement> into, int index, ref int remaining,
            RoomPropModule module, WallRun wall)
        {
            var yaw = module.FacingYaw(wall.Yaw);
            var box = FootprintOf(new RoomPropPlacement(module.Prefab, Vector3.zero, yaw, module.Role, index), module);
            var span = wall.RunsAlongX ? box.width : box.height;
            var offset = wall.RunsAlongX ? box.center.x : box.center.y;
            var direction = wall.RunsAlongX ? wall.InwardNormal.y : wall.InwardNormal.x;
            var across = wall.WallCoord - CommercialBackEdge(box, wall.RunsAlongX, direction) + direction * request.WallBackGap;
            var first = wall.RunStart + .04f + span * .5f;
            var last = wall.RunEnd - .04f - span * .5f;
            if (last < first)
                return false;

            var count = Mathf.Max(1, Mathf.CeilToInt((last - first) / .18f));
            for (var slot = 0; slot <= count && remaining > 0; slot++)
            {
                remaining--;
                var along = Mathf.Lerp(first, last, slot / (float)count) - offset;
                var pivot = wall.RunsAlongX ? new Vector2(along, across) : new Vector2(across, along);
                if (!TryAddCommercialFixture(request, modules, index, pivot, yaw, into))
                    continue;
                if (SearchCompactWalls(request, modules, walls, type, into, index + 1, ref remaining))
                    return true;
                into.RemoveAt(into.Count - 1);
            }

            return false;
        }

        private static bool HasCompactEssentials(string type, List<RoomPropPlacement> into) => type switch
        {
            "Bathroom" => HasPlacedRole(into, RoomPropRole.Sanitary) && HasPlacedRole(into, RoomPropRole.Washing) &&
                HasPlacedRole(into, RoomPropRole.Bathing),
            "Kitchen" or "CommercialKitchen" => into.Exists(p => p.Guid == _sink.Guid) &&
                into.Exists(p => p.Guid == _oven.Guid) && into.Exists(p => p.Guid == _compactFridge.Guid),
            "Restroom" => HasPlacedRole(into, RoomPropRole.Sanitary) && HasPlacedRole(into, RoomPropRole.Washing),
            "Laboratory" => into.Exists(p => p.Guid == _sink.Guid) && into.Exists(p => p.Guid == _prep.Guid),
            "Office" => HasPlacedRole(into, RoomPropRole.Counter),
            "Booking" => HasPlacedRole(into, RoomPropRole.Counter) && HasPlacedRole(into, RoomPropRole.Seating),
            "Workshop" => HasPlacedRole(into, RoomPropRole.Counter) && HasPlacedRole(into, RoomPropRole.Storage),
            "ExamRoom" => HasPlacedRole(into, RoomPropRole.Sleeping) && HasPlacedRole(into, RoomPropRole.Washing),
            "Bedroom" => HasPlacedRole(into, RoomPropRole.Sleeping),
            _ => HasPlacedRole(into, RoomPropRole.Storage),
        };

        private static IReadOnlyList<RoomPropModule> SharedBuildingModules(string type)
        {
            if (IsHealthcareRoom(type))
                return HealthcareModules(type);
            if (IsStationFurnitureRoom(type))
                return StationModules(type);
            if (IsIndustrialFurnitureRoom(type))
                return IndustrialModules(type);
            if (IsHospitalityRoom(type))
                return HospitalityModules(type);
            if (IsActivityRoom(type))
                return ActivityModules(type);
            if (IsOfficeMallRoom(type))
                return OfficeMallModules(type);
            if (IsEducationFurnitureRoom(type))
                return EducationModules(type);
            if (IsFacilityRoom(type))
                return FacilityModules(type);
            return DedicatedRetailModules(type);
        }
    }
}
#endif
