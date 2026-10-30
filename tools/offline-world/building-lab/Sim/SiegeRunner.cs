// SiegeRunner.cs — §8/§9: 8 mixed-tier walls + 2 traps vs 24 raiders over 12 game-hours, plus the
// deliberately corrupted-stamp control that must fail the determinism assertion (expectFail).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Zombera.Building;

namespace Zombera.BuildingLab.Sim
{
    internal static class SiegeRunner
    {
        public static void Run(LabScenario scenario, LabRunResult result, MetricBag metrics)
        {
            SiegeDef def = scenario.Siege;
            RaidTuning tuning = RaidTuning.CreateDefault();
            tuning.SiegeKillJitter = def.KillJitter;
            SiegeInputs inputs = BuildInputs(def);
            int hours = (int)def.Hours;

            var state = SiegeState.Create(def.Raiders, inputs);
            var rng = new DeterministicRandom(0UL);
            rng.Seed(def.Seed, 1, 0);
            float arrivalHour = -1f;
            var firstDamagedHour = new int[inputs.StructureCount];
            for (int i = 0; i < firstDamagedHour.Length; i++) firstDamagedHour[i] = int.MaxValue;

            for (int hour = 1; hour <= hours; hour++)
            {
                SiegeSim.Step(ref state, inputs, tuning, ref rng);
                if (arrivalHour < 0f && state.Arrived) arrivalHour = hour;
                for (int i = 0; i < inputs.StructureCount; i++)
                {
                    if (state.DamageByStructure[i] > 0f && firstDamagedHour[i] == int.MaxValue)
                        firstDamagedHour[i] = hour;
                }
                result.Frames.Add(new LabFrame("siege", FrameOf(state, inputs, hour)));
            }

            RunResult resolved = Resolve(def, inputs, tuning, hours);
            RunResult again = Resolve(def, inputs, tuning, hours);
            RunResult corrupted = Resolve(def, inputs, tuning, -1f);

            bool identical = resolved.Digest == again.Digest && resolved.Canonical == again.Canonical;
            bool corruptedIdentical = resolved.Digest == corrupted.Digest;
            bool stepMatchesResolve = DigestOf(state, inputs.StructureCount) == resolved.Digest;

            WriteInputs(def, inputs, metrics);
            metrics.Add("siege.hours", hours);
            metrics.Add("siege.arrivalHour", arrivalHour);
            metrics.Add("siege.damageOrder", DamageOrder(firstDamagedHour));
            metrics.Add("siege.damage.total", resolved.Outcome.DamageDealt);
            metrics.Add("siege.brokenCount", resolved.Outcome.StructuresBroken);
            metrics.Add("siege.breached", resolved.Outcome.Breached);
            metrics.Add("siege.raidersKilled", resolved.Outcome.RaidersKilled);
            metrics.Add("siege.raidersRemaining", resolved.Outcome.RaidersRemaining);
            metrics.Add("siege.killsAtMostRaiders", resolved.Outcome.RaidersKilled <= def.Raiders);
            metrics.Add("siege.steps", resolved.Outcome.Steps);
            metrics.Add("siege.determinism.sameSeedIdentical", identical);
            metrics.Add("siege.determinism.stepMatchesResolve", stepMatchesResolve);
            metrics.Add("siege.determinism.digest", resolved.Digest);
            metrics.Add("siege.determinism.corruptedDigest", corrupted.Digest);
            metrics.Add("siege.determinism.corruptedIdentical", corruptedIdentical);
            metrics.Add("siege.control.tamper", def.Tamper);
            metrics.Add("siege.control.corruptedSteps", corrupted.Outcome.Steps);
            metrics.Add("siege.control.corruptedArrived", corrupted.Outcome.Arrived);
            metrics.Add("siege.traps", def.Traps);
            metrics.Add("siege.frameCount", result.Frames.Count);

            for (int i = 0; i < resolved.Outcome.StructureCount; i++)
            {
                metrics.Add("siege.wall." + i + ".tier", def.WallTiers[i]);
                metrics.Add("siege.wall." + i + ".hp", inputs.Structures[i].Hp);
                metrics.Add("siege.wall." + i + ".damage", resolved.Outcome.DamageByStructure[i]);
                metrics.Add("siege.wall." + i + ".firstDamagedHour",
                    firstDamagedHour[i] == int.MaxValue ? 0 : firstDamagedHour[i]);
            }
        }

        private static SiegeFrame FrameOf(SiegeState state, SiegeInputs inputs, int hour)
        {
            var frame = new SiegeFrame { Hour = hour, Raiders = state.RaidersRemaining, Arrived = state.Arrived };
            for (int i = 0; i < inputs.StructureCount; i++)
            {
                float damage = state.DamageByStructure[i];
                float hp = MathF.Max(0f, inputs.Structures[i].Hp - damage);
                frame.WallHp.Add(hp);
                frame.WallFractions.Add(inputs.Structures[i].Hp > 0f ? hp / inputs.Structures[i].Hp : 0f);
                frame.Damage.Add(damage);
                frame.WallTiers.Add(TierOf(inputs.Structures[i].Hp));
            }
            return frame;
        }

