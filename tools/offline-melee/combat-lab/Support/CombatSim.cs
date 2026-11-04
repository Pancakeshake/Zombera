// Scenario driver. Not product code: it plays the role of the shipped AI callers at their shipped cadences
// and calls the REAL entry points (TryStartEncounter, UnitCombat.Attack/ExecuteAttack, manager.Update).
//
//   S1  one zombie vs one survivor
//   S2  six zombies vs one survivor (swarm)
//   S3  one survivor with squad AI (0.2 s tick + 0.5 s auto-engage scan) and one zombie
//   S4  one player-kind unit vs one zombie, encounter only (control)

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;

namespace Zombera.OfflineCombat
{
    public enum Scenario
    {
        S1,
        S2,
        S3,
        S4
    }

    public sealed class SimResult
    {
        public Scenario Scenario;
        public string ProfileName;
        public float TimeScale;
        public int Seed;
        public float DurationSeconds;
        public Unit Survivor;
        public Unit Zombie;
        public IReadOnlyList<Unit> Units;
        public List<RecordedAttack> Attacks;
        public List<RecordedSwing> Swings;
        public List<int> StartedEncounters;

        public string Label =>
            $"{Scenario} profile={ProfileName} timeScale={TimeScale:0.##} seed={Seed}";
    }

    public static class CombatSim
    {
        public const float DefaultDurationSeconds = 10f;
        public const float ZombieAiTickSeconds = 0.4f;
        public const float SquadAiTickSeconds = 0.2f;
        public const float AutoEngageScanSeconds = 0.5f;

        public static SimResult Run(Scenario scenario, FrameProfile profile, float timeScale, int seed,
            float durationSeconds = DefaultDurationSeconds, bool wireSwingAnimators = false)
        {
            SimRandom.Reseed(seed);
            var clock = new SimClock();
            clock.Reset(timeScale);
            SimClockHost.Current = clock;

            var world = BuildWorld(scenario, out var survivor, out var zombies, out var targets, wireSwingAnimators);
            CombatRecorder.Begin(world);

            var scheduler = new CombatTickScheduler();
            var manager = new CombatEncounterManager();
            Reflect.Set(manager, "tickScheduler", scheduler);
            // The harness constructs the manager instead of Awake()ing it; UnitCombat resolves Instance for
            // direct-route requests, so publish it the same way Awake would.
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", manager);
            manager.RandomSource = new SystemRandomSource(seed);

            Drive(scenario, profile, clock, manager, survivor, zombies, targets, durationSeconds);

            return new SimResult
            {
                Scenario = scenario,
                ProfileName = profile.Name,
                TimeScale = timeScale,
                Seed = seed,
                DurationSeconds = durationSeconds,
                Survivor = survivor,
                Zombie = zombies.Count > 0 ? zombies[0] : null,
                Units = world,
                Attacks = new List<RecordedAttack>(CombatRecorder.Attacks),
                Swings = new List<RecordedSwing>(CombatRecorder.Swings),
                StartedEncounters = new List<int>(CombatRecorder.StartedEncounters)
            };
        }

        private static List<Unit> BuildWorld(Scenario scenario, out Unit survivor, out List<Unit> zombies,
            out List<UnitHealth> targets, bool wireSwingAnimators)
        {
            var units = new List<Unit>();
            var isPlayer = scenario == Scenario.S4;
            survivor = Spawn(isPlayer ? "player" : "survivor", isPlayer ? UnitKind.PlayerUnarmed : UnitKind.Survivor,
                Vector3.zero, Vector3.forward,
                isPlayer ? UnitRole.Player : UnitRole.Survivor, UnitFaction.Survivor, wireSwingAnimators);
            units.Add(survivor);

            zombies = new List<Unit>();
            targets = new List<UnitHealth>();
            var count = scenario == Scenario.S2 ? 6 : 1;

            for (var i = 0; i < count; i++)
            {
                // All within the 1.4 m engage range of the survivor; the survivor faces +Z.
                var angle = count == 1 ? 0f : i * (2f * Mathf.PI / count);
                var position = new Vector3(Mathf.Sin(angle) * 0.9f, 0f, Mathf.Cos(angle) * 0.9f);
                var zombie = Spawn($"zombie-{i}", UnitKind.Zombie, position, (Vector3.zero - position).normalized,
                    UnitRole.Zombie, UnitFaction.Zombie, wireSwingAnimators);
                zombies.Add(zombie);
                targets.Add(zombie.Health);
                units.Add(zombie);
            }

            return units;
        }

