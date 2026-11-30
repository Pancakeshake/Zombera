// CombatArenaSim.MutationBridge.cs — Non-mutated partial helper inside tools/orch-mutation/combat/sut/
// allowing fast, deterministic unit tests of CombatArenaSim.Combat.cs without touching Assets/.

using System.Collections.Generic;
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class CombatArenaSim
    {
        public void MutationReset(long tick = 10, float timeSec = 0.5f)
        {
            _fighters.Clear();
            _walls.Clear();
            _projectiles.Clear();
            _events.Clear();
            _visualGhosts = 0;
            _phantomHits = 0;
            Tick = tick;
            TimeSec = timeSec;
            IsFinished = false;
        }

        public void MutationAddFighter(ArenaFighterState fighter) => _fighters.Add(fighter);

        public void MutationAddWall(ArenaWall wall) => _walls.Add(wall);

        public void MutationAddProjectile(ArenaProjectile projectile) => _projectiles.Add(projectile);

        public void MutationAddEvent(CombatTraceEvent ev) => _events.Add(ev);

        public int MutationVisualGhosts => _visualGhosts;

        public void MutationEvaluateActiveSwingTraces() => EvaluateActiveSwingTraces();

        public void MutationStepProjectiles() => StepProjectiles();

        public bool MutationCheckWallBounce(ArenaFighterState atk, SimVec3 baseW, SimVec3 tipW) =>
            CheckWallBounce(atk, baseW, tipW);

        public void MutationAuditVisualGhost(
            ArenaFighterState atk,
            ArenaFighterState def,
            in BodyZoneContactResult contact,
            bool wasBlocked,
            bool wasDodging,
            int eventsBefore) =>
            AuditVisualGhost(atk, def, in contact, wasBlocked, wasDodging, eventsBefore);

        public void MutationTryRollZombieGrab(ArenaFighterState zombie, ArenaFighterState victim) =>
            TryRollZombieGrab(zombie, victim);

        public static int MutationComputeMaxCleave(ArenaFighterState atk, in WeaponCombatSpec spec) =>
            ComputeMaxCleave(atk, in spec);

        public void MutationSweepAgainstCandidates(
            ArenaFighterState atk,
            in WeaponCombatSpec spec,
            SimVec3 baseW,
            SimVec3 tipW,
            float handSpeed,
            int maxCleave) =>
            SweepAgainstCandidates(atk, in spec, baseW, tipW, handSpeed, maxCleave);
    }
}
