// GodotFirearmsBallisticsSystem.SelfTest.cs — Headless smoke verification for Milestone G35:
// Glock bloom/reload/dry-click, Shotgun 8-pellet spread + tracers, Wood/Concrete penetration +
// G24 building wall damage, and Suppressed (18m) vs Rifle (140m) acoustic horde aggro ratio.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFirearmsBallisticsSystem
    {
        public BallisticsSelfTestResult RunHeadlessSelfTest()
        {
            if (_slots == null) return new BallisticsSelfTestResult(false, 0, false, false, false, 0, false);

            var savedIdx = _equippedIdx;
            var savedClock = _clockSec;
            var savedReloadClock = _reloadClockSec;
            var cx = _host?.CityCenter.X ?? 0f;
            var cz = _host?.CityCenter.Y ?? 0f;
            var baseOrigin = new Vector3(cx, SampleGroundY(cx, cz) + 1.35f, cz);

            _inSelfTest = true;
            try
            {
                var reloadOk = TestGlockBloomAndReload(baseOrigin, out var reloadAnimTriggered);
                var reloadNoLoopOk = TestReloadCompletesNoLoop();
                var skillReloadScalingOk = TestSkillReloadScaling();
                var (shotgunPellets, tracersOk) = TestShotgunSpreadAndTracers(baseOrigin);
                var visualConvergeOk = TestVisualTracerConvergenceAndJuice(baseOrigin, out var tracerHitDeltaM);
                var liveSurfaceOk = GodotPlaytestController.TestShotSurfaceRouting(this);
                var bareFloorOk = TestBareFloorImpact(baseOrigin);
                var penetrationOk = TestCoverPenetrationAndBuildingDamage(baseOrigin) && liveSurfaceOk && bareFloorOk;
                GD.Print($"[BallisticSurfaces] LiveRouting={liveSurfaceOk} BareFloor={bareFloorOk} PhysicalCover={penetrationOk}");
                var noiseRatioOk = TestSuppressedVsRifleNoiseAggro(baseOrigin);
                var civSightOk = TestGunfireCivilianReactionsAndSight(baseOrigin);

                GD.Print(
                    $"[BallisticsL4] TracerHitDeltaM={tracerHitDeltaM:F3} ReloadAnimTriggered={reloadAnimTriggered} " +
                    $"VisualConvergeOk={visualConvergeOk} ReloadCompletesNoLoopOk={reloadNoLoopOk} SkillReloadScalingOk={skillReloadScalingOk}");
                var allTracersOk = tracersOk && visualConvergeOk && tracerHitDeltaM < 0.05f;
                var allReloadOk = reloadOk && reloadAnimTriggered && reloadNoLoopOk && skillReloadScalingOk;
                var ok = FirearmBallisticsCatalog.WeaponCount == 5 && allTracersOk && allReloadOk
                    && penetrationOk && shotgunPellets == 8 && noiseRatioOk && civSightOk;
                return new BallisticsSelfTestResult(ok, FirearmBallisticsCatalog.WeaponCount, allTracersOk, allReloadOk, penetrationOk, shotgunPellets, noiseRatioOk);
            }
            finally
            {
                _inSelfTest = false;
                DebugFirearmsLevelOverride = null;
                DebugMoveSpeedMpsOverride = null;
                _coverSlabs.Clear();
                _syntheticZombies.Clear();
                Array.Clear(_projectiles, 0, MaxProjectiles);
                ActiveProjectileCount = 0;
                _vfx.ClearTransientPools();
                ClearShotJuice();
                ResetAllSlots();
                _equippedIdx = savedIdx;
                _clockSec = savedClock;
                _reloadClockSec = savedReloadClock;
            }
        }

        private bool TestGlockBloomAndReload(Vector3 origin, out bool reloadAnimTriggered)
        {
            ReloadAnimTriggered = false;
            ReloadAnimTriggerCount = 0;
            DebugFirearmsLevelOverride = 10;
            DebugMoveSpeedMpsOverride = 0f;
            EquipWeapon(FirearmArchetypeId.Glock9mm);
            var slot = _slots[_equippedIdx];
            var r0 = FireShot(origin, Vector3.Forward, forceNoJam: true, injectNoise: false);
            var bloomAfter1 = slot.Bloom.Degrees;
            var r1 = FireShot(origin, Vector3.Forward, forceNoJam: true, injectNoise: false);
            var bloomGrew = r0.Fired && r1.Fired && slot.Bloom.Degrees > bloomAfter1 && bloomAfter1 > 0.5f;

            while (!slot.Magazine.IsEmpty) FireShot(origin, Vector3.Forward, forceNoJam: true, injectNoise: false);
            var reserveBefore = slot.Magazine.Reserve;
            var emptyTrigger = FireShot(origin, Vector3.Forward, forceNoJam: true, injectNoise: false);
            var reloadStarted = emptyTrigger.ReloadTriggered || TryReload();
            reloadAnimTriggered = ReloadAnimTriggered && ReloadAnimTriggerCount >= 1;
            var elapsed = 0f;
            var sawMidReloadProgress = false;
            var maxWait = MathF.Max(slot.Profile.ReloadSec, LastReloadDurationSec) + 0.8f;
            while (slot.Reload.IsReloading && elapsed < maxWait)
            {
                Tick(0.10f);
                elapsed += 0.10f;
                var prog = ReloadProgress01;
                if (slot.Reload.IsReloading && prog > 0.05f && prog < 0.95f) sawMidReloadProgress = true;
            }
            var refilled = !slot.Reload.IsReloading && !_vfx.IsReloadIndicatorActive
                && slot.Magazine.Rounds == slot.Profile.MagSize && slot.Magazine.Reserve < reserveBefore;

            _slots[_equippedIdx] = new WeaponSlot(slot.Profile, initialRounds: 0, initialReserve: 0);
            var dryRes = FireShot(origin, Vector3.Forward, forceNoJam: true, injectNoise: false);
            DebugFirearmsLevelOverride = null;
            DebugMoveSpeedMpsOverride = null;
            return bloomGrew && reloadStarted && reloadAnimTriggered && sawMidReloadProgress && refilled && dryRes.DryClick && !dryRes.Fired;
        }

        private bool TestReloadCompletesNoLoop()
        {
            EquipWeapon(FirearmArchetypeId.Glock9mm);
            var p = _slots[_equippedIdx].Profile;
            var glock17 = new FirearmBallisticsProfile
            {
                Id = p.Id, DisplayName = "Glock 17 9mm", ShortTag = p.ShortTag,
                FirearmClass = p.FirearmClass, FireMode = p.FireMode, Caliber = p.Caliber,
                MuzzleVelocityMps = p.MuzzleVelocityMps, RoundsPerMinute = p.RoundsPerMinute,
                MagSize = 17, InitialReserve = 60, ReloadSec = p.ReloadSec, BaseDamage = p.BaseDamage,
                EffectiveRangeM = p.EffectiveRangeM, MaxRangeM = p.MaxRangeM,
                RecoilPerShotDeg = p.RecoilPerShotDeg, MaxBloomDeg = p.MaxBloomDeg,
                BloomRecoveryDegPerSec = p.BloomRecoveryDegPerSec, PenetrationPower = p.PenetrationPower,
                PelletCount = 1, NoiseRadiusM = p.NoiseRadiusM, NoiseDecibels = p.NoiseDecibels
            };
            _slots[_equippedIdx] = new WeaponSlot(glock17, initialRounds: 0, initialReserve: 60);
            DebugFirearmsLevelOverride = 10;
            DebugMoveSpeedMpsOverride = 0f;

            var completedBefore = ReloadCompletedCount;
            var triggersBefore = ReloadAnimTriggerCount;
            var startedOnce = TryReload() && IsReloading && !TryReload();

            var ticks = 0;
            while (IsReloading && ticks < 80) { Tick(0.05f); ticks++; }

            var slot = _slots[_equippedIdx];
            var refilledExact = !IsReloading && ticks > 0 && ticks < 80
                && slot.Magazine.Rounds == 17 && slot.Magazine.Reserve == 43
                && ReloadCompletedCount == completedBefore + 1
                && ReloadAnimTriggerCount == triggersBefore + 1;

            var reentered = false;
            for (var i = 0; i < 30; i++) { Tick(0.05f); if (IsReloading) reentered = true; }

            _slots[_equippedIdx] = new WeaponSlot(glock17, initialRounds: 0, initialReserve: 0);
            var zeroReserveBlocked = !TryReload() && !IsReloading;
            for (var i = 0; i < 10; i++) { Tick(0.05f); if (IsReloading) zeroReserveBlocked = false; }

            DebugFirearmsLevelOverride = null;
            DebugMoveSpeedMpsOverride = null;
            return startedOnce && refilledExact && !reentered
                && ReloadCompletedCount == completedBefore + 1
                && ReloadAnimTriggerCount == triggersBefore + 1
                && zeroReserveBlocked;
        }

        private bool TestSkillReloadScaling()
        {
            EquipWeapon(FirearmArchetypeId.Glock9mm);
            var baseSec = _slots[_equippedIdx].Profile.ReloadSec;
            var d1 = ComputeSkillScaledReloadSec(baseSec, 1);
            var d10 = ComputeSkillScaledReloadSec(baseSec, 10);
            var d50 = ComputeSkillScaledReloadSec(baseSec, 50);
            var d100 = ComputeSkillScaledReloadSec(baseSec, 100);
            var curveOk = d1 > d10 && d10 > d50 && d50 > d100
                && MathF.Abs(d1 / baseSec - 1.22f) < 0.01f && MathF.Abs(d10 / baseSec - 1.00f) < 0.01f
                && MathF.Abs(d50 / baseSec - 0.78f) < 0.01f && MathF.Abs(d100 / baseSec - 0.58f) < 0.01f;

            var (lv1Sec, lv1MoveMult, lv1Rate, lv1Done) = MeasureReloadWhileMoving(firearmsLevel: 1, moveSpeedMps: 4.5f);
            var (lv50Sec, lv50MoveMult, lv50Rate, lv50Done) = MeasureReloadWhileMoving(firearmsLevel: 50, moveSpeedMps: 4.5f);
            var (lv1StandSec, _, lv1StandRate, lv1StandDone) = MeasureReloadWhileMoving(firearmsLevel: 1, moveSpeedMps: 0f);

            var fasterReload = lv50Done && lv1Done && lv50Sec < lv1Sec - 0.35f;
            var fasterMove = lv50MoveMult > lv1MoveMult + 0.05f && lv1MoveMult >= 0.69f && lv50MoveMult <= 0.95f;
            var movingPenaltyOk = lv1StandDone && lv1Rate < lv1StandRate && lv50Rate > lv1Rate && lv1Sec > lv1StandSec;
            var idleRestoresSpeed = !IsReloading && MathF.Abs(ActiveReloadMoveSpeedMultiplier - 1.0f) < 0.001f;

            DebugFirearmsLevelOverride = null;
            DebugMoveSpeedMpsOverride = null;
            return curveOk && fasterReload && fasterMove && movingPenaltyOk && idleRestoresSpeed;
        }

        private (float ElapsedSec, float MoveMult, float ProgressRate, bool CompletedCleanly) MeasureReloadWhileMoving(
            int firearmsLevel, float moveSpeedMps)
        {
            var prof = FirearmBallisticsCatalog.For(FirearmArchetypeId.Glock9mm);
            _slots[_equippedIdx] = new WeaponSlot(prof, initialRounds: 0, initialReserve: 60);
            DebugFirearmsLevelOverride = firearmsLevel;
            DebugMoveSpeedMpsOverride = moveSpeedMps;
            if (!TryReload()) return (0f, 1f, 1f, false);

            var moveMult = ActiveReloadMoveSpeedMultiplier;
            var rate = 1f;
            var elapsed = 0f;
            var sampledRate = false;
            while (IsReloading && elapsed < 6.0f)
            {
                Tick(0.05f);
                elapsed += 0.05f;
                if (!sampledRate && IsReloading) { rate = ActiveReloadProgressRate; sampledRate = true; }
            }
            var done = !IsReloading && _slots[_equippedIdx].Magazine.Rounds == prof.MagSize
                && _slots[_equippedIdx].Magazine.Reserve == 60 - prof.MagSize;
            return (elapsed, moveMult, rate, done);
        }

        private bool TestVisualTracerConvergenceAndJuice(Vector3 origin, out float tracerHitDeltaM)
        {
            _coverSlabs.Clear();
            _syntheticZombies.Clear();
            ClearShotJuice();
            EquipWeapon(FirearmArchetypeId.Glock9mm);

            // Place target zombie slightly off raw forward aim (Probe 08 scenario): tracer must converge dead-on.
            var farOrigin = origin + new Vector3(45f, 0f, 45f);
            var zombieFeet = farOrigin + new Vector3(-2.6f, -1.35f, -11.0f);
            var expectedTarget = zombieFeet + new Vector3(0f, ZombieAimHeightM, 0f);
            _syntheticZombies.Add(zombieFeet);

            var burstsBefore = TotalMuzzleBursts;
            var killsBefore = VisualZombieKills;
            FireVisualShot(farOrigin, Vector3.Forward, 32f);
            FireVisualShot(farOrigin, Vector3.Forward, 32f);
            TickShotJuice(0.03f);

            tracerHitDeltaM = LastTracerEnd.DistanceTo(expectedTarget);
            var hitExact = tracerHitDeltaM < 0.05f && LastTracerHitDeltaM < 0.05f;
            var juiceOk = TotalMuzzleBursts > burstsBefore && ActiveSmokePuffCount >= 3 && ActiveBrassCasingCount >= 1;
            var killGoreOk = VisualZombieKills > killsBefore && ActiveBloodPoolCount >= 1 && ActiveBloodSprayCount >= 1;
            TickBloodPools(90f);
            var driedStainsRemain = _bloodPoolMm.VisibleInstanceCount >= 1 && _bloodPools[0].Age == GodotBloodSplatter.DryAfterSeconds;
            _syntheticZombies.Clear();
            return hitExact && juiceOk && killGoreOk && driedStainsRemain;
        }

        private (int Pellets, bool TracersOk) TestShotgunSpreadAndTracers(Vector3 origin)
        {
            Array.Clear(_projectiles, 0, MaxProjectiles);
            _vfx.ClearTransientPools();
            EquipWeapon(FirearmArchetypeId.PumpShotgun12ga);
            // Fire above roofline so nearby downtown buildings do not prematurely stop pellets during spread check.
            var clearOrigin = origin + new Vector3(0f, 24f, 0f);
            var res = FireShot(clearOrigin, Vector3.Forward, forceNoJam: true, injectNoise: false);
            StepProjectiles(0.008f);
            StepProjectiles(0.008f);
            _vfx.Update(0.01f, CurrentConeHalfAngleDeg, CurrentProfile.ShortTag, CurrentMagazine.Rounds, CurrentMagazine.Capacity, CurrentMagazine.Reserve, false, 0f, false, false);

            var uniqueDirs = 0;
            var firstVel = Vector3.Zero;
            for (var i = 0; i < MaxProjectiles; i++)
            {
                if (!_projectiles[i].Active) continue;
                if (firstVel == Vector3.Zero) { firstVel = _projectiles[i].Vel; uniqueDirs++; }
                else if (_projectiles[i].Vel.DistanceSquaredTo(firstVel) > 1e-2f) uniqueDirs++;
            }
            var tracersOk = _vfx.ActiveTracerCount == res.PelletsSpawned && _vfx.ActiveCasingCount >= 1
                && uniqueDirs >= 7 && _vfx.ReticleReady && TestFirstStepTracerStop(clearOrigin);
            return (res.PelletsSpawned, tracersOk);
        }

        private bool TestFirstStepTracerStop(Vector3 origin)
        {
            Array.Clear(_projectiles, 0, MaxProjectiles);
            _vfx.ClearTransientPools();
            _coverSlabs.Clear();
            _coverSlabs.Add(new BallisticCoverSlab(origin + Vector3.Right * 1.25f,
                new Vector3(0.25f, 1f, 1f), CoverMaterialKind.SheetMetal));
            var index = _projCursor;
            SpawnProjectile(origin, Vector3.Right, FirearmBallisticsCatalog.For(FirearmArchetypeId.Suppressed22));
            StepProjectiles(0.016f);
            PushReticleState(0.016f, _slots[_equippedIdx]);
            _coverSlabs.Clear();
            var stopped = _projectiles[index];
            return !stopped.Active && stopped.PrevPos == origin &&
                   MathF.Abs(stopped.Pos.X - (origin.X + 1f)) < 0.01f && _vfx.ActiveTracerCount == 1;
        }

        private bool TestBareFloorImpact(Vector3 origin)
        {
            origin += new Vector3(300f, 0f, 300f);
            Array.Clear(_projectiles);
            _vfx.ClearTransientPools();
            _coverSlabs.Clear();
            _coverSlabs.Add(new BallisticCoverSlab(origin + Vector3.Right * 80f, Vector3.One, CoverMaterialKind.WoodFence));
            var bursts = _vfx.PenetrationVfx.TotalPenetrationBursts;
            var floor = SampleGroundY(origin.X, origin.Z);
            var index = _projCursor;
            SpawnProjectile(new Vector3(origin.X, floor + 0.12f, origin.Z), Vector3.Down, CurrentProfile);
            StepProjectiles(0.01f);
            PushReticleState(0.01f, _slots[_equippedIdx]);
            _coverSlabs.Clear();
            var stopped = _projectiles[index];
            return !stopped.Active && Mathf.Abs(stopped.Pos.Y - floor) < 0.01f && _vfx.ActiveSparkCount == 0 &&
                _vfx.ActiveDecalCount == 0 && _vfx.PenetrationVfx.TotalPenetrationBursts == bursts;
        }

        private bool TestCoverPenetrationAndBuildingDamage(Vector3 origin)
        {
            _coverSlabs.Clear();
            var dir = Vector3.Right;
            _vfx.ClearTransientPools();

            var burstsBefore = _vfx.PenetrationVfx.TotalPenetrationBursts;
            _coverSlabs.Add(new BallisticCoverSlab(origin + dir * 4f, new Vector3(0.20f, 2.0f, 3.0f), CoverMaterialKind.WoodFence));
            var woodScale = FireSingleStraightAndMeasureDamageScale(origin, dir, FirearmArchetypeId.Glock9mm, 4);
            var woodOk = woodScale > 0.60f && woodScale < 0.70f;

            _coverSlabs.Clear();
            _coverSlabs.Add(new BallisticCoverSlab(origin + dir * 4f, new Vector3(0.12f, 2.0f, 3.0f), CoverMaterialKind.SheetMetal));
            var metalScale = FireSingleStraightAndMeasureDamageScale(origin, dir, FirearmArchetypeId.Ar15_556, 4);
            var metalOk = metalScale > 0.50f && metalScale < 0.60f;

            _coverSlabs.Clear();
            var bldgIdx = _host?.WorldScene?.Buildings != null && _host.WorldScene.Buildings.Count > 0 ? 0 : -1;
            _coverSlabs.Add(new BallisticCoverSlab(origin + dir * 4f, new Vector3(0.25f, 2.5f, 3.0f), CoverMaterialKind.ConcreteWall, bldgIdx));
            var bldgHitsBefore = TotalBuildingWallHits;
            var pistolConcrete = FireSingleStraightAndMeasureDamageScale(origin, dir, FirearmArchetypeId.Glock9mm, 4);
            var rifleConcrete = FireSingleStraightAndMeasureDamageScale(origin, dir, FirearmArchetypeId.HuntingRifle308, 4);
            PushReticleState(0.016f, _slots[_equippedIdx]);
            var penVfxOk = _vfx.PenetrationVfx.TotalPenetrationBursts == burstsBefore + 4
                && _vfx.ActiveSparkCount == 0 && _vfx.ActiveDecalCount == 4
                && _vfx.CoverDecalCount(CoverMaterialKind.WoodFence) == 1 && _vfx.CoverDecalCount(CoverMaterialKind.SheetMetal) == 1
                && _vfx.CoverDecalCount(CoverMaterialKind.ConcreteWall) == 2
                && _vfx.PenetrationVfx.ActiveDebrisCount > 0
                && _vfx.PenetrationVfx.IsShadowless;

            return woodOk && metalOk && pistolConcrete <= 0.001f && rifleConcrete > 0.35f && rifleConcrete < 0.50f
                && penVfxOk && (bldgIdx < 0 || TotalBuildingWallHits > bldgHitsBefore);
        }

        private bool TestSuppressedVsRifleNoiseAggro(Vector3 origin)
        {
            _syntheticZombies.Clear();
            _syntheticZombies.Add(origin + new Vector3(12f, 0f, 0f));
            _syntheticZombies.Add(origin + new Vector3(38f, 0f, 0f));
            _syntheticZombies.Add(origin + new Vector3(85f, 0f, 0f));
            _syntheticZombies.Add(origin + new Vector3(128f, 0f, 0f));
            _noiseThrottle.Reset();

            EquipWeapon(FirearmArchetypeId.Suppressed22);
            var sup = FireShot(origin, Vector3.Forward, forceNoJam: true, injectNoise: true);
            _clockSec += 1.0;

            EquipWeapon(FirearmArchetypeId.HuntingRifle308);
            var heatBefore = _host?.OutbreakHeatmap?.NoiseEvents.Count ?? 0;
            var rifle = FireShot(origin, Vector3.Forward, forceNoJam: true, injectNoise: true);
            var heatAfter = _host?.OutbreakHeatmap?.NoiseEvents.Count ?? 0;

            var ratio = sup.NoiseRadiusM > 0.1f ? rifle.NoiseRadiusM / sup.NoiseRadiusM : 0f;
            return MathF.Abs(sup.NoiseRadiusM - 18f) < 0.1f && MathF.Abs(rifle.NoiseRadiusM - 140f) < 0.1f
                && ratio > 7.0f && sup.AlertedZombies < rifle.AlertedZombies
                && (_host?.OutbreakHeatmap == null || heatAfter >= heatBefore);
        }

        private float FireSingleStraightAndMeasureDamageScale(Vector3 origin, Vector3 dir, FirearmArchetypeId id, int steps)
        {
            Array.Clear(_projectiles, 0, MaxProjectiles);
            SpawnProjectile(origin, dir.Normalized(), FirearmBallisticsCatalog.For(id));
            var idx = (_projCursor - 1 + MaxProjectiles) % MaxProjectiles;
            for (var s = 0; s < steps; s++) StepProjectiles(0.01f);
            return _projectiles[idx].Active ? _projectiles[idx].DamageScale : 0f;
        }

        private void ResetAllSlots()
        {
            for (var i = 0; i < _slots.Length; i++) _slots[i] = new WeaponSlot(FirearmBallisticsCatalog.All[i]);
            _noiseThrottle.Reset();
            ResetReloadRuntimeState();
            DryClickCount = 0; _dryFlashTimer = 0f;
        }

        // W11-C3: verifies the gun-tip sight beam originates at the muzzle (#212638) and civilian
        // gunshot flee + direct-hit/down/witness reactions (#213026).
        private bool TestGunfireCivilianReactionsAndSight(Vector3 baseOrigin)
        {
            var muzzle = baseOrigin + new Vector3(0.4f, 1.4f, 0f);
            _vfx.UpdateAimSight(muzzle, muzzle + Vector3.Forward * 24f, true, bypassGateForSelfTest: true);
            var sightOk = _vfx.AimSightActive && muzzle.DistanceTo(_vfx.AimSightOrigin) < 0.01f;
            _vfx.HideAimSight();

            var crowd = new GodotTier1CrowdPool();
            crowd.DebugRegisterCivilian(101, baseOrigin.X + 6f, baseOrigin.Y, baseOrigin.Z, 1.0f);
            crowd.DebugRegisterCivilian(102, baseOrigin.X + 9f, baseOrigin.Y, baseOrigin.Z, 1.0f);
            crowd.DebugRegisterCivilian(103, baseOrigin.X + 80f, baseOrigin.Y, baseOrigin.Z, 1.0f);
            crowd.NotifyGunshot(new Vector3(baseOrigin.X + 6f, baseOrigin.Y, baseOrigin.Z), 38f);
            var fleeOk = crowd.IsCivilianFleeing(101) && crowd.IsCivilianFleeing(102) && !crowd.IsCivilianFleeing(103);

            var rayOrigin = new Vector3(baseOrigin.X, baseOrigin.Y + 1.0f, baseOrigin.Z);
            var hitOk = crowd.TryHitCivilian(rayOrigin, Vector3.Right, 50f, out _, out var civId)
                && civId == 101 && crowd.IsCivilianDowned(101);

            var savedCrowd = _crowd;
            _crowd = crowd; ResetAllSlots(); _equippedIdx = 0;
            crowd.DebugRegisterCivilian(201, baseOrigin.X + 4f, baseOrigin.Y, baseOrigin.Z, 2.0f);
            FireShot(baseOrigin, Vector3.Forward, forceNoJam: true, injectNoise: false);
            var fireReactOk = crowd.IsCivilianFleeing(201);
            _crowd = savedCrowd;

            GD.Print($"[BallisticsW11C3] sight={sightOk} flee={fleeOk} hit={hitOk} fireReact={fireReactOk}");
            return sightOk && fleeOk && hitOk && fireReactOk;
        }
    }
}
