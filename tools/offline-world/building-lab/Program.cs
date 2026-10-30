// Program.cs — the building lab CLI: run scenarios, write metrics/report/index and PNG frames.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Zombera.BuildingLab.Render;
using Zombera.BuildingLab.Sim;

namespace Zombera.BuildingLab
{
    internal static class Program
    {
        private static int Main(string[] args) => LabCli.Run(args, Console.Out, Console.Error);
    }

    public static class LabCli
    {
        public const int ExitOk = 0;
        public const int ExitUnexpected = 9;
        public const int ExitBadInput = 2;

        public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
        {
            try
            {
                Options options = Options.Parse(args);
                return RunScenarios(options, stdout);
            }
            catch (BadInputException exception)
            {
                stderr.WriteLine("bad input: " + exception.Message);
                return ExitBadInput;
            }
        }

        private static int RunScenarios(Options options, TextWriter stdout)
        {
            List<string> files = options.ResolveScenarioFiles();
            if (files.Count == 0) throw new BadInputException("no scenario files found");
            string outDir = options.OutDir ?? DefaultOutDir();
            Directory.CreateDirectory(outDir);

            var entries = new List<ScenarioEntry>();
            bool unexpected = false;
            foreach (string file in files)
            {
                ScenarioEntry entry = RunOne(file, outDir, options);
                entries.Add(entry);
                if (!entry.AsExpected) unexpected = true;
                stdout.WriteLine(entry.Line());
            }

            var reports = new List<ScenarioReportEntry>();
            var index = new List<ScenarioIndexEntry>();
            int passed = 0;
            foreach (ScenarioEntry entry in entries)
            {
                reports.Add(ReportOf(entry));
                index.Add(IndexOf(entry));
                if (entry.AsExpected) passed++;
            }
            ReportWriter.WriteSuite(Path.Combine(outDir, "report.json"), reports);
            IndexWriter.Write(Path.Combine(outDir, "index.html"), index);
            stdout.WriteLine("SUITE pass=" + passed + " fail=" + (entries.Count - passed));
            stdout.WriteLine("OUT=" + Path.GetFullPath(outDir));
            return unexpected ? ExitUnexpected : ExitOk;
        }

        private static ScenarioEntry RunOne(string file, string outDir, Options options)
        {
            LabScenario scenario = Load(file);
            var entry = new ScenarioEntry { Scenario = scenario };
            string scenarioDir = Path.Combine(outDir, SafeName(scenario.Name));
            Directory.CreateDirectory(scenarioDir);
            try
            {
                entry.Result = ScenarioRunner.Run(scenario);
                WriteMetrics(Path.Combine(scenarioDir, "metrics.ndjson"), entry.Result);
                if (!options.NoFrames) WriteFrames(entry, outDir);
            }
            catch (Exception exception)
            {
                entry.Error = exception.GetType().Name + ": " + exception.Message;
                entry.Result = new LabRunResult { Name = scenario.Name, ExpectFail = scenario.ExpectFail };
                WriteMetrics(Path.Combine(scenarioDir, "metrics.ndjson"), entry.Result);
            }
            ReportWriter.WriteScenario(Path.Combine(scenarioDir, "scenario.json"), ReportOf(entry));
            return entry;
        }

        private static LabScenario Load(string file)
        {
            try
            {
                return ScenarioLoader.LoadFile(file);
            }
            catch (Exception exception) when (exception is IOException || exception is JsonException
                || exception is InvalidDataException || exception is UnauthorizedAccessException)
            {
                throw new BadInputException("scenario " + file + ": " + exception.Message);
            }
        }

        private static ScenarioReportEntry ReportOf(ScenarioEntry entry)
        {
            return new ScenarioReportEntry
            {
                Name = entry.Scenario.Name,
                Kind = entry.Scenario.Kind,
                Verdict = entry.Result.Verdict ? "pass" : "fail",
                ExpectFail = entry.Scenario.ExpectFail,
                AsExpected = entry.AsExpected,
                Error = entry.Error,
                Passed = entry.Result.Passed,
                Failed = entry.Result.Failed,
                Assertions = entry.Result.Assertions,
                Metrics = entry.Result.Metrics,
                Frames = entry.Result.FramePaths
            };
        }

        private static ScenarioIndexEntry IndexOf(ScenarioEntry entry)
        {
            return new ScenarioIndexEntry
            {
                Name = entry.Scenario.Name,
                Kind = entry.Scenario.Kind,
                Verdict = entry.Result.Verdict ? "pass" : "fail",
                ExpectFail = entry.Scenario.ExpectFail ? "true" : "false",
                Passed = entry.Result.Passed,
                Failed = entry.Result.Failed,
                Assertions = entry.Result.Assertions,
                Metrics = entry.Result.Metrics,
                KeyFrames = KeyFrames(entry.Result.FramePaths),
                ScenarioJson = SafeName(entry.Scenario.Name) + "/scenario.json"
            };
        }

