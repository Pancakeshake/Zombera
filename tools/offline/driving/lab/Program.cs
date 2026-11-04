// Offline driving lab entry point: runs every course, then writes summary.json, summary.md and SVGs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Zombera.Driving;

namespace Zombera.DrivingLab
{
    internal static class Program
    {
        private static readonly string[] CourseOrder = { "drag", "brake", "circle", "figure8", "handbrake" };

        private static readonly string[] LevelLabels = { "Level 1", "Level 50", "Level 100" };

        private static readonly string[] LevelColors = { "#d62728", "#ff7f0e", "#2ca02c" };

        private static void Main(string[] args)
        {
            var outputDirectory = ResolveOutputDirectory(args);
            Directory.CreateDirectory(outputDirectory);
            var data = RunAll();

            WriteSummaryJson(Path.Combine(outputDirectory, "summary.json"), data);
            WriteSummaryMarkdown(Path.Combine(outputDirectory, "summary.md"), data);
            WriteSvgFiles(outputDirectory, data);

            Console.WriteLine("Driving lab: " + data.Runs.Count + " course runs, " + data.XpRuns.Count + " XP runs.");
            Console.WriteLine("Output: " + outputDirectory);
        }

        private static LabData RunAll()
        {
            var data = new LabData();
            var presets = LabConfig.Presets();
            foreach (var preset in presets)
            {
                foreach (var level in LabConfig.Levels)
                {
                    data.Runs.Add(Courses.Drag(preset, level));
                    data.Runs.Add(Courses.Brake(preset, level));
                    data.Runs.Add(Courses.Circle(preset, level));
                    data.Runs.Add(Courses.Figure8(preset, level));
                    data.Runs.Add(Courses.Handbrake(preset, level));
                    data.XpRuns.Add(Courses.Xp(preset, level));
                }
            }

            return data;
        }

        private static void WriteSummaryJson(string path, LabData data)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
            File.WriteAllText(path, JsonSerializer.Serialize(data, options));
        }

        private static void WriteSummaryMarkdown(string path, LabData data)
        {
            var builder = new StringBuilder();
            builder.AppendLine("# Driving lab summary");
            builder.AppendLine();
            builder.AppendLine("FixedStep 0.02 s (50 Hz). Each row is one preset at one Driving skill level.");
            builder.AppendLine("A '-' means the value was never reached inside the 60 s window.");
            foreach (var course in CourseOrder)
            {
                var runs = SelectRuns(data, course);
                if (runs.Count == 0)
                {
                    continue;
                }

                builder.AppendLine();
                builder.AppendLine("## " + CourseTitle(course));
                builder.AppendLine();
                builder.AppendLine("| Preset | Level | " + Label(runs[0].PrimaryLabel) + " | "
                    + Label(runs[0].SecondaryLabel) + " |");
                builder.AppendLine("|---|---:|---:|---:|");
                foreach (var run in runs)
                {
                    var primary = run.PrimaryAvailable ? Fmt(run.Primary) : "-";
                    builder.AppendLine("| " + Cap(run.Preset) + " | " + run.Level + " | " + primary
                        + " | " + Fmt(run.Secondary) + " |");
                }
            }

            builder.AppendLine();
            builder.AppendLine("## XP (0.65 x effective top speed)");
            builder.AppendLine();
            builder.AppendLine("| Preset | Level | km to L10 | km to L25 | km to L50 | km to L100 |");
            builder.AppendLine("|---|---:|---:|---:|---:|---:|");
            foreach (var run in data.XpRuns)
            {
                builder.AppendLine("| " + Cap(run.Preset) + " | " + run.Level + " | "
                    + Fmt(run.KmTo10) + " | " + Fmt(run.KmTo25) + " | "
                    + Fmt(run.KmTo50) + " | " + Fmt(run.KmTo100) + " |");
            }

            File.WriteAllText(path, builder.ToString());
        }

