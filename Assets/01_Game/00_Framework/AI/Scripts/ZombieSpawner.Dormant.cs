// ZombieSpawner.Dormant.cs
// Found-body entry point: rolls the deterministic plan, spawns from the resolved prefab at the plan's
// yaw, then hands the pooled instance to DormantBody. Placement is wired by a later task.

using UnityEngine;
using Zombera.AI.Turning;
using Zombera.Data;

namespace Zombera.AI
{
    public sealed partial class ZombieSpawner
    {
        /// <summary>
        ///     Spawns one zombie as a body the player finds: dead-posed and dormant, with a seeded chance to
        ///     rise when the player comes close. A null prefab uses the normal type resolution (including the
        ///     UMA weighted pick) so the plan's yaw is still honoured.
        /// </summary>
        public ZombieController SpawnDormantBody(
            ZombieController prefabOrNull,
            ZombieType tuning,
            Vector3 position,
            int seed,
            float riseFraction = 0.6f)
        {
            var prefab = prefabOrNull != null ? prefabOrNull : ResolvePrefabForType(tuning);

            FoundBodyPlan.Roll(seed, position, riseFraction, out var willRise, out var deathPose, out var yawDegrees);

            var zombie = SpawnZombieFromPrefab(prefab, tuning, position, yawDegrees);
            if (zombie == null) return null;

            var body = zombie.GetComponent<DormantBody>();
            if (body == null) body = zombie.gameObject.AddComponent<DormantBody>();

            body.PlanSeed = seed;
            body.EnterDormant(willRise, deathPose);
            return zombie;
        }
    }
}
