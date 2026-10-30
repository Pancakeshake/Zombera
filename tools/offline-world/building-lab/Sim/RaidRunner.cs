// RaidRunner.cs — §7: heat × baseValue × night × rural distance through RaidDirector.Evaluate.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Building;

namespace Zombera.BuildingLab.Sim
{
    internal static class RaidRunner
    {
        public static void Run(LabScenario scenario, LabRunResult result, MetricBag metrics)
        {
            RaidDef def = scenario.Raid;
            RaidTuning tuning = RaidTuning.CreateDefault();
            WriteTuning(metrics, tuning);

            Point(metrics, "point.a", 0f, 0f, true, 0f, true, tuning, forceSeed: 1);
            Point(metrics, "point.b", 120f, 2000f, false, 0f, false, tuning, forceSeed: 1);
            Point(metrics, "point.c", 0f, 2000f, false, 0f, false, tuning, forceSeed: 1);
            Point(metrics, "point.d", 120f, 0f, false, 0f, false, tuning, forceSeed: 1);
            Point(metrics, "point.e", 2000f, 100000f, true, 0f, true, tuning, forceSeed: 12345);

            metrics.Add("night.on.chance", Chance(def, 0f, 0f, 0f, true, tuning));
            metrics.Add("night.off.chance", Chance(def, 0f, 0f, 0f, false, tuning));
            metrics.Add("night.on.size", RaidDirector.SizeBeforeTurnedCap(Inputs(def, 0f, 0f, 0f, true, tuning), tuning));
            metrics.Add("night.off.size", RaidDirector.SizeBeforeTurnedCap(Inputs(def, 0f, 0f, 0f, false, tuning), tuning));

            foreach (float distance in def.RuralDistances)
            {
                string key = "rural." + Key(distance) + ".chance";
                metrics.Add(key, Chance(def, 0f, 0f, distance, true, tuning));
                metrics.Add("rural." + Key(distance) + ".size",
                    RaidDirector.SizeBeforeTurnedCap(Inputs(def, 0f, 0f, distance, true, tuning), tuning));
            }

            Gates(def, tuning, metrics);
            Heatmaps(def, tuning, result, metrics);
        }

        private static void Point(MetricBag metrics, string prefix, float heat, float value, bool night,
            float distance, bool urban, RaidTuning tuning, int forceSeed)
        {
            RaidInputs inputs = Inputs(new RaidDef(), heat, value, urban ? 0f : distance, night, tuning);
            inputs.ZombiesNear = 20f;
            var rng = new DeterministicRandom((ulong)forceSeed);
            RaidDecision decision = RaidDirector.Evaluate(inputs, tuning, ref rng);
            metrics.Add(prefix + ".chance", decision.Chance);
            metrics.Add(prefix + ".size", RaidDirector.SizeBeforeTurnedCap(inputs, tuning));
            metrics.Add(prefix + ".launch", decision.Launch);
            metrics.Add(prefix + ".decisionSize", decision.Size);
            metrics.Add(prefix + ".reason", decision.Reason.ToString());
        }

        private static void Gates(RaidDef def, RaidTuning tuning, MetricBag metrics)
        {
            RaidInputs allowed = Inputs(def, 2000f, 100000f, 0f, true, tuning);
            allowed.ZombiesNear = 20f;
            var rng = new DeterministicRandom(7UL);
            RaidDecision gate = RaidDirector.Evaluate(allowed, tuning, ref rng);
            metrics.Add("gate.allowed.reason", gate.Reason.ToString());
            metrics.Add("gate.allowed.launch", gate.Launch);
            metrics.Add("gate.allowed.size", gate.Size);
            metrics.Add("gate.allowed.chance", gate.Chance);

            RaidInputs outbreak = allowed;
            outbreak.OutbreakActive = false;
            rng = new DeterministicRandom(7UL);
            gate = RaidDirector.Evaluate(outbreak, tuning, ref rng);
            metrics.Add("gate.outbreak.reason", gate.Reason.ToString());
            metrics.Add("gate.outbreak.launch", gate.Launch);
            metrics.Add("gate.outbreak.size", gate.Size);
            metrics.Add("gate.outbreak.chance", gate.Chance);

            RaidInputs cooldown = allowed;
            cooldown.GameHour = 100f;
            cooldown.CooldownUntilGameHour = 124f;
            rng = new DeterministicRandom(7UL);
            gate = RaidDirector.Evaluate(cooldown, tuning, ref rng);
            metrics.Add("gate.cooldown.reason", gate.Reason.ToString());
            metrics.Add("gate.cooldown.launch", gate.Launch);
            metrics.Add("gate.cooldown.size", gate.Size);

            RaidInputs zeroTurned = allowed;
            zeroTurned.NearestSettlementTurned = 0;
            rng = new DeterministicRandom(7UL);
            gate = RaidDirector.Evaluate(zeroTurned, tuning, ref rng);
            metrics.Add("gate.zeroTurned.reason", gate.Reason.ToString());
            metrics.Add("gate.zeroTurned.launch", gate.Launch);
            metrics.Add("gate.zeroTurned.size", gate.Size);
        }

