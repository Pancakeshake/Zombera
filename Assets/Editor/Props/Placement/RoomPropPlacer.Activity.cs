// Fits exercise stations and worship seating around the public routes.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        private static readonly RoomPropModule _pew = Module("SM_Bench01 Variant Variant",
            "9ebae7b08be96864795a2b15b2405a23", RoomPropRole.Seating, -.991f, .991f, -.427f, .427f);
        private static readonly RoomPropModule _gymBench = Module("SM_Bench",
            "069d33320e4bfbe48992cf1f7c87ba46", RoomPropRole.Seating, -.370f, .370f, -.064f, .064f);
        private static readonly RoomPropModule _exerciseRack = Module("SM_MetalStorageRack_A",
            "8ffc193ab9e5cc1418301e87b037ca42", RoomPropRole.Appliance, -.684f, .684f, -.315f, .315f);
        private static readonly RoomPropModule _gymShower = new("ShowerSystem_032x048x154_White",
            RoomPropRole.Bathing, .32081f, .48495f, 0f, .32385f, true, 0f,
            "3196f550ca3bf30408a9fb1ffabc653e", -.16041f, .16041f, 0f, .48495f);

        internal static string ActivityRoomUse(string store, string type, string name) => (store, type, name) switch
        {
            ("gym", _, "Training floor") => "ActivityTraining",
            ("gym", _, "Spin studio") => "ActivitySpin",
            ("gym", _, "Group fitness studio") => "ActivityStudio",
            ("gym", _, "Personal training") => "ActivityPT",
            ("gym", "LockerRoom", _) => "ActivityChanging",
            ("gym", "Reception", _) => "StationReception",
            ("gym", "ExamRoom", _) => "MedicalExam",
            ("church", _, "Nave") => "ChurchNave",
            ("church", _, "Side chapel") => "ChurchChapel",
            ("church", _, "Choir") => "ChurchChoir",
            ("church", _, "Sanctuary") => "ChurchSanctuary",
            ("church", _, "Narthex") => "ChurchNarthex",
            ("church", _, "Wash-up") => "WashUp",
            ("church", "CommercialKitchen", _) => "RestaurantKitchen",
            ("church", "Briefing", _) => "ConferenceRoom",
            ("church", "Dining", _) => "DiningGroups",
            (_, "Storage", _) => "ActivityStore",
            _ => type,
        };

        private static bool IsActivityRoom(string type) => type is "ActivityTraining" or "ActivitySpin"
            or "ActivityStudio" or "ActivityPT" or "ActivityChanging" or "ActivityStore"
            or "ChurchNave" or "ChurchChapel" or "ChurchChoir" or "ChurchSanctuary" or "ChurchNarthex";

        private static IReadOnlyList<RoomPropModule> ActivityModules(string type) => type switch
        {
            "ActivityTraining" => new[] { _gymBench, _exerciseRack, _wallShelf },
            "ActivitySpin" => new[] { _exerciseRack },
            "ActivityStudio" or "ActivityPT" or "ActivityStore" => new[] { _wallShelf },
            "ActivityChanging" => new[] { _staffLocker, _gymShower, _stationToilet, _sink, _gymBench },
            "ChurchNave" or "ChurchChoir" => new[] { _pew },
            "ChurchChapel" => new[] { _pew, _prep },
            "ChurchSanctuary" => new[] { _prep },
            "ChurchNarthex" => new[] { _seat },
            _ => System.Array.Empty<RoomPropModule>(),
        };

        private static bool TryPlanActivityRoom(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, string type, List<RoomPropPlacement> into)
        {
            if (type is "ChurchNave" or "ChurchChoir" or "ChurchChapel")
                AddChurchSeating(request, modules, type, into);
            else if (type == "ChurchSanctuary")
                TryAddCommercialFixture(request, modules, 0, request.Interior.center, 180f, into);
            else if (type is "ActivityTraining" or "ActivitySpin")
                AddExerciseRows(request, modules, type, into);
            else
                AddCommercialWallFixtures(request, modules, BuildWallRuns(request), type, into);

            if (HasActivityEssentials(type, into) && HasCommercialFixtureAccess(request, modules, into))
                return true;
            into.Clear();
            return false;
        }

        private static bool HasActivityEssentials(string type, List<RoomPropPlacement> into) => type switch
        {
            "ChurchNave" => into.Count == 12,
            "ChurchChapel" or "ChurchChoir" => HasPlacedRole(into, RoomPropRole.Seating),
            "ActivityChanging" => HasPlacedRole(into, RoomPropRole.Bathing) &&
                HasPlacedRole(into, RoomPropRole.Storage) && HasPlacedRole(into, RoomPropRole.Seating),
            "ActivityTraining" => HasPlacedRole(into, RoomPropRole.Appliance) && HasPlacedRole(into, RoomPropRole.Seating),
            "ActivitySpin" => HasPlacedRole(into, RoomPropRole.Appliance),
            _ => into.Count > 0,
        };

        private static void AddChurchSeating(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            string type, List<RoomPropPlacement> into)
        {
            if (modules[0].Guid != _pew.Guid)
                return;

            var room = request.Interior;
            if (type != "ChurchNave")
            {
                TryAddCommercialFixture(request, modules, 0, room.center, type == "ChurchChoir" ? 270f : 0f, into);
                if (type == "ChurchChapel")
                    AddCommercialWallFixtures(request, modules, BuildWallRuns(request), type, into, 1);
                return;
            }

            for (var row = 0; row < 6; row++)
            {
                var z = Mathf.Lerp(room.yMin + 2.15f, room.yMax - 2.15f, row / 5f);
                TryAddCommercialFixture(request, modules, 0, new Vector2(room.center.x - 3.25f, z), 0f, into);
                TryAddCommercialFixture(request, modules, 0, new Vector2(room.center.x + 3.25f, z), 0f, into);
            }
        }

        private static void AddExerciseRows(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            string type, List<RoomPropPlacement> into)
        {
            var rack = FindIndustrialModule(modules, _exerciseRack.Guid);
            if (rack < 0)
                return;

            var room = request.Interior;
            var training = type == "ActivityTraining";
            var columns = training ? 4 : 3;
            for (var row = 0; row < (training ? 3 : 2); row++)
            for (var column = 0; column < columns; column++)
            {
                var x = training
                    ? Mathf.Lerp(room.xMin + 1.55f, room.xMax - 2.1f, (column + .5f) / columns)
                    : Mathf.Lerp(room.xMin + 1.9f, room.xMax - 1.9f, column / 2f);
                var z = training ? room.yMax - 4f - row * 3.6f : room.yMin + 2.5f + row * 3.1f;
                TryAddCommercialFixture(request, modules, rack, new Vector2(x, z), 0f, into);
            }

            if (training)
            {
                AddTrainingBenches(request, modules, into);
                var storage = IndexOfModuleForRole(modules, RoomPropRole.Storage);
                if (storage >= 0)
                    AddCommercialWallFixtures(request, modules, BuildWallRuns(request), type, into, storage);
            }
        }

        private static void AddTrainingBenches(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<RoomPropPlacement> into)
        {
            var bench = FindIndustrialModule(modules, _gymBench.Guid);
            if (bench < 0)
                return;
            var room = request.Interior;
            for (var i = 1; i <= 4; i++)
                TryAddCommercialFixture(request, modules, bench,
                    new Vector2(Mathf.Lerp(room.xMin, room.xMax, i / 5f), room.yMin + 2.2f), 0f, into);
        }
    }
}
#endif
