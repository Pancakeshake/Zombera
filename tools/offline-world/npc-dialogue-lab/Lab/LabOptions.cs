// Command line: one run selector (or --all) plus optional output/input overrides.
using System;

namespace Zombera.NpcDialogueLab.Lab
{
    public sealed class LabOptions
    {
        public string OutDir;
        public string HousesPath;

        public bool Census;
        public bool Curves;
        public bool Economy;
        public bool Recruit;

        public static bool TryParse(string[] args, out LabOptions options, out string error)
        {
            options = new LabOptions
            {
                OutDir = LabPaths.DefaultOut,
                HousesPath = LabPaths.DefaultHouses
            };
            error = null;

            bool all = false;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                switch (arg)
                {
                    case "--all":
                        all = true;
                        break;
                    case "--census":
                        options.Census = true;
                        break;
                    case "--curves":
                        options.Curves = true;
                        break;
                    case "--economy":
                        options.Economy = true;
                        break;
                    case "--recruit":
                        options.Recruit = true;
                        break;
                    case "--out":
                        if (!TryTakeValue(args, ref i, out options.OutDir, out error))
                        {
                            return false;
                        }
                        break;
                    case "--houses":
                        if (!TryTakeValue(args, ref i, out options.HousesPath, out error))
                        {
                            return false;
                        }
                        break;
                    default:
                        error = "unknown argument '" + arg + "'.";
                        return false;
                }
            }

            if (all)
            {
                options.Census = true;
                options.Curves = true;
                options.Economy = true;
                options.Recruit = true;
            }

            if (!options.Census && !options.Curves && !options.Economy && !options.Recruit)
            {
                error = "no run selected (use --all or one or more of --census --curves --economy --recruit).";
                return false;
            }

            return true;
        }

        private static bool TryTakeValue(string[] args, ref int index, out string value, out string error)
        {
            value = null;
            error = null;
            if (index + 1 >= args.Length)
            {
                error = "missing value after '" + args[index] + "'.";
                return false;
            }

            index++;
            value = args[index];
            return true;
        }
    }
}
