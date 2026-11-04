// Entry point for the offline NPC dialogue lab. Pure console: inputs in, JSON + static PNG out.
using System;
using System.IO;
using Zombera.NpcDialogueLab.Lab;
using Zombera.NpcDialogueLab.Lab.Runs;

namespace Zombera.NpcDialogueLab
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            LabOptions options;
            string error;
            if (!LabOptions.TryParse(args, out options, out error))
            {
                Console.Error.WriteLine(error);
                PrintUsage();
                return 2;
            }

            try
            {
                Run(options);
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                return 1;
            }
        }

        private static void Run(LabOptions options)
        {
            Directory.CreateDirectory(options.OutDir);
            Console.WriteLine("out: " + options.OutDir);

            if (options.Census)
            {
                Console.WriteLine("census: " + CensusRun.Execute(options));
            }

            if (options.Curves)
            {
                Console.WriteLine("curves: " + CurvesRun.Execute(options));
            }

            if (options.Economy)
            {
                Console.WriteLine("economy: " + EconomyRun.Execute(options));
            }

            if (options.Recruit)
            {
                Console.WriteLine("recruit: " + RecruitRun.Execute(options));
            }
        }

        private static void PrintUsage()
        {
            Console.Error.WriteLine("usage: dotnet run -c Release -- [--all | --census | --curves | --economy | --recruit]");
            Console.Error.WriteLine("                                         [--out <dir>] [--houses <city-houses.json>]");
            Console.Error.WriteLine("default out: " + LabPaths.DefaultOut);
            Console.Error.WriteLine("default houses: " + LabPaths.DefaultHouses);
        }
    }
}