        private static Unit Spawn(string objectName, UnitKind kind, Vector3 position, Vector3 forward,
            UnitRole role, UnitFaction faction, bool wireSwingAnimators)
        {
            var go = new GameObject(objectName);
            var unit = go.AddComponent<Unit>();
            unit.Role = role;
            unit.Faction = faction;
            unit.IsAlive = true;

            var stats = go.AddComponent<UnitStats>();
            var inventory = go.AddComponent<UnitInventory>();
            var health = go.AddComponent<UnitHealth>();
            var controller = go.AddComponent<UnitController>();
            health.Owner = unit;

            unit.Stats = stats;
            unit.Inventory = inventory;
            unit.Health = health;
            unit.Controller = controller;

            var combat = go.AddComponent<UnitCombat>();
            Reflect.Call(combat, "Awake");
            unit.Combat = combat;

            go.transform.position = position;
            go.transform.forward = forward;
            if (wireSwingAnimators) F7SwingHarness.Attach(go, unit);
            CombatRecorder.RegisterKind(unit, kind);
            return unit;
        }

        private static void Drive(Scenario scenario, FrameProfile profile, SimClock clock,
            CombatEncounterManager manager, Unit survivor, List<Unit> zombies, List<UnitHealth> targets,
            float durationSeconds)
        {
            var squadAi = scenario == Scenario.S3;
            var zombieTimers = new float[zombies.Count];
            // Shipped effective AI intervals (ZombieSpawner divides defaultAiTickInterval by aggression):
            // 0.40 s default, 0.53 s slow, 0.15 s aggressive.
            var zombieInterval = scenario switch
            {
                Scenario.S2 => 0.53f,
                Scenario.S3 => 0.15f,
                _ => 0.40f
            };
            for (var i = 0; i < zombieTimers.Length; i++) zombieTimers[i] = i * 0.05f;

            var squadTimer = 0f;
            var nextScanAt = 0f;
            var damageableTargets = new List<IDamageable>(targets.Count);
            foreach (var health in targets) damageableTargets.Add(health);

            var maxFrames = 300000;
            for (var frame = 0; frame < maxFrames && clock.Time < durationSeconds; frame++)
            {
                clock.Step(profile.NextUnscaledDelta(clock.FrameCount));

                // The shipped UnitController.SpeedSprintStamina ticks idle regen; without it the
                // P2 stamina gate starves every long regression run.
                RegenStamina(survivor, clock.DeltaTime);
                for (var z = 0; z < zombies.Count; z++) RegenStamina(zombies[z], clock.DeltaTime);

                TickZombieAi(manager, survivor, zombies, zombieTimers, zombieInterval, clock.DeltaTime);

                if (squadAi)
                {
                    squadTimer += clock.DeltaTime;
                    if (squadTimer >= SquadAiTickSeconds)
                    {
                        squadTimer = 0f; // SquadController.cs:73 resets rather than subtracting
                        CombatRecorder.Route = AttackRoute.Direct;
                        survivor.Combat.ExecuteAttack(targets);
                    }

                    if (clock.Time >= nextScanAt)
                    {
                        nextScanAt = clock.Time + AutoEngageScanSeconds;
                        CombatRecorder.Route = AttackRoute.Direct;
                        survivor.Combat.Attack(damageableTargets);
                    }
                }

                CombatRecorder.Route = AttackRoute.Encounter;
                Reflect.Call(manager, "Update");
            }

            CombatRecorder.Route = AttackRoute.Direct;
        }

        private static void RegenStamina(Unit unit, float deltaTime)
        {
            var stats = unit != null ? unit.Stats : null;
            if (stats != null) stats.RegenStamina(stats.StaminaRegenPerSecondIdle * deltaTime);
        }

        private static void TickZombieAi(CombatEncounterManager manager, Unit survivor, List<Unit> zombies,
            float[] timers, float interval, float deltaTime)
        {
            for (var i = 0; i < zombies.Count; i++)
            {
                timers[i] += deltaTime;
                if (timers[i] < interval) continue;

                timers[i] -= interval;

                // ZombieController.cs:316-331 gate: only a zombie that is not already an initiator opens one.
                if (!zombies[i].IsAlive || manager.IsUnitInEncounter(zombies[i])) continue;

                manager.TryStartEncounter(zombies[i], survivor);
            }
        }
    }
}