        private static List<string> KeyFrames(List<string> frames)
        {
            var keys = new List<string>();
            if (frames == null || frames.Count == 0) return keys;
            keys.Add(frames[0]);
            int middle = frames.Count / 2;
            if (middle != 0 && middle != frames.Count - 1) keys.Add(frames[middle]);
            if (frames.Count > 1) keys.Add(frames[frames.Count - 1]);
            return keys;
        }

        private static void WriteMetrics(string path, LabRunResult result)
        {
            using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
            foreach (Metric metric in result.Metrics)
            {
                writer.Write("{\"metric\":");
                writer.Write(ReportWriter.Quote(metric.Key));
                writer.Write(",\"value\":");
                writer.Write(ReportWriter.Quote(metric.Value));
                writer.WriteLine("}");
            }
        }

        private static void WriteFrames(ScenarioEntry entry, string outDir)
        {
            if (entry.Result.Frames.Count == 0) return;
            string frameDir = Path.Combine(outDir, "frames", SafeName(entry.Scenario.Name));
            Directory.CreateDirectory(frameDir);
            for (int i = 0; i < entry.Result.Frames.Count; i++)
            {
                string name = "f" + i.ToString("D4", CultureInfo.InvariantCulture) + ".png";
                LabRenderer.Render(entry.Result.Frames[i], Path.Combine(frameDir, name));
                entry.Result.FramePaths.Add("frames/" + SafeName(entry.Scenario.Name) + "/" + name);
            }
        }

        public static string SafeName(string name)
        {
            var buffer = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                bool safe = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                    || c == '-' || c == '_';
                buffer.Append(safe ? c : '_');
            }
            return buffer.ToString();
        }

        private static string DefaultOutDir()
        {
            string root = FindWorktreeRoot();
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            string folder = stamp + "-p" + System.Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            return Path.Combine(root, "artifacts", "offline-world", "building-lab", "out", folder);
        }

        private static string FindWorktreeRoot()
        {
            DirectoryInfo directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "Assets"))
                    && Directory.Exists(Path.Combine(directory.FullName, "tools"))) return directory.FullName;
                directory = directory.Parent;
            }
            return Directory.GetCurrentDirectory();
        }
    }

    internal sealed class ScenarioEntry
    {
        public LabScenario Scenario;
        public LabRunResult Result;
        public string Error;

        public bool AsExpected
        {
            get
            {
                if (Error != null || Result == null) return false;
                return Scenario.ExpectFail ? !Result.Verdict : Result.Verdict;
            }
        }

        public string Line()
        {
            string tag = AsExpected ? "PASS" : "FAIL";
            if (Error != null)
                return tag + " " + Scenario.Name + " verdict=error passed=0 failed=0 error=" + Error;
            return tag + " " + Scenario.Name + " passed=" + Result.Passed + " failed=" + Result.Failed
                + " verdict=" + (Result.Verdict ? "pass" : "fail")
                + (Scenario.ExpectFail ? " expectFail=true" : "");
        }
    }

    internal sealed class Options
    {
        public string ScenarioFile;
        public string AllScenariosDir;
        public bool AllScenarios;
        public string OutDir;
        public bool NoFrames;

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                switch (arg)
                {
                    case "--scenario": options.ScenarioFile = Next(args, ref i); break;
                    case "--all-scenarios":
                        options.AllScenarios = true;
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                            options.AllScenariosDir = args[++i];
                        break;
                    case "--out": options.OutDir = Next(args, ref i); break;
                    case "--no-frames": options.NoFrames = true; break;
                    default: throw new BadInputException("unknown argument " + arg);
                }
            }
            if (options.ScenarioFile == null && !options.AllScenarios)
                throw new BadInputException("expected --scenario <file> or --all-scenarios [dir]");
            if (options.ScenarioFile != null && options.AllScenarios)
                throw new BadInputException("--scenario and --all-scenarios are mutually exclusive");
            return options;
        }

        public List<string> ResolveScenarioFiles()
        {
            var files = new List<string>();
            if (ScenarioFile != null) files.Add(ScenarioFile);
            if (!AllScenarios) return files;
            string dir = AllScenariosDir ?? Path.Combine(ProjectDirectory(), "scenarios");
            if (!Directory.Exists(dir)) throw new BadInputException("scenario directory not found: " + dir);
            files.AddRange(Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly));
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        private static string ProjectDirectory()
        {
            string root = AppContext.BaseDirectory;
            DirectoryInfo directory = new DirectoryInfo(root);
            while (directory != null && directory.Name != "building-lab") directory = directory.Parent;
            return directory?.FullName ?? root;
        }

        private static string Next(string[] args, ref int index)
        {
            if (index + 1 >= args.Length) throw new BadInputException(args[index] + " needs a value");
            return args[++index];
        }
    }

    internal sealed class BadInputException : Exception
    {
        public BadInputException(string message) : base(message)
        {
        }
    }
}
