// GodotAdvancedCombatSystem.SelfTest.cs — Milestone G49 headless verification for bows/mounted archery,
// RPG/grenade blast chains (G24 destruction + G33 fire + G32 gore), base traps, shield block/parry,
// and 256-cap spent shell casing piles.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotAdvancedCombatSystem
    {
        public AdvancedCombatSelfTestResult RunHeadlessSelfTest()
        {
            var origin = ResolvePlayerPos() + new Vector3(0f, 1.4f, 0f);

            // 1. Bow draw, mounted bonus, silent (<8m) noise & arrow stick/recovery
            var footShot = DrawAndFireBow(origin, new Vector3(1f, 0.1f, 0f), 1.0f, isMounted: false, isCrossbow: false);
            var mountedShot = DrawAndFireBow(origin, new Vector3(1f, -0.35f, 0f), 1.0f, isMounted: true, isCrossbow: false);
            for (var i = 0; i < 40; i++) StepArrows(0.05f);
            var bowMountedOk = mountedShot.IsMountedShot && mountedShot.Damage > footShot.Damage * 1.15f
                && mountedShot.NoiseRadiusM < 8.0f && mountedShot.Recoverable;

            // 2. RPG blast hitting G24 building + G33 fire + G32 gore
            var bldgPos = FindNearestBuildingPos(origin);
            var rpg = LaunchExplosive(bldgPos + new Vector3(0f, 1.5f, -4f), Vector3.Back, isRpg: true);
            var blast = DetonateExplosive(bldgPos, rpg.BlastRadiusM, rpg.BlastDamage, explicitGoreActorId: 888049);
            var rpgBlastOk = rpg.IsRpg && rpg.BlastRadiusM >= 7.5f && blast.DamagedBuilding && blast.IgnitedFire && blast.TriggeredGore;

            // 3. Deployed Base Traps: BearTrap immobilize+bleed, TripwireMine explode, TinCanAlarm 45m
            var tPos = origin + new Vector3(14f, 0f, 14f);
            DeployTrap(tPos, DeployedTrapKind.BearTrap);
            var bearRes = TriggerTrapCheck(7701, tPos, forceArmed: true);
            DeployTrap(tPos + new Vector3(4f, 0f, 0f), DeployedTrapKind.TripwireMine);
            var mineRes = TriggerTrapCheck(7702, tPos + new Vector3(4f, 0f, 0f), forceArmed: true);
            DeployTrap(tPos + new Vector3(8f, 0f, 0f), DeployedTrapKind.TinCanAlarm);
            var alarmRes = TriggerTrapCheck(7703, tPos + new Vector3(8f, 0f, 0f), forceArmed: true);
            var trapsOk = bearRes.Triggered && bearRes.ImmobilizeSec >= 4f && bearRes.BleedApplied
                && mineRes.Triggered && mineRes.DetonatedExplosive
                && alarmRes.Triggered && alarmRes.AlertRadiusM >= 45f;

            // 4. Shield timed parry (<=0.22s -> 0 dmg + counter-stagger) & normal block (75% mitigation)
            _shield.Reset();
            BeginShieldBlock();
            StepShield(0.10f);
            var parryDmg = ResolveIncomingMeleeHit(40f, out var parried, out _);
            var parryOk = parried && parryDmg == 0f && _shield.LastStaggerTriggered;
            StepShield(0.30f);
            var blockDmg = ResolveIncomingMeleeHit(40f, out var parried2, out var blocked);
            var blockOk = !parried2 && blocked && MathF.Abs(blockDmg - 10f) < 0.01f;
            EndShieldBlock();
            var shieldParryOk = parryOk && blockOk;

            // 5. Persistent Shell Casing Piles ring-buffer cap (<=256)
            ClearPools();
            for (var i = 0; i < 310; i++)
                DropSpentCasing(origin, (ShellCasingCaliber)(i % 4));
            FlushMultiMeshes();
            var casingPilesOk = ActiveCasingCount == MaxShellCasings && (_casingMm == null || _casingMm.VisibleInstanceCount == MaxShellCasings);

            ClearPools();
            FlushMultiMeshes();
            var ok = bowMountedOk && rpgBlastOk && trapsOk && shieldParryOk && casingPilesOk;
            return new AdvancedCombatSelfTestResult(ok, bowMountedOk, rpgBlastOk, trapsOk, shieldParryOk, casingPilesOk);
        }

        private Vector3 FindNearestBuildingPos(Vector3 near)
        {
            var bldgs = _host?.WorldScene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return near + new Vector3(6f, 0f, 0f);
            var bestIdx = 0; var bestD2 = float.MaxValue;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var dx = bldgs[i].X - near.X; var dz = bldgs[i].Z - near.Z;
                var d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
            }
            var b = bldgs[bestIdx];
            return new Vector3(b.X, SampleGroundY(b.X, b.Z) + 1.0f, b.Z);
        }
    }
}
