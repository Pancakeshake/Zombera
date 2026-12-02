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
            var cx = _host?.CityCenter.X ?? 0f;
            var cz = _host?.CityCenter.Y ?? 0f;
            var baseOrigin = new Vector3(cx, SampleGroundY(cx, cz) + 1.35f, cz);

            var reloadOk = TestGlockBloomAndReload(baseOrigin, out var reloadAnimTriggered);
            var (shotgunPellets, tracersOk) = TestShotgunSpreadAndTracers(baseOrigin);
            var visualConvergeOk = TestVisualTracerConvergenceAndJuice(baseOrigin, out var tracerHitDeltaM);
            var penetrationOk = TestCoverPenetrationAndBuildingDamage(baseOrigin);
            var noiseRatioOk = TestSuppressedVsRifleNoiseAggro(baseOrigin);

            _coverSlabs.Clear();
            _syntheticZombies.Clear();
            Array.Clear(_projectiles, 0, MaxProjectiles);
            ActiveProjectileCount = 0;
            _vfx.ClearTransientPools();
            ClearShotJuice();
            ResetAllSlots();
            _equippedIdx = savedIdx;
            _clockSec = savedClock;

            GD.Print($"[BallisticsL4] TracerHitDeltaM={tracerHitDeltaM:F3} ReloadAnimTriggered={reloadAnimTriggered} VisualConvergeOk={visualConvergeOk}");
            var allTracersOk = tracersOk && visualConvergeOk && tracerHitDeltaM < 0.05f;
            var allReloadOk = reloadOk && reloadAnimTriggered;
            var civSightOk = TestGunfireCivilianReactionsAndSight(baseOrigin);
            var ok = FirearmBallisticsCatalog.WeaponCount == 5 && allTracersOk && allReloadOk && penetrationOk && shotgunPellets == 8 && noiseRatioOk && civSightOk;
            return new BallisticsSelfTestResult(ok, FirearmBallisticsCatalog.WeaponCount, allTracersOk, allReloadOk, penetrationOk, shotgunPellets, noiseRatioOk);
        }

        private bool TestGlockBloomAndReload(Vector3 origin, out bool reloadAnimTriggered)
        {
            ReloadAnimTriggered = false;
            ReloadAnimTriggerCount = 0;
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
            while (slot.Reload.IsReloading && elapsed < slot.Profile.ReloadSec + 0.5f)
            {
                Tick(0.10f);
                elapsed += 0.10f;
                var prog = slot.Reload.Progress01(_clockSec);
                if (slot.Reload.IsReloading && prog > 0.05f && prog < 0.95f) sawMidReloadProgress = true;
            }
            var refilled = !slot.Reload.IsReloading && !_vfx.IsReloadIndicatorActive
                && slot.Magazine.Rounds == slot.Profile.MagSize && slot.Magazine.Reserve < reserveBefore;

            _slots[_equippedIdx] = new WeaponSlot(slot.Profile, initialRounds: 0, initialReserve: 0);
            var dryRes = FireShot(origin, Vector3.Forward, forceNoJam: true, injectNoise: false);
            return bloomGrew && reloadStarted && reloadAnimTriggered && sawMidReloadProgress && refilled && dryRes.DryClick && !dryRes.Fired;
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
            _syntheticZombies.Clear();
            return hitExact && juiceOk && killGoreOk;
        }

        private (int Pellets, bool TracersOk) TestShotgunSpreadAndTracers(Vector3 origin)
        {
            Array.Clear(_projectiles, 0, MaxProjectiles);
            _vfx.ClearTransientPools();
            EquipWeapon(FirearmArchetypeId.PumpShotgun12ga);
            // Fire above roofline so nearby downtown buildings do not prematurely stop pellets during spread check.
            var clearOrigin = origin + new Vector3(0f, 24f, 0f);
            var res = FireShot(clearOrigin, Vector3.Forward, forceNoJam: true, injectNoise: false);
            StepProjectiles(0.015f);
            _vfx.Update(0.01f, CurrentConeHalfAngleDeg, CurrentProfile.ShortTag, CurrentMagazine.Rounds, CurrentMagazine.Capacity, CurrentMagazine.Reserve, false, 0f, false, false);

            var uniqueDirs = 0;
            var firstVel = Vector3.Zero;
            for (var i = 0; i < MaxProjectiles; i++)
            {
                if (!_projectiles[i].Active) continue;
                if (firstVel == Vector3.Zero) { firstVel = _projectiles[i].Vel; uniqueDirs++; }
                else if (_projectiles[i].Vel.DistanceSquaredTo(firstVel) > 1e-2f) uniqueDirs++;
            }
            var tracersOk = _vfx.ActiveTracerCount >= 8 && _vfx.ActiveCasingCount >= 1 && uniqueDirs >= 7 && _vfx.ReticleReady;
            return (res.PelletsSpawned, tracersOk);
        }

        private bool TestCoverPenetrationAndBuildingDamage(Vector3 origin)
        {
            _coverSlabs.Clear();
            var dir = Vector3.Right;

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
            _vfx.PenetrationVfx.Tick(0.05f);
            var penVfxOk = _vfx.PenetrationVfx.TotalPenetrationBursts >= burstsBefore + 4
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
