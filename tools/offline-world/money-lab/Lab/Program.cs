// E1 money lab entry point: build the world, run every strategy, check the gates, write JSON/report/charts.
using System;
using System.IO;

namespace Zombera.MoneyLab
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            string outDir = LabPaths.OutDir;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--out", StringComparison.Ordinal) && i + 1 < args.Length)
                {
                    outDir = Path.GetFullPath(args[++i]);
                }
            }

            try
            {
                Directory.CreateDirectory(outDir);
                return E1Run.Execute(outDir);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("money-lab failed: " + error);
                return 2;
            }
        }
    }
}
