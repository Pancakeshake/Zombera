// Program.cs — the jobs-lab CLI: run scenario files (with PNG frames) or the 12 x 500 bench.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Zombera.JobsLab.Bench;
using Zombera.JobsLab.Layout;
using Zombera.JobsLab.Render;
using Zombera.JobsLab.World;

namespace Zombera.JobsLab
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
                var options = Options.Parse(args);
                if (options.Layout)
                {
                    return JobsLayoutExporter.Write(options.Members, options.OutDir ?? DefaultLayoutPath());
                }

                if (options.Bench)
                {
                    LabBench.Run(options.OutDir ?? DefaultOutDir());
                    return ExitOk;
                }

                return RunScenarios(options);
            }
            catch (BadInputException exception)
            {
                Console.Error.WriteLine("bad input: " + exception.Message);
                return ExitBadInput;
            }
        }

        private static int RunScenarios(Options options)
        {
            var files = options.ResolveScenarioFiles();
            if (files.Count == 0)
            {
                throw new BadInputException("no scenario files found");
            }

            var outDir = options.OutDir ?? DefaultOutDir();
            Directory.CreateDirectory(outDir);
            var frameRoot = Path.Combine(outDir, "frames");
            var summaryRoot = Path.Combine(outDir, "scenarios");
            Directory.CreateDirectory(summaryRoot);

            var lines = new List<string>();
            var unexpected = 0;
            var passed = 0;
            for (var i = 0; i < files.Count; i++)
            {
                var scenario = ScenarioLoader.Load(files[i]);
                LabRun plain = null;
                if (scenario.RoundTrip != null)
                {
                    plain = LabSimulation.Execute(scenario, null);
                }

                var run = LabSimulation.Execute(scenario, plain);
                LabAssertions.EvaluateAll(scenario, run);
                if (!options.NoFrames)
                {
                    WriteFrames(run, scenario, frameRoot);
                }

                WriteSummary(run, scenario, summaryRoot);
                var expected = scenario.ExpectFail ? !IsClean(run) : IsClean(run);
                if (!expected)
                {
                    unexpected++;
                }

                if (IsClean(run))
                {
                    passed++;
                }

                lines.Add(Line(run, scenario, expected));
            }

            for (var i = 0; i < lines.Count; i++)
            {
                Console.WriteLine(lines[i]);
            }

            Console.WriteLine("SUITE scenarios=" + files.Count + " passed=" + passed + " failed=" +
                              (files.Count - passed) + " unexpected=" + unexpected);
            Console.WriteLine("OUT=" + Path.GetFullPath(outDir));
            return unexpected == 0 ? ExitOk : ExitUnexpected;
        }

        private static bool IsClean(LabRun run) => run.Failed == 0;

        private static string Line(LabRun run, ScenarioModel scenario, bool expected)
        {
            var verdict = IsClean(run) ? "PASS" : "FAIL";
            var text = new StringBuilder();
            text.Append(scenario.Name).Append(": ").Append(verdict).Append(" (")
                .Append(run.Passed).Append('/').Append(run.Passed + run.Failed).Append(')');
            if (scenario.ExpectFail)
            {
                text.Append(" expectFail");
            }

            text.Append(" t=").Append(run.DurationSeconds.ToString("0.0", CultureInfo.InvariantCulture)).Append("s");
            for (var i = 0; i < run.Assertions.Count; i++)
            {
                if (!run.Assertions[i].Pass)
                {
                    text.Append(" firstFail=").Append(run.Assertions[i].Kind).Append('[')
                        .Append(run.Assertions[i].Measured).Append(']');
                    break;
                }
            }

            if (!expected)
            {
                text.Append("  <-- UNEXPECTED");
            }

            return text.ToString();
        }

        private static void WriteFrames(LabRun run, ScenarioModel scenario, string frameRoot)
        {
            if (run.Frames.Count == 0)
            {
                return;
            }

            var directory = Path.Combine(frameRoot, SafeName(scenario.Name));
            Directory.CreateDirectory(directory);
            var start = run.Frames[0];
            var mid = run.Frames[run.Frames.Count / 2];
            var end = run.Frames[run.Frames.Count - 1];
            LabRenderer.Write(start, scenario, Path.Combine(directory, "f1-start.png"));
            LabRenderer.Write(mid, scenario, Path.Combine(directory, "f2-mid.png"));
            LabRenderer.Write(end, scenario, Path.Combine(directory, "f3-end.png"));
        }

        private static void WriteSummary(LabRun run, ScenarioModel scenario, string summaryRoot)
        {
            var text = new StringBuilder();
            text.AppendLine("{");
            text.AppendLine("  \"name\": \"" + scenario.Name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\",");
            text.AppendLine("  \"expectFail\": " + (scenario.ExpectFail ? "true" : "false") + ",");
            text.AppendLine("  \"verdict\": \"" + (IsClean(run) ? "pass" : "fail") + "\",");
            text.AppendLine("  \"passed\": " + run.Passed + ",");
            text.AppendLine("  \"failed\": " + run.Failed + ",");
            text.AppendLine("  \"seconds\": " + run.DurationSeconds.ToString("0.###", CultureInfo.InvariantCulture) + ",");
            text.AppendLine("  \"done\": " + run.Done.Count + ",");
            text.AppendLine("  \"frames\": [\"f1-start.png\", \"f2-mid.png\", \"f3-end.png\"],");
            text.AppendLine("  \"assertions\": [");
            for (var i = 0; i < run.Assertions.Count; i++)
            {
                var assertion = run.Assertions[i];
                text.Append("    {\"kind\": \"").Append(assertion.Kind).Append("\", \"pass\": ")
                    .Append(assertion.Pass ? "true" : "false").Append(", \"args\": \"")
                    .Append(assertion.Args.Replace("\"", "\\\"")).Append("\", \"measured\": \"")
                    .Append((assertion.Measured ?? "").Replace("\\", "\\\\").Replace("\"", "\\\""))
                    .Append("\"}");
                text.AppendLine(i == run.Assertions.Count - 1 ? "" : ",");
            }

            text.AppendLine("  ]");
            text.AppendLine("}");
            File.WriteAllText(Path.Combine(summaryRoot, SafeName(scenario.Name) + ".json"), text.ToString());
        }

        private static string SafeName(string name)
        {
            var buffer = new StringBuilder(name.Length);
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                var safe = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') ||
                           c == '-' || c == '_';
                buffer.Append(safe ? c : '_');
            }

            return buffer.ToString();
        }

        private static string DefaultOutDir()
        {
            var root = FindWorktreeRoot();
            return Path.Combine(root, "artifacts", "jobs", "p1");
        }

        private static string DefaultLayoutPath()
        {
            var root = FindWorktreeRoot();
            return Path.Combine(root, "artifacts", "jobs", "p3", "jobs_layout.json");
        }

        private static string FindWorktreeRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "Assets")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "tools")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            return Directory.GetCurrentDirectory();
        }

        private static string ProjectDirectory()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && directory.Name != "jobs-lab")
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? AppContext.BaseDirectory;
        }

        private sealed class Options
        {
            public string ScenarioFile;
            public bool AllScenarios;
            public string ScenarioDir;
            public string OutDir;
            public bool NoFrames;
            public bool Bench;
            public bool Layout;
            public int Members = 6;

            public static Options Parse(string[] args)
            {
                var options = new Options();
                for (var i = 0; i < args.Length; i++)
                {
                    switch (args[i])
                    {
                        case "--scenario":
                            options.ScenarioFile = Next(args, ref i);
                            break;
                        case "--all-scenarios":
                            options.AllScenarios = true;
                            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                            {
                                options.ScenarioDir = args[++i];
                            }

                            break;
                        case "--out":
                            options.OutDir = Next(args, ref i);
                            break;
                        case "--members":
                            if (!int.TryParse(Next(args, ref i), NumberStyles.Integer, CultureInfo.InvariantCulture,
                                    out var members))
                            {
                                throw new BadInputException("--members needs an integer");
                            }

                            options.Members = members;
                            break;
                        case "--no-frames":
                            options.NoFrames = true;
                            break;
                        case "bench":
                            options.Bench = true;
                            break;
                        case "layout":
                            options.Layout = true;
                            break;
                        default:
                            throw new BadInputException("unknown argument " + args[i]);
                    }
                }

                if (!options.Bench && !options.Layout && options.ScenarioFile == null && !options.AllScenarios)
                {
                    throw new BadInputException("expected layout, --scenario <file>, --all-scenarios [dir] or bench");
                }

                return options;
            }

            public List<string> ResolveScenarioFiles()
            {
                var files = new List<string>();
                if (ScenarioFile != null)
                {
                    files.Add(ScenarioFile);
                }

                if (!AllScenarios)
                {
                    return files;
                }

                var directory = ScenarioDir ?? Path.Combine(ProjectDirectory(), "scenarios");
                if (!Directory.Exists(directory))
                {
                    throw new BadInputException("scenario directory not found: " + directory);
                }

                files.AddRange(Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly));
                files.Sort(StringComparer.OrdinalIgnoreCase);
                return files;
            }

            private static string Next(string[] args, ref int index)
            {
                if (index + 1 >= args.Length)
                {
                    throw new BadInputException(args[index] + " needs a value");
                }

                return args[++index];
            }
        }
    }

    internal sealed class BadInputException : Exception
    {
        public BadInputException(string message) : base(message)
        {
        }
    }
}
