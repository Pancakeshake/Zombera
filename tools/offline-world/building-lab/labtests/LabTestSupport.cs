// LabTestSupport.cs — drives the real CLI in-process and owns its output folders (inside the lab tree).
using System;
using System.IO;

namespace Zombera.BuildingLab.Tests
{
    internal static class LabTestSupport
    {
        public static string ScenariosDir => Path.Combine(AppContext.BaseDirectory, "scenarios");

        public static RunResult Invoke(params string[] args)
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int code = LabCli.Run(args, stdout, stderr);
            return new RunResult(code, stdout.ToString(), stderr.ToString());
        }

        public static string NewDir(string label)
        {
            string path = Path.Combine(AppContext.BaseDirectory, label + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        public static string WriteScenario(string label, string json)
        {
            string dir = NewDir(label);
            string path = Path.Combine(dir, "scenario.json");
            File.WriteAllText(path, json);
            return path;
        }

        public static void DeleteQuietly(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
        }
    }

    internal readonly struct RunResult
    {
        public RunResult(int exitCode, string stdout, string stderr)
        {
            ExitCode = exitCode;
            Stdout = stdout;
            Stderr = stderr;
        }

        public int ExitCode { get; }
        public string Stdout { get; }
        public string Stderr { get; }
    }
}
