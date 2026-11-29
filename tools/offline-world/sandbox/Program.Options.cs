// Program.Options.cs — the command-line vocabulary. Split out of Program.cs so the entry point stays
// below the 500-line rule; the option meanings are unchanged from brief 45A. Brief 45B adds only
// `--layers` (opt-in render overlays) and `--seeds` (seed sweep), both inert unless supplied.
// Brief 58 adds `--outbreak-grace off|auto|<days>`, default off.

using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Sandbox.Render;
using Zombera.Sandbox.Sim;

namespace Zombera.Sandbox
{
    internal static partial class Program
    {
        private static SandboxOptions Parse(string[] args)
        {
            var options = new SandboxOptions();
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                switch (arg)
                {
                    case "--seed":
                        options.Seed = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture);
                        break;
                    case "--seeds":
                        options.Seeds = ParseSeeds(Next(args, ref i));
                        break;
                    case "--days":
                        options.Days = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture);
                        break;
                    case "--city":
                        options.City = Next(args, ref i);
                        break;
                    case "--out":
                        options.OutDir = Next(args, ref i);
                        break;
                    case "--timing":
                        options.Timing = true;
                        break;
                    case "--selftest":
                        options.SelfTest = true;
                        break;
                    case "--check-golden":
                        options.CheckGolden = true;
                        break;
                    case "--write-golden":
                        options.GoldenPath = Next(args, ref i);
                        break;
                    case "--repo-root":
                        options.RepoRoot = Next(args, ref i);
                        break;
                    case "--trace":
                        options.Trace = true;
                        break;
                    case "--resident-snapshot":
                        options.ResidentSnapshot = true;
                        break;
                    case "--position-frames":
                        options.PositionFrames = true;
                        break;
                    case "--layers":
                        options.Layers = OverlayLayers.Parse(Next(args, ref i));
                        break;
                    case "--rules":
                        ApplyRules(options, Next(args, ref i));
                        break;
                    case "--outbreak-grace":
                        ApplyOutbreakGrace(options, Next(args, ref i));
                        break;
                    case "--population":
                        ApplyPopulation(options, Next(args, ref i));
                        break;
                    case "--storeys":
                        ApplyStoreys(options, Next(args, ref i));
                        break;
                    case "--footprint":
                        ApplyFootprint(options, Next(args, ref i));
                        break;
                    case "--scenario":
                        options.ScenarioPath = Next(args, ref i);
                        break;
                    case "--all-scenarios":
                        // Optional folder: the default is tools\offline-world\sandbox\scenarios.
                        options.AllScenarios = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                            ? Next(args, ref i)
                            : "-";
                        break;
                    default:
                        throw new ArgumentException("unknown argument '" + arg + "'");
                }
            }

            if (options.Days < 1) throw new ArgumentException("--days must be at least 1");
            return options;
        }

        /// <summary>`--seeds 1,2,3,7,42` — order is kept, a repeated seed is measured once.</summary>
        private static List<int> ParseSeeds(string value)
        {
            var seeds = new List<int>();
            foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var text = raw.Trim();
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed) || seed < 1)
                    throw new ArgumentException("--seeds expects positive integers, got '" + text + "'");
                if (!seeds.Contains(seed)) seeds.Add(seed);
            }

            if (seeds.Count == 0) throw new ArgumentException("--seeds needs at least one seed");
            return seeds;
        }

        /// <summary>
        ///     `--rules turning` switches the linked turning layer on. It changes the seed-1 output (the rise
        ///     delay comes from TurnRules.DelaySeconds instead of the model's own RNG), so it is opt-in and
        ///     the default run keeps the frozen golden. `all` is accepted as the same thing for now.
        /// </summary>
        private static void ApplyRules(SandboxOptions options, string value)
        {
            foreach (var rule in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var name = rule.Trim();
                if (name.Equals("turning", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    options.RulesTurning = true;
                    continue;
                }

                if (name.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("default", StringComparison.OrdinalIgnoreCase)) continue;

                throw new ArgumentException("unknown --rules value '" + name + "' (known: turning, none)");
            }
        }

        /// <summary>
        ///     `--outbreak-grace off|auto|0..60` (brief 58). off is the default and touches no product
        ///     state, so a plain run keeps the frozen golden. auto rolls 7-14 days from the world seed;
        ///     an integer is an explicit grace length. The resolved value lives on the gate; whether the
        ///     linked schedule exists is OutbreakGrace's decision, not this parser's.
        /// </summary>
        private static void ApplyOutbreakGrace(SandboxOptions options, string value)
        {
            var mode = value.Trim();
            if (mode.Equals(OutbreakGrace.Off, StringComparison.OrdinalIgnoreCase))
            {
                options.OutbreakGrace = OutbreakGrace.Off;
            }
            else if (mode.Equals(OutbreakGrace.Auto, StringComparison.OrdinalIgnoreCase))
            {
                options.OutbreakGrace = OutbreakGrace.Auto;
            }
            else if (int.TryParse(mode, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) &&
                     days >= OutbreakGrace.MinDays && days <= OutbreakGrace.MaxDays)
            {
                options.OutbreakGrace = days.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                throw new ArgumentException("--outbreak-grace expects off, auto or " + OutbreakGrace.MinDays +
                                            ".." + OutbreakGrace.MaxDays + " days, got '" + value + "'");
            }

            // Per-seed options are built fresh by SeedSweep; the static default is how that path inherits
            // the process's flag without a SeedSweep.cs edit.
            SandboxOptions.DefaultOutbreakGrace = options.OutbreakGrace;
            OutbreakGrace.EnsureSupported(options.OutbreakGrace);
        }

        /// <summary>
        ///     `--population fallback` is the live host as measured on 2026-10-28: PopulationService called
        ///     PopulationGenerator WITHOUT a bedroom table, so every house used the storeys/footprint rule.
        ///     `plans` (the default) is the shipped bedroom-table path. Both are deterministic.
        /// </summary>
        private static void ApplyPopulation(SandboxOptions options, string value)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "plans":
                case "bedroom-table":
                case "default":
                    options.PopulationFallback = false;
                    return;
                case "fallback":
                case "legacy":
                    options.PopulationFallback = true;
                    return;
                default:
                    throw new ArgumentException("unknown --population value '" + value +
                                                "' (known: plans, fallback)");
            }
        }

        /// <summary>
        ///     `--storeys data` reads HouseRecord.Storeys from data\archetype-storeys.json (the live
        ///     HousePlanAsset storeyCount). The default is the record's documented 1.
        /// </summary>
        private static void ApplyStoreys(SandboxOptions options, string value)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "one":
                case "default":
                    options.StoreysFromData = false;
                    return;
                case "data":
                case "plan":
                case "archetype":
                    options.StoreysFromData = true;
                    return;
                default:
                    throw new ArgumentException("unknown --storeys value '" + value +
                                                "' (known: one, data)");
            }
        }

        /// <summary>
        ///     `--footprint plan` measures each house from its plan cells (live's HouseInstance.WorldBounds),
        ///     instead of the recorded placed mesh bounds. Only the fallback bedroom rule reads Area, so this
        ///     is a control for the 150 m2 large-lot test, not a default behaviour.
        /// </summary>
        private static void ApplyFootprint(SandboxOptions options, string value)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "placed":
                case "placed-bounds":
                case "default":
                    options.PlanFootprint = false;
                    return;
                case "plan":
                case "plan-cells":
                    options.PlanFootprint = true;
                    return;
                default:
                    throw new ArgumentException("unknown --footprint value '" + value +
                                                "' (known: placed, plan)");
            }
        }

        private static string Next(string[] args, ref int index)
        {
            if (index + 1 >= args.Length) throw new ArgumentException("missing value for " + args[index]);
            return args[++index];
        }
    }
}