        private static void Heatmaps(RaidDef def, RaidTuning tuning, LabRunResult result, MetricBag metrics)
        {
            List<float> heats = def.SweepHeats.Count > 0 ? def.SweepHeats : Sweep(0f, 600f, 11);
            List<float> values = def.SweepValues.Count > 0 ? def.SweepValues : Sweep(0f, 6000f, 11);
            var chance = new RaidHeatmapFrame
            {
                Title = "RaidDirector chance heatmap — night on, urban pressure",
                Subtitle = "chance = clamp01(.35*heat01 + .30*value01 + .35*night01*pressure01); pressure 20",
                Columns = heats.Count,
                Rows = values.Count,
                RowAxis = "baseValue",
                ColumnAxis = "heat",
                ColumnLabels = Labels(heats),
                RowLabels = Labels(values)
            };
            var size = new RaidHeatmapFrame
            {
                Title = "RaidDirector size heatmap — night on, rural 750 m",
                Subtitle = "size before turned cap; Evaluate returns it on launch (turned=40)",
                Columns = heats.Count,
                Rows = values.Count,
                RowAxis = "baseValue",
                ColumnAxis = "heat",
                ColumnLabels = Labels(heats),
                RowLabels = Labels(values)
            };

            chance.Min = float.MaxValue;
            chance.Max = float.MinValue;
            size.Min = float.MaxValue;
            size.Max = float.MinValue;
            var chanceValues = new float[heats.Count * values.Count];
            var sizeValues = new float[heats.Count * values.Count];
            int cells = 0;
            int launchedCells = 0;
            float minChance = float.MaxValue;
            float maxChance = float.MinValue;
            float minSize = float.MaxValue;
            float maxSize = float.MinValue;
            ulong launchSeed = SeedWithFirstRollBelow(0.01f);

            for (int row = 0; row < values.Count; row++)
            {
                for (int col = 0; col < heats.Count; col++)
                {
                    RaidInputs urban = Inputs(def, heats[col], values[row], 0f, true, tuning);
                    urban.ZombiesNear = def.UrbanZombiesNear;
                    var rng = new DeterministicRandom((ulong)(1 + row * 31 + col));
                    RaidDecision decision = RaidDirector.Evaluate(urban, tuning, ref rng);
                    float c = decision.Chance;
                    chanceValues[row * heats.Count + col] = c;
                    chance.Min = MathF.Min(chance.Min, c);
                    chance.Max = MathF.Max(chance.Max, c);
                    minChance = MathF.Min(minChance, c);
                    maxChance = MathF.Max(maxChance, c);

                    RaidInputs rural = Inputs(def, heats[col], values[row], 750f, true, tuning);
                    rural.ZombiesNear = def.UrbanZombiesNear;
                    var sizeRng = new DeterministicRandom(launchSeed);
                    RaidDecision sizeDecision = RaidDirector.Evaluate(rural, tuning, ref sizeRng);
                    float s = sizeDecision.Size;
                    if (sizeDecision.Launch) launchedCells++;
                    sizeValues[row * heats.Count + col] = s;
                    size.Min = MathF.Min(size.Min, s);
                    size.Max = MathF.Max(size.Max, s);
                    minSize = MathF.Min(minSize, s);
                    maxSize = MathF.Max(maxSize, s);
                    cells++;
                }
            }

            chance.Values = chanceValues;
            size.Values = sizeValues;
            result.Frames.Add(new LabFrame("raid-heatmap", chance));
            result.Frames.Add(new LabFrame("raid-heatmap", size));

            metrics.Add("sweep.cells", cells);
            metrics.Add("sweep.launchedCells", launchedCells);
            metrics.Add("sweep.launchSeed", launchSeed.ToString(CultureInfo.InvariantCulture));
            metrics.Add("sweep.minChance", minChance);
            metrics.Add("sweep.maxChance", maxChance);
            metrics.Add("sweep.minSize", minSize);
            metrics.Add("sweep.maxSize", maxSize);
            metrics.Add("sweep.chanceMap.min", chance.Min);
            metrics.Add("sweep.chanceMap.max", chance.Max);
            metrics.Add("sweep.sizeMap.min", size.Min);
            metrics.Add("sweep.sizeMap.max", size.Max);
        }

