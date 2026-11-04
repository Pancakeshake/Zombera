using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Editor;

namespace Zombera.BuildingGenLab
{
    /// <summary>One building: its two planning runs (for determinism) and every violation found.</summary>
    public sealed class BuildingRun
    {
        public string Label = string.Empty;
        public string ConfigKey = string.Empty;
        public PlanView First;
        public PlanView Second;
        public List<Violation> Violations { get; } = new();
        public List<string> FailedRules { get; } = new();

        public bool Computed => First != null && First.Computed;
    }

    /// <summary>
    ///     Single-threaded sweep. One building is planned TWICE from the same settings so the determinism
    ///     rule gets the pair; a generator exception becomes that building's plan_computes violation and
    ///     the sweep continues.
    /// </summary>
    public static class Sweep
    {
        public static List<BuildingRun> Run(AssetLibrary assets, List<BuildConfig> configs, int seeds,
            int seedStart, IReadOnlyList<IPlanRule> rules, PlanDeterministicRule deterministic)
        {
            var runs = new List<BuildingRun>(configs.Count * Math.Max(0, seeds));
            // One asset instance for the whole sweep, exactly like the editor: the in-memory adjacency
            // merge happens once and every building plans against it.
            var data = assets.LoadRunData();

            foreach (var config in configs)
            {
                var key = ConfigKey(config);
                for (var seed = seedStart; seed < seedStart + seeds; seed++)
                {
                    var run = new BuildingRun { Label = key + "/s" + seed, ConfigKey = key };
                    var settings = config.CreateSettings(data.Library, data.RoomSettings, seed);
                    Debug.ClearCaptures();
                    run.First = Compute(settings, run.Label);
                    Debug.ClearCaptures();
                    run.Second = Compute(settings, run.Label);
                    deterministic.Feed(run.First, run.Second);
                    Check(rules, run);
                    runs.Add(run);
                }
            }

            return runs;
        }

        private static void Check(IReadOnlyList<IPlanRule> rules, BuildingRun run)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in rules)
            {
                var found = new List<Violation>();
                rule.Check(run.First, found);
                foreach (var violation in found)
                {
                    run.Violations.Add(violation);
                    if (seen.Add(violation.Rule))
                        run.FailedRules.Add(violation.Rule);
                }
            }

            run.FailedRules.Sort(StringComparer.Ordinal);
        }

        public static string ConfigKey(BuildConfig config) =>
            config.Category + "/" + (config.Legacy ? "Legacy" : config.TemplateName) + "/" +
            config.Width + "x" + config.Depth + "/f" + config.Floors;

        private static PlanView Compute(GeneratorSettings settings, string label)
        {
            try
            {
                return ModularSingleLevelHouseGeneratorTool.LabComputePlan(settings, label);
            }
            catch (Exception ex)
            {
                return new PlanView
                {
                    Label = label,
                    Category = settings.BuildingCategoryOverride.ToString(),
                    Seed = settings.RandomSeed,
                    Computed = false,
                    Error = ex.GetType().Name + ": " + OneLine(ex.Message) + " frames=" + Frames(ex)
                };
            }
        }

        private static string Frames(Exception ex)
        {
            if (string.IsNullOrWhiteSpace(ex.StackTrace))
                return "none";
            var lines = ex.StackTrace.Replace("\r\n", "\n").Split('\n');
            var frames = new List<string>(3);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                frames.Add(line.Trim());
                if (frames.Count == 3)
                    break;
            }

            return frames.Count == 0 ? "none" : string.Join(" | ", frames);
        }

        private static string OneLine(string value) =>
            (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
    }
}
