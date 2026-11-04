// Landscaping L1 lab CLI. Deterministic, no clock, no System.Random.
// Exit 0 = every verdict as expected, 9 = unexpected verdict/execution error, 2 = bad input.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Zombera.LandscapingLab.Scenarios;
using Zombera.LandscapingLab.World;

namespace Zombera.LandscapingLab
{
    internal static class Program
    {
        private const int ExitOk = 0;
        private const int ExitUnexpected = 9;
        private const int ExitBadInput = 2;

        private static int Main(string[] args)
        {
            try
            {
                Options options = Options.Parse(args);
                return Run(options);
            }
            catch (BadInputException exception)
            {
                Console.Error.WriteLine("bad input: " + exception.Message);
                return ExitBadInput;
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException ||
                                              exception is UnauthorizedAccessException)
            {
                Console.Error.WriteLine("bad input: " + exception.Message);
                return ExitBadInput;
            }
        }

        private static int Run(Options options)
        {
            string root = FindWorktreeRoot();
            string dataRoot = FindDataRoot(root);
            WorldData world = WorldData.Load(root, dataRoot, 1);
            Console.WriteLine("SEED=1 " + world.DescribeTile());
            Console.WriteLine("DATA=" + dataRoot);
            if (world.RawTileX != world.TileX || world.RawTileZ != world.TileZ)
            {
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "RAW_STREET_WINNER tile=({0},{1}) streetKm={2:0.000} excluded=no-relief (flat window cannot hold a sloped pad)",
                    world.RawTileX, world.RawTileZ, world.RawTileStreetLength / 1000.0));
            }

            string outRoot = options.OutDir ?? Path.Combine(root, "artifacts", "landscaping", "l1", "out");
            Directory.CreateDirectory(outRoot);
            List<LabScenario> scenarios = Select(options);
            var lines = new List<string>();
            bool allAsExpected = true;
            int passed = 0;
            foreach (LabScenario scenario in scenarios)
            {
                DeleteScenarioDirectory(outRoot, scenario.Name);
                ScenarioResult result;
                try
                {
                    result = scenario.Run(world, outRoot);
                }
                catch (Exception exception)
                {
                    result = new ScenarioResult(scenario.Name, scenario.ExpectFail) { Error = exception.Message };
                }

                if (result.AsExpected) passed++;
                else allAsExpected = false;
                Console.WriteLine(result.VerdictLine());
                foreach (string key in result.Key) Console.WriteLine("    " + key);
                lines.AddRange(Summary(result));
            }

            File.WriteAllLines(Path.Combine(outRoot, "summary.md"), lines, new UTF8Encoding(false));
            Console.WriteLine("SUITE pass=" + passed + " fail=" + (scenarios.Count - passed));
            Console.WriteLine("OUT=" + Path.GetFullPath(outRoot));
            return allAsExpected ? ExitOk : ExitUnexpected;
        }

        private static List<LabScenario> Select(Options options)
        {
            List<LabScenario> all = ScenarioRegistry.All();
            if (options.All) return all;
            var selected = new List<LabScenario>();
            foreach (LabScenario scenario in all)
            {
                if (string.Equals(scenario.Name, options.ScenarioName, StringComparison.Ordinal)) selected.Add(scenario);
            }

            if (selected.Count == 0) throw new BadInputException("unknown scenario '" + options.ScenarioName + "'");
            return selected;
        }

        private static IEnumerable<string> Summary(ScenarioResult result)
        {
            var lines = new List<string>();
            lines.Add("## " + result.Name + " — " + (result.Pass ? "verdict pass" : "verdict fail")
                      + (result.ExpectFail ? " (expectFail)" : string.Empty)
                      + (result.Error != null ? " error=" + result.Error : string.Empty));
            foreach (string key in result.Key) lines.Add("- " + key);
            lines.Add(string.Empty);
            return lines;
        }

        private static void DeleteScenarioDirectory(string outRoot, string name)
        {
            string directory = Path.Combine(outRoot, name);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        private static string FindDataRoot(string worktreeRoot)
        {
            string local = Path.Combine(worktreeRoot, "artifacts", "offline-world", "chain", "seed-1");
            if (Directory.Exists(local)) return worktreeRoot;
            const string live = @"A:\Zombera";
            if (Directory.Exists(Path.Combine(live, "artifacts", "offline-world", "chain", "seed-1")))
                return live;
            throw new BadInputException("recorded chain inputs not found under the worktree or A:\\Zombera");
        }

        private static string FindWorktreeRoot()
        {
            string[] roots = { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (string start in roots)
            {
                var directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    if (Directory.Exists(Path.Combine(directory.FullName, "Assets")) &&
                        Directory.Exists(Path.Combine(directory.FullName, "tools")) &&
                        File.Exists(Path.Combine(directory.FullName, "artifacts", "landscaping", "PLAN.md")))
                    {
                        return directory.FullName;
                    }

                    directory = directory.Parent;
                }
            }

            throw new BadInputException("cannot find the worktree root (Assets + tools + artifacts/landscaping/PLAN.md)");
        }

        private sealed class Options
        {
            public bool All;
            public string ScenarioName;
            public string OutDir;

            public static Options Parse(string[] args)
            {
                var options = new Options();
                for (int i = 0; i < args.Length; i++)
                {
                    switch (args[i])
                    {
                        case "--all":
                            options.All = true;
                            break;
                        case "--scenario":
                            options.ScenarioName = Next(args, ref i);
                            break;
                        case "--out":
                            options.OutDir = Next(args, ref i);
                            break;
                        default:
                            throw new BadInputException("unknown argument " + args[i]);
                    }
                }

                if (options.All == (options.ScenarioName != null))
                    throw new BadInputException("expected exactly one of --all or --scenario <name>");
                return options;
            }

            private static string Next(string[] args, ref int index)
            {
                if (index + 1 >= args.Length) throw new BadInputException(args[index] + " needs a value");
                return args[++index];
            }
        }

        private sealed class BadInputException : Exception
        {
            public BadInputException(string message) : base(message)
            {
            }
        }
    }
}
