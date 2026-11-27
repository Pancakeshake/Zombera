// Plans clinical furnishings and keeps standing room alongside exam couches and procedure tables.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        private static readonly RoomPropModule _examCouch = new("Bed_Single_121x224x101_White",
            RoomPropRole.Sleeping, 1.20753f, 2.24211f, 1.12132f, 0f, true, 0f,
            "b918fc192fc27da41b542118b9fd1955", -.60197f, .60556f, -1.12132f, 1.12079f,
            frontIsNegativeZ: true);

        internal static string HealthcareRoomUse(string type, string name) => (type, name) switch
        {
            ("Waiting" or "Lounge", _) or ("LivingRoom", "Waiting") => "MedicalWaiting",
            ("Reception" or "NurseStation", _) => "MedicalReception",
            ("ExamRoom", _) => "MedicalExam",
            ("Ward", "2-bed") => "MedicalDoubleWard",
            ("Ward" or "Recovery" or "Emergency" or "Bedroom", _) => "MedicalWard",
            ("OperatingTheatre" or "Imaging", _) => "MedicalProcedure",
            ("Laboratory" or "CleanUtility" or "DirtyUtility" or "Scrub", _) => "MedicalLab",
            ("Storage" or "Stockroom", _) => "MedicalStore",
            ("LockerRoom" or "ChangeRoom", _) => "MedicalLocker",
            ("Physio", _) => "MedicalRehab",
            ("Briefing", _) => "ConferenceRoom",
            _ => type,
        };

        internal static bool IsHealthcareRoom(string roomType) => roomType is
            "MedicalWaiting" or "MedicalReception" or "MedicalExam" or "MedicalWard" or "MedicalDoubleWard"
            or "MedicalProcedure" or "MedicalLab" or "MedicalStore" or "MedicalLocker" or "MedicalRehab";

        private static IReadOnlyList<RoomPropModule> HealthcareModules(string roomType) => roomType switch
        {
            "MedicalWaiting" => new[] { _seat },
            "MedicalReception" => new[] { _checkout, _seat },
            "MedicalExam" => new[] { _examCouch, _sink, _wallShelf },
            "MedicalWard" or "MedicalDoubleWard" or "MedicalRehab" => new[] { _examCouch, _seat },
            "MedicalProcedure" => new[] { _examCouch, _sink, _prep },
            "MedicalLab" => new[] { _prep, _sink, _wallShelf },
            "MedicalStore" => new[] { _wallShelf },
            "MedicalLocker" => new[] { _staffLocker },
            _ => System.Array.Empty<RoomPropModule>(),
        };

        private static bool TryPlanHealthcare(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            string roomType, List<RoomPropPlacement> into)
        {
            var walls = BuildWallRuns(request);
            if (roomType is "MedicalExam" or "MedicalProcedure")
                return TryPlanClinicalRoom(request, modules, walls, roomType, into);
            AddCommercialWallFixtures(request, modules, walls, roomType, into);
            if (HasHealthcareEssentials(roomType, into))
                return true;
            into.Clear();
            return false;
        }

        private static bool TryPlanClinicalRoom(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<WallRun> walls, string roomType, List<RoomPropPlacement> into)
        {
            if (!AddClinicalCouch(request, modules, into))
                return false;
            AddCommercialWallFixtures(request, modules, walls, roomType, into, 1);
            if (!HasClinicalCouchAccess(request, modules, into))
            {
                into.RemoveRange(1, into.Count - 1);
                AddClinicalWallFixtures(request, modules, walls, into);
            }

            if (HasHealthcareEssentials(roomType, into))
                return true;
            into.Clear();
            return false;
        }

        private static bool HasHealthcareEssentials(string roomType, List<RoomPropPlacement> into) => roomType switch
        {
            "MedicalExam" or "MedicalProcedure" => HasPlacedRole(into, RoomPropRole.Sleeping) &&
                into.Exists(prop => prop.Guid == _sink.Guid),
            "MedicalLab" => into.Exists(prop => prop.Guid == _sink.Guid) && into.Exists(prop => prop.Guid == _prep.Guid),
            "MedicalWard" or "MedicalRehab" => HasPlacedRole(into, RoomPropRole.Sleeping),
            "MedicalDoubleWard" => into.FindAll(prop => prop.Role == RoomPropRole.Sleeping).Count == 2,
            "MedicalReception" => HasPlacedRole(into, RoomPropRole.Counter),
            "MedicalWaiting" => HasPlacedRole(into, RoomPropRole.Seating),
            _ => HasPlacedRole(into, RoomPropRole.Storage),
        };

        private static bool AddClinicalCouch(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into)
        {
            if (modules[0].Guid != _examCouch.Guid)
                return false;

            var centre = request.Interior.center;
            if (TryClinicalCouch(request, modules, centre, into))
                return true;
            foreach (var offset in new[] { Vector2.right, Vector2.left, Vector2.up, Vector2.down })
                if (TryClinicalCouch(request, modules, centre + offset, into))
                    return true;
            return false;
        }

        private static bool TryClinicalCouch(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            Vector2 centre, List<RoomPropPlacement> into)
        {
            foreach (var yaw in new[] { 0f, 90f })
            {
                if (!TryAddCommercialFixture(request, modules, 0, centre, yaw, into))
                    continue;
                if (HasClinicalCouchAccess(request, modules, into))
                    return true;
                into.Clear();
            }
            return false;
        }

        private static void AddClinicalWallFixtures(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<WallRun> walls, List<RoomPropPlacement> into)
        {
            for (var index = 1; index < modules.Count; index++)
            {
                foreach (var wall in walls)
                {
                    if (AddCommercialWallRun(request, modules, wall, index, 1, into) == 0)
                        continue;
                    if (HasClinicalCouchAccess(request, modules, into))
                        break;
                    into.RemoveAt(into.Count - 1);
                }
            }
        }

        internal static bool HasClinicalCouchAccess(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into)
        {
            var couch = into[0];
            var module = modules[couch.ModuleIndex];
            var obstacles = new List<Rect>(into.Count);
            var approaches = new List<AccessTarget>(into.Count + 2);
            if (!CollectFurnitureAccess(request, modules, into, obstacles, approaches))
                return false;
            var padded = Inset(FootprintOf(couch, module), -WalkwayRadius);
            approaches.Add(new AccessTarget(FurnitureApproachOnSide(couch.Yaw, module.FrontIsNegativeZ, padded, 1)));
            approaches.Add(new AccessTarget(FurnitureApproachOnSide(couch.Yaw, module.FrontIsNegativeZ, padded, 3)));
            return HasAccessToTargets(request, obstacles, approaches);
        }
    }
}
#endif
