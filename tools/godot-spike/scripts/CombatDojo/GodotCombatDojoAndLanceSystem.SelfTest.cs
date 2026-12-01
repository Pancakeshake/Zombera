// GodotCombatDojoAndLanceSystem.SelfTest.cs — Isolated zero-GPU deterministic self-tests for G56
// verifying all 5 Orch Combat Arena Dojo presets, Kenshi Elevation Combat modifiers,
// Couched Mounted Lance gallop kinetic damage (>2.0x), and >= 200 real extended animation clips.
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        public CombatDojoSelfTestResult RunHeadlessSelfTest()
        {
            int presetsPassed = VerifyAllDojoPresets();
            bool elevationOk = VerifyElevationCombat();
            bool mountedLanceOk = VerifyCouchedMountedLance();
            var catalog = ScanOrLoadExtendedAnimCatalog(forceRescan: false);
            int animCount = catalog?.TotalClips ?? 0;
            bool ok = presetsPassed == 5 && elevationOk && mountedLanceOk && animCount >= 200;

            return new CombatDojoSelfTestResult(ok, presetsPassed, elevationOk, mountedLanceOk, animCount);
        }

        private int VerifyAllDojoPresets()
        {
            int passed = 0;
            for (int i = 0; i < BuiltInPresets.Length; i++)
            {
                var preset = BuiltInPresets[i];
                var r1 = RunDojoDuel(preset.PresetId, maxTicks: 240, seed: (ulong)(5601 + i));
                var r2 = RunDojoDuel(preset.PresetId, maxTicks: 240, seed: (ulong)(5601 + i));
                bool deterministic = r1.Ticks > 0 && r1.Ticks == r2.Ticks
                    && !string.IsNullOrEmpty(r1.Winner)
                    && r1.DeterministicHash == r2.DeterministicHash
                    && !float.IsNaN(r1.Dps);
                if (deterministic) passed++;
            }
            return passed;
        }

        private static bool VerifyElevationCombat()
        {
            var high = EvaluateElevation(new Vector3(0f, 2.5f, 0f), new Vector3(3f, 0.8f, 0f));
            var level = EvaluateElevation(new Vector3(0f, 1.0f, 0f), new Vector3(3f, 1.0f, 0f));
            var uphill = EvaluateElevation(new Vector3(0f, 0.5f, 0f), new Vector3(3f, 2.2f, 0f));

            float proneSpread = ComputeStanceDispersionRad(CombatStance.Prone, 50f);
            float standSpread = ComputeStanceDispersionRad(CombatStance.Standing, 50f);

            return high.IsHighGround && Mathf.Abs(high.DamageMult - HighGroundDamageMult) < 0.001f
                && Mathf.Abs(high.GuardMult - HighGroundGuardMult) < 0.001f
                && uphill.IsUphill && Mathf.Abs(uphill.DamageMult - UphillDamageMult) < 0.001f
                && Mathf.Abs(uphill.StaminaCostMult - UphillStaminaMult) < 0.001f
                && high.DamageMult > level.DamageMult && level.DamageMult > uphill.DamageMult
                && proneSpread < standSpread;
        }

        private static bool VerifyCouchedMountedLance()
        {
            var sim = new GodotCombatDojoAndLanceSystem();

            // Walking speed (3.5 m/s) cannot deliver a couched gallop strike
            var slowHit = sim.TryStrikeCouchedLance(baseDamage: 30f, speedMps: 3.5f, mounted: true);
            // Gallop speed (13.5 m/s) delivers >= 2.2x kinetic impact, knockback, durability wear & recouch timer
            var gallopHit = sim.TryStrikeCouchedLance(baseDamage: 30f, speedMps: 13.5f, mounted: true, targetMounted: true);
            // Immediate follow-up blocked until recouch timer expires
            var coolingHit = sim.TryStrikeCouchedLance(baseDamage: 30f, speedMps: 13.5f, mounted: true);
            sim.Tick(2.0f, 13.5f, liveMounted: true, lanceEquipped: true, blockHeld: true);
            bool readyAfterRecouch = sim.LanceRecouchRemainingSec <= 0.001f && sim.IsCouchedStanceActive;

            return !slowHit.CouchedActive
                && gallopHit.CouchedActive
                && gallopHit.ImpactDamage > 60f
                && gallopHit.DamageMultiplier >= 2.2f
                && gallopHit.KnockbackMps >= 12f
                && gallopHit.Unhorsed
                && gallopHit.RemainingDurability < 100f
                && !coolingHit.CouchedActive
                && readyAfterRecouch;
        }
    }
}
