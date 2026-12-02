// GodotAdvancedCombatSystem.SelfTest.cs — Milestone G49 / L17 headless verification for
// bows/mounted archery + draw-tension arc preview, RPG/grenade blast chains, deployed traps
// with arm/trigger feedback, snappy shield parry stagger + impact hit-stop + stamina polish,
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

            // 5. L17 Parry stagger window + hit-stop + bow draw-tension arc + trap arm/trigger feedback
            var parryTrapOk = VerifyParryBowArcAndTrapFeel(origin);

            // 6. Persistent Shell Casing Piles ring-buffer cap (<=256)
            ClearPools();
            for (var i = 0; i < 310; i++)
                DropSpentCasing(origin, (ShellCasingCaliber)(i % 4));
            FlushMultiMeshes();
            var casingPilesOk = ActiveCasingCount == MaxShellCasings && (_casingMm == null || _casingMm.VisibleInstanceCount == MaxShellCasings);

            ClearPools();
            FlushMultiMeshes();
            var ok = bowMountedOk && rpgBlastOk && trapsOk && shieldParryOk && casingPilesOk && parryTrapOk;
            return new AdvancedCombatSelfTestResult(ok, bowMountedOk, rpgBlastOk, trapsOk, shieldParryOk, casingPilesOk, parryTrapOk);
        }

        private bool VerifyParryBowArcAndTrapFeel(Vector3 origin)
        {
            ClearPools();
            _shield.Reset();

            // A) Snappy parry stagger window + hit-stop + lower stamina cost than passive block
            BeginShieldBlock();
            StepShield(0.08f);
            var inWindow = _shield.IsInParryWindow;
            var staBeforeParry = _shield.BlockStamina;
            ResolveIncomingMeleeHit(40f, out var pHit, out _);
            var parryStaCost = staBeforeParry - _shield.BlockStamina;
            var parryFeelOk = inWindow && pHit
                && _shield.IsCounterStaggerActive && _shield.CounterStaggerRemainingSec >= 1.25f
                && _shield.ParryFeedbackSec > 0.25f
                && IsHitStopActive && HitStopRemainingSec >= 0.05f && CombatTimeScale < 0.2f;

            // Hit-stop cleanly decays back to 1.0x after unscaled step
            Tick(0.08f);
            var hitStopClearedOk = !IsHitStopActive && MathF.Abs(CombatTimeScale - 1.0f) < 0.01f;

            StepShield(0.25f);
            var staBeforeBlock = _shield.BlockStamina;
            ResolveIncomingMeleeHit(40f, out _, out var bHit);
            var blockStaCost = staBeforeBlock - _shield.BlockStamina;
            var staminaCostOrderOk = bHit && parryStaCost > 0f && parryStaCost < blockStaCost;
            EndShieldBlock();

            // B) Bow draw-tension ramp + ballistic arc preview + sweet-spot release stamina cost
            BeginBowDraw(origin, new Vector3(1f, 0.22f, 0f), ArcheryWeaponKind.CompoundBow);
            var lowTension = _bowDraw.Tension01;
            UpdateBowDraw(0.68f, origin, new Vector3(1f, 0.22f, 0f));
            FlushMultiMeshes();
            var arcPreviewOk = _bowDraw.IsDrawing && _bowDraw.Tension01 > lowTension + 0.45f
                && _bowDraw.IsSweetSpot && _bowDraw.ArcSampleCount >= 6 && _bowDraw.PredictedRangeM > 15f
                && (_bowArcMm == null || _bowArcMm.VisibleInstanceCount >= 6);
            var staBeforeShot = _shield.BlockStamina;
            var shot = ReleaseBowDraw(isMounted: false);
            FlushMultiMeshes();
            var bowReleaseOk = shot.Active && !_bowDraw.IsDrawing && _shield.BlockStamina < staBeforeShot
                && (_bowArcMm == null || _bowArcMm.VisibleInstanceCount == 0);

            // C) Trap arming timer progression + armed spark/counter + trigger hit-stop/feedback
            var trapPos = origin + new Vector3(22f, 0f, -18f);
            var deployed = DeployTrap(trapPos, DeployedTrapKind.BearTrap);
            var startsUnarmed = !deployed.Armed && deployed.ArmProgress01 < 0.1f;
            var prematureRes = TriggerTrapCheck(8801, trapPos, forceArmed: false);
            StepTraps(0.65f);
            var armedOk = startsUnarmed && !prematureRes.Triggered && TrapsArmedCount >= 1 && LastTrapFeedbackSec > 0.1f;
            var liveTrigger = TriggerTrapCheck(8802, trapPos, forceArmed: false);
            var trapTriggerFeelOk = liveTrigger.Triggered && TrapsTriggeredCount >= 1 && LastTrapFeedbackSec > 0.4f && IsHitStopActive;

            return parryFeelOk && hitStopClearedOk && staminaCostOrderOk
                && arcPreviewOk && bowReleaseOk && armedOk && trapTriggerFeelOk;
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
