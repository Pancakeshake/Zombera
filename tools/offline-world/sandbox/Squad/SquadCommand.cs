#if SANDBOX_PHASE2
// SquadCommand.cs — the `squad` command surface for the offline mirror. NOT wired into Program.cs on
// purpose: the architect owns that dispatch line. Everything here is inside SANDBOX_PHASE2, so the
// default sandbox build never sees it.
//
//   squad formation --type Wedge --count 8 --spacing 1.4 [--depth 1.4] [--out <json>]
//   squad selftest
//   squad golden --out <json>          (regenerates the drift-row-14 golden; deliberate use only)

using System;
using Zombera.Sim.Squad;
using System.Globalization;
using System.IO;
using System.Text;
using Vector3 = System.Numerics.Vector3;

namespace Zombera.Sandbox.Squad
{
    public static class SquadCommand
    {
        public static int Run(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                Usage();
                return 2;
            }

            var index = string.Equals(args[0], "squad", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if (index >= args.Length)
            {
                Usage();
                return 2;
            }

            switch (args[index])
            {
                case "formation":
                    return RunFormation(args, index + 1);
                case "selftest":
                    return Tests.SquadRulesTests.RunAll() == 0 ? 0 : 1;
                case "golden":
                    return RunGolden(args, index + 1);
                default:
                    Console.Error.WriteLine("squad: unknown command '" + args[index] + "'");
                    Usage();
                    return 2;
            }
        }

        private static int RunFormation(string[] args, int start)
        {
            var formation = FormationType.Wedge;
            var spacing = SquadTuning.SlotSpacing;
            var depthSpacing = SquadTuning.DepthSpacing;
            var count = 0;
            var hasCount = false;
            string outPath = null;

            for (var i = start; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--type":
                        if (!Next(args, ref i, out var typeText)) return UsageError("--type needs a value");
                        if (!FormationRules.TryParse(typeText, out formation))
                            return UsageError("unknown formation '" + typeText + "'");
                        break;
                    case "--count":
                        if (!Next(args, ref i, out var countText)) return UsageError("--count needs a value");
                        if (!int.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out count) ||
                            count < 0)
                            return UsageError("--count must be a non-negative integer");
                        hasCount = true;
                        break;
                    case "--spacing":
                        if (!Next(args, ref i, out var spacingText)) return UsageError("--spacing needs a value");
                        if (!TryParseFloat(spacingText, out spacing)) return UsageError("--spacing must be a number");
                        break;
                    case "--depth":
                        if (!Next(args, ref i, out var depthText)) return UsageError("--depth needs a value");
                        if (!TryParseFloat(depthText, out depthSpacing))
                            return UsageError("--depth must be a number");
                        break;
                    case "--out":
                        if (!Next(args, ref i, out outPath)) return UsageError("--out needs a value");
                        break;
                    default:
                        return UsageError("unknown argument '" + args[i] + "'");
                }
            }

            if (!hasCount) return UsageError("--count is required");

            var settings = new FormationSettings { SlotSpacing = spacing, DepthSpacing = depthSpacing };
            var slots = FormationRules.CalculateSlots(formation, Vector3.Zero, Vector3.UnitZ, count, settings);
            var json = FormationJson(formation, count, settings, slots);

            if (string.IsNullOrEmpty(outPath))
            {
                Console.WriteLine(json);
                return 0;
            }

            return WriteFile(outPath, json);
        }

        private static int RunGolden(string[] args, int start)
        {
            string outPath = null;
            for (var i = start; i < args.Length; i++)
            {
                if (args[i] != "--out") return UsageError("unknown argument '" + args[i] + "'");
                if (!Next(args, ref i, out outPath)) return UsageError("--out needs a value");
            }

            if (string.IsNullOrEmpty(outPath)) return UsageError("squad golden requires --out <json>");

            var entries = Tests.FormationGolden.Write(outPath);
            Console.WriteLine("golden written: " + Path.GetFullPath(outPath) + " (" + entries + " entries)");
            return 0;
        }

        private static string FormationJson(
            FormationType formation, int count, FormationSettings settings, System.Collections.Generic.List<Vector3> slots)
        {
            var builder = new StringBuilder();
            builder.Append("{\"formation\":\"").Append(FormationRules.Name(formation)).Append('"');
            builder.Append(",\"count\":").Append(count.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"spacing\":").Append(F(settings.SlotSpacing));
            builder.Append(",\"depthSpacing\":").Append(F(settings.DepthSpacing));
            builder.Append(",\"centre\":[0,0,0],\"forward\":[0,0,1],\"slots\":[");
            for (var i = 0; i < slots.Count; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append('[').Append(F(slots[i].X)).Append(',').Append(F(slots[i].Y)).Append(',')
                    .Append(F(slots[i].Z)).Append(']');
            }

            builder.Append("]}");
            return builder.ToString();
        }

        private static int WriteFile(string path, string contents)
        {
            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(path, contents + "\n", new UTF8Encoding(false));
                Console.WriteLine("wrote " + Path.GetFullPath(path));
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("squad: could not write '" + path + "': " + exception.Message);
                return 2;
            }
        }

        private static bool Next(string[] args, ref int index, out string value)
        {
            if (index + 1 >= args.Length)
            {
                value = null;
                return false;
            }

            value = args[++index];
            return true;
        }

        private static bool TryParseFloat(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static int UsageError(string message)
        {
            Console.Error.WriteLine("squad: " + message);
            Usage();
            return 2;
        }

        private static void Usage()
        {
            Console.Error.WriteLine("usage:");
            Console.Error.WriteLine("  squad formation --type <Line|Wedge|DefensiveCircle|DefaultMovement|SpearWall|Spread>");
            Console.Error.WriteLine("                  --count <n> [--spacing 1.4] [--depth 1.4] [--out <json>]");
            Console.Error.WriteLine("  squad selftest");
            Console.Error.WriteLine("  squad golden --out <json>");
        }
    }
}
#endif
