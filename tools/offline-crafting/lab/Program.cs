// Offline crafting lab entry point.
// Commands: validate | golden | xp | quality | salvage | export | items [--write] | stations | c6 | all
using System;
using System.Collections.Generic;
using System.IO;

namespace Zombera.OfflineCrafting.Lab
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            var command = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "all";
            var write = HasFlag(args, "--write");
            try
            {
                LabPaths.Initialize();
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("lab: " + exception.Message);
                return 2;
            }

            List<CommandResult> results;
            if (string.Equals(command, "all", StringComparison.Ordinal))
            {
                results = RunAll();
            }
            else
            {
                var single = RunSingle(command, write);
                if (single == null)
                {
                    PrintUsage();
                    return 2;
                }

                results = new List<CommandResult> { single };
            }

            var summaryLines = new List<string>();
            var pass = results.Count > 0;
            for (var i = 0; i < results.Count; i++)
            {
                summaryLines.Add(results[i].Summary);
                Console.WriteLine(results[i].Summary);
                pass = pass && results[i].Pass;
            }

            if (string.Equals(command, "all", StringComparison.Ordinal))
            {
                var allLine = "all " + (pass ? "PASS" : "FAIL") + " commands=" + results.Count
                    + " passed=" + CountPassed(results);
                summaryLines.Add(allLine);
                Console.WriteLine(allLine);
            }

            File.WriteAllText(LabPaths.Output("summary.txt"), string.Join(Environment.NewLine, summaryLines) + Environment.NewLine);
            return pass ? 0 : 1;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (var i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i].Trim(), flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static List<CommandResult> RunAll()
        {
            return new List<CommandResult>
            {
                ValidateCommand.Run(),
                GoldenCommand.Run(),
                XpCommand.Run(),
                QualityCommand.Run(),
                SalvageCommand.Run(),
                ExportCommand.Run(),
                ItemsCommand.Run(false),
                StationsCommand.Run(),
                C6Command.Run()
            };
        }

        private static CommandResult RunSingle(string command, bool write)
        {
            switch (command)
            {
                case "validate": return ValidateCommand.Run();
                case "golden": return GoldenCommand.Run();
                case "xp": return XpCommand.Run();
                case "quality": return QualityCommand.Run();
                case "salvage": return SalvageCommand.Run();
                case "export": return ExportCommand.Run();
                case "items": return ItemsCommand.Run(write);
                case "stations": return StationsCommand.Run();
                case "c6": return C6Command.Run();
                default: return null;
            }
        }

        private static int CountPassed(List<CommandResult> results)
        {
            var passed = 0;
            for (var i = 0; i < results.Count; i++)
            {
                if (results[i].Pass)
                {
                    passed++;
                }
            }

            return passed;
        }

        private static void PrintUsage()
        {
            Console.Error.WriteLine("usage: Zombera.OfflineCrafting.Lab <validate|golden|xp|quality|salvage|export|items|stations|c6|all> [--write]");
        }
    }
}