        private static void WriteSvgFiles(string directory, LabData data)
        {
            var presets = LabConfig.Presets();
            foreach (var course in CourseOrder)
            {
                foreach (var preset in presets)
                {
                    var series = new List<SvgSeries>();
                    for (var i = 0; i < LabConfig.Levels.Length; i++)
                    {
                        var run = FindRun(data, course, preset.Name, LabConfig.Levels[i]);
                        series.Add(new SvgSeries(LevelLabels[i], LevelColors[i], run.Trace));
                    }

                    var axes = AxisFor(course);
                    SvgWriter.Write(
                        Path.Combine(directory, course + "-" + preset.Name + ".svg"),
                        CourseTitle(course) + " — " + Cap(preset.Name),
                        axes.X,
                        axes.Y,
                        series,
                        axes.Equal);
                }
            }

            foreach (var preset in presets)
            {
                var series = new List<SvgSeries>();
                for (var i = 0; i < LabConfig.Levels.Length; i++)
                {
                    var run = FindXpRun(data, preset.Name, LabConfig.Levels[i]);
                    series.Add(new SvgSeries(LevelLabels[i], LevelColors[i], run.Trace));
                }

                SvgWriter.Write(
                    Path.Combine(directory, "xp-" + preset.Name + ".svg"),
                    "XP — " + Cap(preset.Name),
                    "distance (km)",
                    "cumulative XP",
                    series,
                    false);
            }
        }

        private static List<CourseRun> SelectRuns(LabData data, string course)
        {
            var result = new List<CourseRun>();
            foreach (var run in data.Runs)
            {
                if (run.Course == course)
                {
                    result.Add(run);
                }
            }

            return result;
        }

        private static CourseRun FindRun(LabData data, string course, string preset, int level)
        {
            foreach (var run in data.Runs)
            {
                if (run.Course == course && run.Preset == preset && run.Level == level)
                {
                    return run;
                }
            }

            throw new InvalidOperationException("Missing run " + course + "/" + preset + "/" + level);
        }

        private static XpRun FindXpRun(LabData data, string preset, int level)
        {
            foreach (var run in data.XpRuns)
            {
                if (run.Preset == preset && run.Level == level)
                {
                    return run;
                }
            }

            throw new InvalidOperationException("Missing XP run " + preset + "/" + level);
        }

        private static (string X, string Y, bool Equal) AxisFor(string course)
        {
            switch (course)
            {
                case "drag":
                    return ("time (s)", "speed (m/s)", false);
                case "brake":
                    return ("distance (m)", "speed (m/s)", false);
                default:
                    return ("X (m)", "Z (m)", true);
            }
        }

        private static string CourseTitle(string course)
        {
            switch (course)
            {
                case "drag": return "Drag";
                case "brake": return "Brake";
                case "circle": return "Circle";
                case "figure8": return "Figure-8";
                case "handbrake": return "Handbrake";
                default: return course;
            }
        }

        private static string Cap(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            return char.ToUpperInvariant(value[0]) + value.Substring(1);
        }

        private static string Fmt(double value)
        {
            if (value < 0.0)
            {
                return "-";
            }

            if (value == 0.0)
            {
                return "0";
            }

            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string Label(string value)
        {
            return value.Replace("|", "\\|");
        }

        private static string ResolveOutputDirectory(string[] args)
        {
            if (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
            {
                return Path.GetFullPath(args[0]);
            }

            return Path.Combine(FindRepoRoot(), "artifacts", "agent-bridge", "vehicle-driving", "lab");
        }

        private static string FindRepoRoot()
        {
            var starts = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
            foreach (var start in starts)
            {
                var directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    if (Directory.Exists(Path.Combine(directory.FullName, "Assets"))
                        && Directory.Exists(Path.Combine(directory.FullName, "tools")))
                    {
                        return directory.FullName;
                    }

                    directory = directory.Parent;
                }
            }

            return Directory.GetCurrentDirectory();
        }
    }
}