        private static RaidInputs Inputs(RaidDef def, float heat, float value, float ruralDistance, bool night,
            RaidTuning tuning)
        {
            return new RaidInputs
            {
                Heat = heat,
                BaseValue = value,
                ZombiesNear = def.UrbanZombiesNear,
                IsRural = ruralDistance > 0f,
                NearestSettlementDistanceMetres = ruralDistance,
                NearestSettlementTurned = def.Turned,
                Hour = night ? 22f : 12f,
                OutbreakActive = true,
                GameHour = 100f,
                CooldownUntilGameHour = 0f,
                HasStructures = true
            };
        }

        private static float Chance(RaidDef def, float heat, float value, float distance, bool night, RaidTuning tuning)
        {
            RaidInputs inputs = Inputs(def, heat, value, distance, night, tuning);
            var rng = new DeterministicRandom(3UL);
            return RaidDirector.Evaluate(inputs, tuning, ref rng).Chance;
        }

        private static void WriteTuning(MetricBag metrics, RaidTuning tuning)
        {
            metrics.Add("tuning.heatRef", tuning.HeatRef);
            metrics.Add("tuning.valueRef", tuning.ValueRef);
            metrics.Add("tuning.pressureRef", tuning.PressureRef);
            metrics.Add("tuning.ruralCutoffMetres", tuning.RuralCutoffMetres);
            metrics.Add("tuning.kHeat", tuning.KHeat);
            metrics.Add("tuning.kValue", tuning.KValue);
            metrics.Add("tuning.kNight", tuning.KNight);
            metrics.Add("tuning.sizeBase", tuning.SizeBase);
            metrics.Add("tuning.sizeHeat", tuning.SizeHeat);
            metrics.Add("tuning.sizeValue", tuning.SizeValue);
            metrics.Add("tuning.sizeNight", tuning.SizeNight);
            metrics.Add("tuning.minRaiders", tuning.MinRaiders);
            metrics.Add("tuning.maxRaiders", tuning.MaxRaiders);
            metrics.Add("tuning.nightStartHour", tuning.NightStartHour);
            metrics.Add("tuning.nightEndHour", tuning.NightEndHour);
            metrics.Add("night.window", "20:00-05:00");
        }

        private static List<float> Sweep(float from, float to, int count)
        {
            var values = new List<float>(count);
            for (int i = 0; i < count; i++) values.Add(from + (to - from) * i / (count - 1));
            return values;
        }

        private static string[] Labels(List<float> values)
        {
            var labels = new string[values.Count];
            for (int i = 0; i < values.Count; i++)
                labels[i] = values[i].ToString("0.##", CultureInfo.InvariantCulture);
            return labels;
        }

        /// <summary>
        /// Finds a seed whose first roll is below the threshold, so the size heatmap reads
        /// <see cref="RaidDecision.Size"/> from a real launch on every cell instead of the formula alone.
        /// </summary>
        private static ulong SeedWithFirstRollBelow(float threshold)
        {
            for (ulong seed = 1UL; seed < 1000000UL; seed++)
            {
                var rng = new DeterministicRandom(seed);
                if (rng.NextFloat01() < threshold) return seed;
            }
            throw new InvalidOperationException("no deterministic launch seed below " + threshold);
        }

        private static string Key(float value) =>
            value.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', '_');
    }
}