        private static int TierOf(float hp)
        {
            if (hp <= 300.5f) return 1;
            if (hp <= 660.5f) return 2;
            if (hp <= 1020.5f) return 3;
            return 4;
        }

        private static string DamageOrder(int[] firstDamagedHour)
        {
            var order = new List<int>();
            while (order.Count < firstDamagedHour.Length)
            {
                int best = -1;
                int bestHour = int.MaxValue;
                for (int i = 0; i < firstDamagedHour.Length; i++)
                {
                    if (firstDamagedHour[i] == int.MaxValue) continue;
                    bool already = false;
                    for (int k = 0; k < order.Count; k++) if (order[k] == i) already = true;
                    if (already) continue;
                    if (firstDamagedHour[i] < bestHour)
                    {
                        bestHour = firstDamagedHour[i];
                        best = i;
                    }
                }
                if (best < 0) break;
                order.Add(best);
            }
            var text = new StringBuilder();
            for (int i = 0; i < order.Count; i++)
            {
                if (i > 0) text.Append(',');
                text.Append(order[i].ToString(CultureInfo.InvariantCulture));
            }
            return text.Length == 0 ? "none" : text.ToString();
        }

        private static SiegeInputs BuildInputs(SiegeDef def)
        {
            var structures = new RaidPerimeterStructure[def.WallTiers.Count];
            for (int i = 0; i < structures.Length; i++)
            {
                BuildPieceDef piece = BuildCatalog.Get(def.PieceId);
                int tier = def.WallTiers[i];
                structures[i] = new RaidPerimeterStructure(piece.MaxHpAt(tier), def.ApproachAngleDegrees);
            }
            return new SiegeInputs
            {
                ArrivalDistanceMetres = def.ArrivalDistanceMetres,
                SpeedMetresPerHour = def.SpeedMetresPerHour,
                DamagePerRaiderHour = def.DamagePerRaiderHour,
                TrapKillsPerHour = def.TrapKillsPerHour,
                TowerKillsPerHour = def.TowerKillsPerHour,
                ApproachAngleDegrees = def.ApproachAngleDegrees,
                Structures = structures,
                StructureCount = structures.Length
            };
        }

        private static RunResult Resolve(SiegeDef def, SiegeInputs inputs, RaidTuning tuning, float elapsedHours)
        {
            var state = SiegeState.Create(def.Raiders, inputs);
            var rng = new DeterministicRandom(0UL);
            rng.Seed(def.Seed, 1, 0);
            SiegeOutcome outcome = SiegeSim.Resolve(elapsedHours, ref state, inputs, tuning, ref rng);
            return new RunResult
            {
                Outcome = outcome,
                Digest = DigestOf(state, inputs.StructureCount),
                Canonical = CanonicalOf(state, inputs.StructureCount)
            };
        }

        private static void WriteInputs(SiegeDef def, SiegeInputs inputs, MetricBag metrics)
        {
            metrics.Add("siege.seed", def.Seed);
            metrics.Add("siege.raiders", def.Raiders);
            metrics.Add("siege.arrivalDistanceMetres", inputs.ArrivalDistanceMetres);
            metrics.Add("siege.speedMetresPerHour", inputs.SpeedMetresPerHour);
            metrics.Add("siege.damagePerRaiderHour", inputs.DamagePerRaiderHour);
            metrics.Add("siege.trapKillsPerHour", inputs.TrapKillsPerHour);
            metrics.Add("siege.towerKillsPerHour", inputs.TowerKillsPerHour);
            metrics.Add("siege.approachAngleDegrees", inputs.ApproachAngleDegrees);
            metrics.Add("siege.wallCount", inputs.StructureCount);
            metrics.Add("siege.killJitter", def.KillJitter);
        }

        private static string CanonicalOf(SiegeState state, int count)
        {
            var text = new StringBuilder(256);
            text.Append(state.StepsTaken).Append('|').Append(state.Arrived ? '1' : '0').Append('|')
                .Append(state.RaidersRemaining).Append('|').Append(state.RaidersKilled).Append('|')
                .Append(state.Breached ? '1' : '0').Append('|').Append(state.StructuresBroken).Append('|')
                .Append(FloatBits(state.TotalDamageDealt));
            for (int i = 0; i < count; i++) text.Append('|').Append(FloatBits(state.DamageByStructure[i]));
            return text.ToString();
        }

        private static string DigestOf(SiegeState state, int count)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(CanonicalOf(state, count));
            return Convert.ToHexString(SHA256.HashData(bytes));
        }

        private static string FloatBits(float value) =>
            BitConverter.SingleToInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture);

        private sealed class RunResult
        {
            public SiegeOutcome Outcome;
            public string Digest;
            public string Canonical;
        }
    }
}
