// HubTestActions.Horse.cs
// "Spawn horse next to player" — uses RidingService.HorsePrefab (which itself falls back to the
// Resources placeholder), samples the NavMesh, and faces the player's yaw. Deliberately does NOT
// call SetPersistentId: the spawned horse is a throwaway test object, not a saved horse.
#if UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.Riding;

namespace Zombera.Editor
{
    public static partial class HubTestActions
    {
        private const string TestHorseName = "HubTestHorse";
        private const float HorseSpawnDistance = 3f;
        private const float HorseNavMeshSampleRadius = 4f;

        public static string SpawnHorseNextToPlayer()
        {
            try
            {
                return SpawnHorseNextToPlayerCore();
            }
            catch (Exception exception)
            {
                return Failure(ActionSpawnHorse,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static string SpawnHorseNextToPlayerCore()
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(ActionSpawnHorse, gateReason);

            var player = ResolvePlayer();
            if (player == null)
                return Failure(ActionSpawnHorse, "no player unit");

            var service = RidingService.Instance;
            if (service == null)
                return Failure(ActionSpawnHorse, "RidingService missing");

            var prefab = service.HorsePrefab;
            if (prefab == null)
                return Failure(ActionSpawnHorse, "HorsePrefab missing (no authored prefab or Resources fallback)");

            var point = player.transform.position + player.transform.forward * HorseSpawnDistance;
            if (NavMesh.SamplePosition(point, out var navHit, HorseNavMeshSampleRadius, NavMesh.AllAreas))
                point = navHit.position;

            var rotation = Quaternion.Euler(0f, player.transform.eulerAngles.y, 0f);
            var horse = UnityEngine.Object.Instantiate(prefab, point, rotation);
            if (horse == null)
                return Failure(ActionSpawnHorse, "Instantiate returned null");

            horse.name = TestHorseName;
            return HubTestActionRules.FormatResult(
                ActionSpawnHorse,
                ("name", TestHorseName),
                ("at", FormatVector(point)),
                ("player", player.name));
        }
    }
}
#endif
