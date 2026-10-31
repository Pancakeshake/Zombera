// Crash, mounted-accuracy and lance scenarios.
using System;
using System.Collections.Generic;
using Zombera.Core;
using Zombera.Riding;

namespace Zombera.RidingLab
{
    internal sealed partial class LabRunner
    {
        private ScenarioResult Crash(int level)
        {
            var result = New("crash", level);
            var tuning = HorseTuning.Default();
            var effects = RidingSkillEffects.ForLevel(level);
            var top = effects.GallopTopSpeed;
            var random = new SystemRandomSource(1000 + level);
            var throws = 0;

            for (var i = 0; i < LabConfig.CrashRolls; i++)
            {
                if (HorseCrash.RollThrown(top, top, in effects, tuning, random))
                {
                    throws++;
                }
            }

            var expected = effects.ThrownChanceAtGallop;
            var observed = throws / (double)LabConfig.CrashRolls;
            var delta = Math.Abs(observed - expected);
            result.Values["expectedChance"] = expected;
            result.Values["observedRate"] = observed;
            result.Values["delta"] = delta;
            result.Values["throws"] = throws;

            Add(
                result,
                $"crash.level{level}.thrown_rate_within_1_5_points",
                delta <= LabConfig.CrashRateTolerance,
                "observed " + LabMath.Fmt(observed) + " vs expected " + LabMath.Fmt(expected)
                    + " (delta " + LabMath.Fmt(delta) + ")");

            if (level > 1)
            {
                var level1 = RidingSkillEffects.ForLevel(1);
                Add(
                    result,
                    $"crash.level{level}.lower_chance_than_level1",
                    expected < level1.ThrownChanceAtGallop,
                    "chance " + LabMath.Fmt(expected) + " vs " + LabMath.Fmt(level1.ThrownChanceAtGallop));
            }

            return result;
        }

        private ScenarioResult Aim(int level)
        {
            var result = New("aim", level);
            var tuning = HorseTuning.Default();
            var effects = RidingSkillEffects.ForLevel(level);
            var top = effects.GallopTopSpeed;
            var names = new[] { "halt", "walk", "trot", "canter", "gallop" };
            var speeds = new[] { 0f, tuning.WalkSpeed, tuning.TrotSpeed, tuning.CanterSpeed, top };
            var gun = new double[names.Length];
            var bow = new double[names.Length];

            for (var i = 0; i < names.Length; i++)
            {
                var ratio = AccuracyRatio(speeds[i], top);
                gun[i] = MountedAccuracy.GunSpreadMultiplier(ratio, in effects);
                bow[i] = MountedAccuracy.BowHitMultiplier(ratio, in effects);
                result.Values[names[i] + "GunSpread"] = gun[i];
                result.Values[names[i] + "BowHit"] = bow[i];
                result.Values[names[i] + "Ratio"] = ratio;
            }

            var arcWrap = MountedAccuracy.IsWithinFiringArc(350f, 10f, 20f);
            var arcEdge = MountedAccuracy.IsWithinFiringArc(0f, 20f, 20f);
            var arcOutside = MountedAccuracy.IsWithinFiringArc(0f, 20.001f, 20f);
            result.Values["arcWrap"] = arcWrap ? 1 : 0;
            result.Values["arcEdge"] = arcEdge ? 1 : 0;
            result.Values["arcOutside"] = arcOutside ? 1 : 0;

            var halfArc = MountedAccuracy.FiringHalfArcDegrees;
            var mountedGallop = MountedAccuracy.MountedSpreadMultiplier(speeds[4], top, in effects);
            var mountedHalt = MountedAccuracy.MountedSpreadMultiplier(speeds[0], top, in effects);
            result.Values["halfArc"] = halfArc;
            Add(
                result,
                $"aim.level{level}.half_arc_is_110",
                Math.Abs(halfArc - 110.0) <= 1e-6
                    && MountedAccuracy.IsWithinFiringArc(0f, halfArc, halfArc)
                    && !MountedAccuracy.IsWithinFiringArc(0f, halfArc + 0.5f, halfArc),
                "half arc " + LabMath.Fmt(halfArc));
            Add(
                result,
                $"aim.level{level}.mounted_spread_reads_mount_speed",
                mountedGallop > mountedHalt,
                "halt " + LabMath.Fmt(mountedHalt) + " < gallop " + LabMath.Fmt(mountedGallop));

            Add(
                result,
                $"aim.level{level}.halt_is_neutral",
                Math.Abs(gun[0] - 1.0) <= 1e-6 && Math.Abs(bow[0] - 1.0) <= 1e-6,
                "gun " + LabMath.Fmt(gun[0]) + ", bow " + LabMath.Fmt(bow[0]));
            Add(
                result,
                $"aim.level{level}.gallop_uses_skill_values",
                Math.Abs(gun[4] - effects.GunSpreadMultiplierAtGallop) <= 1e-4
                    && Math.Abs(bow[4] - effects.BowHitMultiplierAtGallop) <= 1e-4,
                "gun " + LabMath.Fmt(gun[4]) + " vs " + LabMath.Fmt(effects.GunSpreadMultiplierAtGallop)
                    + ", bow " + LabMath.Fmt(bow[4]) + " vs " + LabMath.Fmt(effects.BowHitMultiplierAtGallop));
            Add(
                result,
                $"aim.level{level}.spread_rises_with_speed",
                gun[0] <= gun[1] && gun[1] <= gun[2] && gun[2] <= gun[3] && gun[3] <= gun[4],
                LabMath.Fmt(gun[0]) + " <= " + LabMath.Fmt(gun[1]) + " <= " + LabMath.Fmt(gun[2])
                    + " <= " + LabMath.Fmt(gun[3]) + " <= " + LabMath.Fmt(gun[4]));
            Add(
                result,
                $"aim.level{level}.arc_handles_wrap_and_edges",
                arcWrap && arcEdge && !arcOutside,
                "wrap=" + arcWrap + ", edge=" + arcEdge + ", justOutside=" + arcOutside);
            return result;
        }

