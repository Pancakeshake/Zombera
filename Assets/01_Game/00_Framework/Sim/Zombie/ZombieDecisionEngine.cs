// ZombieDecisionEngine.cs — Pure Step 6 Zombie Brain state machine inside Zombera.Sim (noEngineReferences: true).
// Evaluates vision cones, noise investigation, chase pursuit (via INavQuery), door breaching, and bite attacks
// deterministically without NavMeshAgent or MonoBehaviour dependencies.

using System;
using System.Collections.Generic;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.World.Population;

namespace Zombera.Sim.Zombie
{
    public enum ZombieAiState
    {
        Idle = 0,
        Wander = 1,
        Investigate = 2,
        Chase = 3,
        Attack = 4,
        BreachDoor = 5
    }

    public sealed class SimZombieAgent
    {
        public int Id;
        public SimVec3 Position;
        public float YawDeg;
        public float Speed;
        public float Health = 80f;
        public float MaxHealth = 80f;
        public ZombieAiState State = ZombieAiState.Wander;
        public int TargetActorId = -1;
        public SimVec3 LastKnownTarget;
        public float Alertness01;
        public float AttackCooldown;
        public float WanderYawDeg;
        public float VisionRangeMeters = 28f;
        public float VisionHalfFovDeg = 62f;
        public int BreachingDoorKey = -1;
    }

    public readonly struct ZombieTargetCandidate
    {
        public readonly int ActorId;
        public readonly SimVec3 Position;
        public readonly bool IsPlayer;
        public readonly bool IsSquad;
        public readonly bool IsNoise;

        public ZombieTargetCandidate(int actorId, SimVec3 position, bool isPlayer, bool isSquad, bool isNoise = false)
        {
            ActorId = actorId;
            Position = position;
            IsPlayer = isPlayer;
            IsSquad = isSquad;
            IsNoise = isNoise;
        }
    }

    public static class ZombieDecisionEngine
    {
        public static void StepZombie(
            SimZombieAgent z,
            float dt,
            IReadOnlyList<ZombieTargetCandidate> candidates,
            INavQuery nav,
            ILineOfSight los,
            GameSimTuning tuning,
            DeterministicRng rng,
            long tick,
            ISimIntentSink intents,
            List<SimVec3> pathScratch)
        {
            if (z == null || z.Health <= 0f) return;
            if (z.AttackCooldown > 0f) z.AttackCooldown = SimMath.Max(0f, z.AttackCooldown - dt);

            var detectR = tuning != null ? tuning.ZombieDetectRadiusMeters : 34f;
            var biteR = tuning != null ? tuning.ZombieBiteRadiusMeters : 2.1f;
            var chaseSpeed = tuning != null ? tuning.ZombieSpeedMps : 2.65f;
            z.VisionRangeMeters = detectR;

            var bestIdx = SelectTarget(z, candidates, detectR, los);
            if (bestIdx >= 0)
            {
                var target = candidates[bestIdx];
                z.TargetActorId = target.ActorId;
                z.LastKnownTarget = target.Position;
                z.Alertness01 = SimMath.Clamp01(z.Alertness01 + dt * 1.4f);

                var dist = SimVec3.DistanceXZ(z.Position, target.Position);
                if (dist <= biteR)
                {
                    z.State = ZombieAiState.Attack;
                    z.Speed = 0f;
                    z.YawDeg = SimMath.YawDegFromXZ(target.Position.x - z.Position.x, target.Position.z - z.Position.z);
                    if (z.AttackCooldown <= 0f)
                    {
                        z.AttackCooldown = 1.1f;
                        var swing = CombatDecisionCore.ResolveMeleeSwing(rng, MeleeClass.Unarmed, 14f, 18f, 22f, 12f, 10f, false, 0f);
                        intents?.Emit(new SimIntent(tick, SimIntentKind.Attack, new SimId(z.Id), new SimId(target.ActorId),
                            target.Position, swing.FinalDamage, swing.Band == MeleeOutcome.Miss ? "zombie_miss" : "zombie_bite"));
                    }
                    return;
                }

                z.State = ZombieAiState.Chase;
                SteerTowards(z, target.Position, chaseSpeed, dt, nav, pathScratch);
                intents?.Emit(new SimIntent(tick, SimIntentKind.MoveTo, new SimId(z.Id), new SimId(target.ActorId),
                    z.Position, z.Speed, "zombie_chase"));
                return;
            }

            if (z.Alertness01 > 0.15f && SimVec3.DistanceXZ(z.Position, z.LastKnownTarget) > 1.5f)
            {
                z.Alertness01 = SimMath.Max(0f, z.Alertness01 - dt * 0.25f);
                z.State = ZombieAiState.Investigate;
                SteerTowards(z, z.LastKnownTarget, chaseSpeed * 0.65f, dt, nav, pathScratch);
                return;
            }

            z.TargetActorId = -1;
            z.Alertness01 = SimMath.Max(0f, z.Alertness01 - dt * 0.35f);
            z.State = ZombieAiState.Wander;
            var turnJitter = rng != null ? ((float)rng.NextDouble() - 0.5f) * 65f * dt : 0f;
            z.WanderYawDeg = SimMath.Repeat(z.WanderYawDeg + turnJitter, 360f);
            z.YawDeg = z.WanderYawDeg;
            z.Speed = chaseSpeed * 0.32f;
            var fwd = SimMath.ForwardXZFromYawDeg(z.YawDeg);
            var nextPos = new SimVec3(z.Position.x + fwd.x * z.Speed * dt, z.Position.y, z.Position.z + fwd.y * z.Speed * dt);
            if (nav == null || nav.TrySample(nextPos, 1.2f, -1, out nextPos))
                z.Position = nextPos;
            else
                z.WanderYawDeg = SimMath.Repeat(z.WanderYawDeg + 140f, 360f);
        }

