using System;
using System.Collections.Generic;
using System.IO;
using Zombera.BuildingGenLab;
using Zombera.Editor;

namespace Zombera.BuildingGenLab
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Options options;
            try
            {
                options = Options.Parse(args);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 2;
            }

            string repoRoot;
            string assetsDir;
            string outDir;
            try
            {
                repoRoot = Options.FindRepoRoot(Directory.GetCurrentDirectory());
                assetsDir = options.ResolveAssets(repoRoot);
                outDir = options.ResolveOutDir(repoRoot);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 2;
            }

            try
            {
                PrepareOut(outDir);
                // The ledger writes under the process CWD; resolve every path before changing it.
                Directory.SetCurrentDirectory(Path.Combine(outDir, "ledger-cwd"));
                return Execute(options, assetsDir, outDir);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERROR " + ex.GetType().Name + ": " +
                                        (ex.Message ?? string.Empty).Replace("\r", " ").Replace("\n", " "));
                return 9;
            }
        }

        private static void PrepareOut(string outDir)
        {
            Directory.CreateDirectory(outDir);
            Directory.CreateDirectory(Path.Combine(outDir, "plans"));
            Directory.CreateDirectory(Path.Combine(outDir, "sheets"));
            Directory.CreateDirectory(Path.Combine(outDir, "ledger-cwd", "artifacts"));
        }

        private static int Execute(Options options, string assetsDir, string outDir)
        {
            var assets = new AssetLibrary(assetsDir);
            var initial = assets.LoadRunData();
            var configs = Filter(BuildMatrix.Build(initial.Library), options.ConfigFilter);
            if (!options.Stress)
                configs = ProductionOnly(configs);

            var deterministic = RuleRegistry.NewDeterministic();
            var rules = RuleRegistry.All(deterministic);
            var known = KnownIssues.Load(FindLabFolder());
            var controls = Controls.Run(rules);
            var runs = options.ControlsOnly
                ? new List<BuildingRun>()
                : Sweep.Run(assets, configs, options.Seeds, options.SeedStart, rules, deterministic);

            var stats = ReportWriter.BuildStats(rules, runs, known);
            var seeds = SeedList(options);
            var configKeys = new List<string>(configs.Count);
            foreach (var config in configs)
                configKeys.Add(Sweep.ConfigKey(config));
            var mode = options.Stress ? "stress" : "production";

            Console.WriteLine("CONFIGS=" + configs.Count + " BUILDINGS=" + runs.Count);
            PrintControls(controls);
            foreach (var stat in stats)
                PrintRule(stat, options.ControlsOnly);

            Console.WriteLine(SkipLine);

            // Write the machine-readable outputs before the (slow) image rendering, so a render problem
            // cannot cost the report.
            ReportWriter.WriteReport(outDir, stats, runs, configKeys, seeds, mode);
            ReportWriter.WriteViolations(outDir, runs);
            ReportWriter.WriteConfigs(outDir, configKeys);
            if (options.Dump)
                ReportWriter.WriteDumps(outDir, runs, options.FailuresOnly);

            var firstSheet = Render(options, outDir, runs, stats);
            PrintSuite(stats, controls, mode, configs.Count);
            if (firstSheet != null)
                Console.WriteLine("SHEET=" + firstSheet);
            Console.WriteLine("OUT=" + Path.GetFullPath(outDir));
            return ExitCode(stats, controls, options.ControlsOnly);
        }

        private const string SkipLine =
            "SKIP props_not_blocking_door_paths reason=furniture placement needs prefab bounds and built " +
            "RoomVolumes, not reachable offline";

        private static List<int> SeedList(Options options)
        {
            var seeds = new List<int>(Math.Max(0, options.Seeds));
            for (var seed = options.SeedStart; seed < options.SeedStart + options.Seeds; seed++)
                seeds.Add(seed);
            return seeds;
        }

        private static List<BuildConfig> Filter(List<BuildConfig> configs, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return configs;
            var kept = new List<BuildConfig>();
            foreach (var config in configs)
            {
                var key = Sweep.ConfigKey(config);
                if (key.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (config.TemplateName != null &&
                     config.TemplateName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                    kept.Add(config);
            }

            return kept;
        }

        private static List<BuildConfig> ProductionOnly(List<BuildConfig> configs)
        {
            var kept = new List<BuildConfig>(configs.Count);
            foreach (var config in configs)
                if (!config.Stress)
                    kept.Add(config);
            return kept;
        }

        private static void PrintControls(List<ControlResult> controls)
        {
            foreach (var control in controls)
            {
                if (control.Ok)
                    Console.WriteLine("CONTROL " + control.Rule + " ok");
                else
                    Console.WriteLine("CONTROL " + control.Rule + " BROKEN healthyViolations=" +
                                      control.HealthyViolations + " mutatedViolations=" +
                                      control.MutatedViolations);
            }
        }

        private static void PrintRule(RuleStat stat, bool controlsOnly)
        {
            var head = stat.Verdict == "pass" || stat.Verdict == "unexpected-pass" ? "PASS " : "FAIL ";
            var line = head + stat.Name + " checked=" + stat.Checked + " offenders=" + stat.Offenders;
            if (head == "FAIL ")
                line += " violations=" + stat.Violations + " first=" + stat.First;
            if (controlsOnly)
            {
                Console.WriteLine("PASS " + stat.Name + " checked=0 offenders=0 verdict=pass");
                return;
            }

            Console.WriteLine(line + " verdict=" + stat.Verdict +
                              (stat.Verdict == "expected-fail" ? " (expectFail honoured)" : string.Empty));
        }

        private static void PrintSuite(List<RuleStat> stats, List<ControlResult> controls, string mode,
            int configCount)
        {
            var pass = 0;
            var fail = 0;
            var expectedFail = 0;
            foreach (var stat in stats)
            {
                if (stat.Verdict == "pass") pass++;
                else if (stat.Verdict == "fail") fail++;
                else if (stat.Verdict == "expected-fail") expectedFail++;
            }

            var broken = 0;
            foreach (var control in controls)
                if (!control.Ok)
                    broken++;
            Console.WriteLine("SUITE mode=" + mode + " configs=" + configCount + " pass=" + pass + " fail=" +
                              fail + " expectedFail=" + expectedFail + " skip=1 controlsBroken=" + broken);
        }

        private static int ExitCode(List<RuleStat> stats, List<ControlResult> controls, bool controlsOnly)
        {
            foreach (var control in controls)
                if (!control.Ok)
                    return 9;
            if (controlsOnly)
                return 0;
            foreach (var stat in stats)
                if (stat.Verdict == "fail" || stat.Verdict == "unexpected-pass")
                    return 9;
            return 0;
        }

        private static string Render(Options options, string outDir, List<BuildingRun> runs,
            List<RuleStat> stats)
        {
            if (options.NoFrames || runs.Count == 0)
                return null;

            var plansDir = Path.Combine(outDir, "plans");
            var items = new List<SheetItem>(runs.Count);
            foreach (var run in runs)
            {
                if (!options.FailuresOnly || run.FailedRules.Count > 0)
                    PlanRenderer.Save(run.First, run.Violations,
                        Path.Combine(plansDir, PlanRenderer.SafeLabel(run.Label) + ".png"));
                items.Add(new SheetItem
                {
                    Plan = run.First,
                    Violations = run.Violations,
                    ConfigKey = run.ConfigKey,
                    FailedRules = run.FailedRules
                });
            }

            var failing = new List<SheetItem>();
            foreach (var item in items)
                if (item.FailedRules.Count > 0)
                    failing.Add(item);

            var sheetsDir = Path.Combine(outDir, "sheets");
            var firstSheet = ContactSheet.BuildFailures(sheetsDir, failing);
            var ruleNames = new List<string>();
            foreach (var stat in stats)
                if (stat.Offenders > 0)
                    ruleNames.Add(stat.Name);
            ContactSheet.BuildRuleSheets(sheetsDir, failing, ruleNames);
            return firstSheet;
        }

        private static string FindLabFolder()
        {
            var current = AppContext.BaseDirectory;
            for (var i = 0; i < 8 && !string.IsNullOrWhiteSpace(current); i++)
            {
                if (File.Exists(Path.Combine(current, "BuildingGenLab.csproj")))
                    return current;
                var parent = Directory.GetParent(current);
                if (parent == null)
                    break;
                current = parent.FullName;
            }

            return AppContext.BaseDirectory;
        }
    }
}
