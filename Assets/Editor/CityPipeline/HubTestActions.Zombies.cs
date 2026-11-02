// HubTestActions.Zombies.cs
// "Spawn 10 zombies near player" — routes through ZombieManager.SpawnZombie exactly like
// SpawnDebugTools.SpawnZombieHorde, picks the first configured type, and applies the session-only
// outbreak test override when the gate is closed so the request is not silently refused.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.AI;
using Zombera.Data;
using Zombera.Systems;

namespace Zombera.Editor
{
    public static partial class HubTestActions
    {
        private const int ZombieRequestCount = 10;
        private const float ZombieHomeMargin = 4f;
        private const float ClearZombieRadius = 30f;

        public static string SpawnZombiesNearPlayer()
        {
            try
            {
                return SpawnZombiesNearPlayerCore();
            }
            catch (Exception exception)
            {
                return Failure(ActionSpawnZombies,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static string SpawnZombiesNearPlayerCore()
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(ActionSpawnZombies, gateReason);

            var player = ResolvePlayer();
            if (player == null)
                return Failure(ActionSpawnZombies, "no player unit");

            var manager = ZombieManager.Instance;
            if (manager == null)
                return Failure(ActionSpawnZombies, "ZombieManager missing");

            var types = new List<ZombieType>(8);
            if (manager.CollectConfiguredZombieTypes(types) <= 0 || types[0] == null)
                return Failure(ActionSpawnZombies, "no configured zombie types");

            var zombieType = types[0];
            var liveBefore = manager.ActiveZombieCount;
            var gateOverride = ApplyOutbreakOverrideIfClosed();

            var center = player.transform.position;
            var spawned = 0;
            var homeSkipped = 0;
            var refused = 0;
            var attempts = 0;

            for (var attempt = 0;
                 attempt < HubTestActionRules.SpawnCandidateCount && spawned < ZombieRequestCount;
                 attempt++)
            {
                attempts++;
                var offset = HubTestActionRules.SpawnCandidate(attempt);
                var point = center + new Vector3(offset.x, 0f, offset.z);

                if (TrySpawnAt(manager, zombieType, point, out var homeExcluded))
                    spawned++;
                else if (homeExcluded)
                    homeSkipped++;
                else
                    refused++;
            }

            return HubTestActionRules.FormatResult(
                ActionSpawnZombies,
                ("requested", HubTestActionRules.Number(ZombieRequestCount)),
                ("spawned", HubTestActionRules.Number(spawned)),
                ("attempts", HubTestActionRules.Number(attempts)),
                ("homeSkipped", HubTestActionRules.Number(homeSkipped)),
                ("refused", HubTestActionRules.Number(refused)),
                ("liveBefore", HubTestActionRules.Number(liveBefore)),
                ("liveAfter", HubTestActionRules.Number(manager.ActiveZombieCount)),
                ("gateOverride", HubTestActionRules.Bool(gateOverride)),
                ("type", zombieType.name));
        }

        /// <summary>
        ///     One candidate: the home-exclusion check runs BEFORE SpawnZombie, so an owned-house
        ///     candidate never reaches the manager and is reported separately from a manager refusal.
        /// </summary>
        private static bool TrySpawnAt(
            ZombieManager manager,
            ZombieType zombieType,
            Vector3 point,
            out bool homeExcluded)
        {
            homeExcluded = HomeSpawnExclusion.TryFindExcludingHouse(
                point, ZombieHomeMargin, out _);
            if (homeExcluded)
                return false;

            return manager.SpawnZombie(zombieType, point) != null;
        }

        public static string ClearNearbyZombies()
        {
            try
            {
                return ClearNearbyZombiesCore();
            }
            catch (Exception exception)
            {
                return Failure(ActionClearZombies,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static string ClearNearbyZombiesCore()
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(ActionClearZombies, gateReason);

            var player = ResolvePlayer();
            if (player == null)
                return Failure(ActionClearZombies, "no player unit");

            var manager = ZombieManager.Instance;
            if (manager == null)
                return Failure(ActionClearZombies, "ZombieManager missing");

            var spawner = UnityEngine.Object.FindFirstObjectByType<ZombieSpawner>();
            if (spawner == null)
                return Failure(ActionClearZombies, "ZombieSpawner missing");

            var liveBefore = manager.ActiveZombieCount;
            var live = manager.GetActiveZombies();
            var center = player.transform.position;
            var radiusSqr = ClearZombieRadius * ClearZombieRadius;
            var removed = 0;

            for (var i = 0; i < live.Count; i++)
            {
                var zombie = live[i];
                if (zombie == null)
                    continue;

                var delta = zombie.transform.position - center;
                if (delta.sqrMagnitude > radiusSqr)
                    continue;

                manager.UnregisterZombie(zombie);
                spawner.ReturnToPool(zombie);
                removed++;
            }

            return HubTestActionRules.FormatResult(
                ActionClearZombies,
                ("radius", HubTestActionRules.Number((int)ClearZombieRadius)),
                ("removed", HubTestActionRules.Number(removed)),
                ("liveBefore", HubTestActionRules.Number(liveBefore)),
                ("liveAfter", HubTestActionRules.Number(manager.ActiveZombieCount)));
        }

        /// <summary>
        ///     Session-only editor/test override. Must run before the first SpawnZombie call: the
        ///     manager and spawner both refuse every request while OutbreakGate.AllowsSpawning is false.
        /// </summary>
        private static bool ApplyOutbreakOverrideIfClosed()
        {
            if (OutbreakGate.AllowsSpawning)
                return false;

            var day = OutbreakGate.CurrentDay;
            OutbreakGate.SetTestOverrideStartDay(day);
            Debug.Log(HubTestActionRules.LogPrefix +
                      " outbreak gate closed; SetTestOverrideStartDay(" + day +
                      ") applied for this session only (not persisted)");
            return true;
        }
    }
}
#endif