        private static int SelectTarget(SimZombieAgent z, IReadOnlyList<ZombieTargetCandidate> candidates,
            float detectRadius, ILineOfSight los)
        {
            if (candidates == null || candidates.Count == 0) return -1;
            var bestIdx = -1;
            var bestScore = float.MaxValue;
            var fwd = SimMath.ForwardXZFromYawDeg(z.YawDeg);
            var cosHalf = SimMath.Cos(z.VisionHalfFovDeg * SimMath.Deg2Rad);

            for (var i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                var dx = c.Position.x - z.Position.x;
                var dz = c.Position.z - z.Position.z;
                var d2 = dx * dx + dz * dz;
                var maxR = c.IsNoise ? detectRadius * 1.15f : detectRadius;
                if (d2 > maxR * maxR) continue;

                var d = SimMath.Sqrt(d2);
                // Close hearing/proximity awareness (< 7.5m) works 360 deg; farther targets require vision cone.
                if (d > 7.5f && !c.IsNoise)
                {
                    var dot = (dx * fwd.x + dz * fwd.y) / SimMath.Max(0.001f, d);
                    if (dot < cosHalf) continue;
                }

                if (los != null && !c.IsNoise && los.Blocked(z.Position, c.Position)) continue;

                var priorityBias = c.IsPlayer ? 0.85f : (c.IsSquad ? 0.90f : 1.0f);
                var score = d * priorityBias;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        private static void SteerTowards(SimZombieAgent z, SimVec3 goal, float speed, float dt,
            INavQuery nav, List<SimVec3> pathScratch)
        {
            var waypoint = goal;
            if (nav != null && pathScratch != null && nav.TryPath(z.Position, goal, -1, pathScratch) && pathScratch.Count >= 2)
                waypoint = pathScratch[1];

            var dx = waypoint.x - z.Position.x;
            var dz = waypoint.z - z.Position.z;
            var dist = SimMath.Sqrt(dx * dx + dz * dz);
            if (dist < 0.1f) { z.Speed = 0f; return; }

            z.YawDeg = SimMath.YawDegFromXZ(dx, dz);
            z.Speed = speed;
            var step = SimMath.Min(dist, speed * dt);
            var next = new SimVec3(z.Position.x + (dx / dist) * step, waypoint.y, z.Position.z + (dz / dist) * step);
            if (nav != null && nav.TrySample(next, 1.5f, -1, out var snapped)) next = snapped;
            z.Position = next;
        }
    }
}
