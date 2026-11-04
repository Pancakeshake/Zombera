// NUnitLite entry point plus the --curves generator mode used by Make-Curves.ps1.
using System;
using System.IO;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using NUnitLite;

[assembly: NonParallelizable]
[assembly: LevelOfParallelism(1)]

namespace Zombera.OfflineMelee.Tests
{
    public static class Runner
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Length >= 2 && args[0] == "--curves")
            {
                return WriteCurves(args[1]);
            }

            return new AutoRun(Assembly.GetExecutingAssembly()).Execute(args);
        }

        private static int WriteCurves(string path)
        {
            var json = CurveGenerator.GenerateJson();
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, json, new UTF8Encoding(false));
            Console.WriteLine("melee-curves written: " + path + " (" + json.Length + " chars)");
            return 0;
        }
    }
}