        private ScenarioResult Lance(int level)
        {
            var result = New("lance", level);
            var tuning = HorseTuning.Default();
            var effects = RidingSkillEffects.ForLevel(level);
            var top = effects.GallopTopSpeed;
            const float baseDamage = 100f;
            var walkDamage = StrikeDamage(baseDamage, tuning.WalkSpeed, tuning, in effects);
            var trotDamage = StrikeDamage(baseDamage, tuning.TrotSpeed, tuning, in effects);
            var canterDamage = StrikeDamage(baseDamage, tuning.CanterSpeed, tuning, in effects);
            var gallopDamage = StrikeDamage(baseDamage, top, tuning, in effects);

            result.Values["damageWalk"] = walkDamage;
            result.Values["damageTrot"] = trotDamage;
            result.Values["damageCanter"] = canterDamage;
            result.Values["damageGallop"] = gallopDamage;

            for (var offset = 0.0; offset <= 3.0001; offset += 0.25)
            {
                if (LanceSweepHits(offset, top, tuning, in effects))
                {
                    result.HitOffsets.Add(offset);
                }
            }

            result.Values["hitCount"] = result.HitOffsets.Count;
            result.Values["hitMin"] = result.HitOffsets.Count > 0 ? result.HitOffsets[0] : -1.0;
            result.Values["hitMax"] = result.HitOffsets.Count > 0
                ? result.HitOffsets[result.HitOffsets.Count - 1]
                : -1.0;

            Add(
                result,
                $"lance.level{level}.hits_offsets_0_25_to_1_00",
                HitsExpectedOffsets(result.HitOffsets),
                "hit offsets " + Offsets(result.HitOffsets));
            Add(
                result,
                $"lance.level{level}.misses_far_offsets",
                !result.HitOffsets.Contains(0.0) && !result.HitOffsets.Contains(1.25),
                "offset 0 and 1.25 are outside the 0.4 m radius");
            Add(
                result,
                $"lance.level{level}.walk_cannot_strike",
                !LanceModel.CanStrike(tuning.WalkSpeed, tuning) && walkDamage == 0f,
                "walk damage " + LabMath.Fmt(walkDamage));
            Add(
                result,
                $"lance.level{level}.trot_cannot_strike",
                !LanceModel.CanStrike(tuning.TrotSpeed, tuning) && trotDamage == 0f,
                "trot damage " + LabMath.Fmt(trotDamage));
            Add(
                result,
                $"lance.level{level}.canter_damage_below_gallop",
                canterDamage < gallopDamage - 1e-4f,
                "canter " + LabMath.Fmt(canterDamage) + " < gallop " + LabMath.Fmt(gallopDamage));
            return result;
        }

        private float StrikeDamage(
            float baseDamage,
            float speed,
            HorseTuning tuning,
            in RidingSkillEffects effects)
        {
            return LanceModel.CanStrike(speed, tuning)
                ? LanceDamage(baseDamage, speed, tuning, in effects)
                : 0f;
        }

        private bool LanceSweepHits(
            double offset,
            float speed,
            HorseTuning tuning,
            in RidingSkillEffects effects)
        {
            var state = LabMath.Make(
                HorseGait.Gallop,
                speed,
                yawDegrees: 0f,
                z: LabConfig.LancePassStartZ);
            LanceModel.TipXZ(
                state.X,
                state.Z,
                state.YawDegrees,
                LabConfig.LanceTipRight,
                LabConfig.LanceTipForward,
                out var prevX,
                out var prevZ);

            for (var i = 0; i < 600; i++)
            {
                var input = new HorseInput();
                LabMath.StepOpen(ref state, in input, tuning, in effects);
                LanceModel.TipXZ(
                    state.X,
                    state.Z,
                    state.YawDegrees,
                    LabConfig.LanceTipRight,
                    LabConfig.LanceTipForward,
                    out var curX,
                    out var curZ);
                if (LanceModel.SweepHits(
                        prevX,
                        prevZ,
                        curX,
                        curZ,
                        (float)offset,
                        0f,
                        LabConfig.LanceRadius))
                {
                    return true;
                }

                prevX = curX;
                prevZ = curZ;
                if (state.Z > LabConfig.LancePassEndZ)
                {
                    break;
                }
            }

            return false;
        }

        private static bool HitsExpectedOffsets(List<double> hits)
        {
            if (hits.Count != 4)
            {
                return false;
            }

            for (var i = 0; i < hits.Count; i++)
            {
                if (Math.Abs(hits[i] - (0.25 + (i * 0.25))) > 1e-6)
                {
                    return false;
                }
            }

            return true;
        }

        private static string Offsets(List<double> offsets)
        {
            if (offsets.Count == 0)
            {
                return "-";
            }

            var text = string.Empty;
            for (var i = 0; i < offsets.Count; i++)
            {
                if (i > 0)
                {
                    text += ", ";
                }

                text += LabMath.Fmt(offsets[i]);
            }

            return text;
        }
    }
}
