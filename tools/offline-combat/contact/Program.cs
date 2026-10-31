using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Zombera.ContactFrames
{
    /// <summary>
    /// Offline analysis entry point. Reads the sampler output, applies <see cref="ContactAnalyzer"/>, writes
    /// <c>contact-frames.csv</c> beside the samples and prints the comparison table.
    /// </summary>
    public static class Program
    {
        public const string SamplesRelativePath = "artifacts/offline-combat/contact/samples.csv";
        public const string ContactRelativePath = "artifacts/offline-combat/contact/contact-frames.csv";

        public static int Main(string[] args)
        {
            try
            {
                string samplesPath = ResolveSamplesPath(args);
                if (!File.Exists(samplesPath))
                {
                    Console.Error.WriteLine("samples.csv absent: " + samplesPath);
                    return 2;
                }

                List<SampleRow> rows = SamplesCsv.ReadFile(samplesPath);
                List<ClipTrack> tracks = ClipTrackBuilder.Build(rows);
                var results = new List<ContactResult>(tracks.Count);
                foreach (var track in tracks)
                {
                    ContactResult result = ContactAnalyzer.Analyze(track);
                    double authored;
                    if (AuthoredHitTimes.TryGet(result.Style, out authored)) result.AuthoredHitTime = authored;
                    results.Add(result);
                }

                string outputPath = Path.Combine(Path.GetDirectoryName(samplesPath) ?? ".", "contact-frames.csv");
                WriteContactCsv(outputPath, results);

                Console.WriteLine("Contact frames - window [0, 0.85*length], relative to hips, along frame-0 hips.forward.");
                Console.WriteLine("authoredHitTime = last attackReactionTimelines hitTimeSeconds for the style (Player.prefab:1203-1227).");
                Console.WriteLine();
                Console.Write(ContactAnalyzer.FormatTable(results));
                Console.WriteLine();
                Console.WriteLine("Clips: " + results.Count + "   rows: " + rows.Count);
                Console.WriteLine("Wrote " + outputPath);
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("Contact analysis failed: " + exception.Message);
                return 1;
            }
        }

        internal static string ResolveSamplesPath(string[] args)
        {
            if (args != null && args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
            {
                return Path.GetFullPath(args[0]);
            }

            string fromEnvironment = Environment.GetEnvironmentVariable("CONTACT_SAMPLES");
            if (!string.IsNullOrWhiteSpace(fromEnvironment)) return Path.GetFullPath(fromEnvironment);

            string repoRoot = FindRepoRoot(AppContext.BaseDirectory);
            return Path.GetFullPath(Path.Combine(repoRoot, SamplesRelativePath));
        }

        internal static string FindRepoRoot(string startDirectory)
        {
            var directory = new DirectoryInfo(startDirectory);
            while (directory != null)
            {
                bool hasAssets = Directory.Exists(Path.Combine(directory.FullName, "Assets"));
                bool hasProjectSettings = Directory.Exists(Path.Combine(directory.FullName, "ProjectSettings"));
                if (hasAssets && hasProjectSettings) return directory.FullName;
                directory = directory.Parent;
            }
            throw new DirectoryNotFoundException("Could not find the Zombera repo root (Assets + ProjectSettings) above " +
                                                 startDirectory);
        }

        internal static void WriteContactCsv(string path, IEnumerable<ContactResult> results)
        {
            var builder = new StringBuilder();
            builder.AppendLine("style,clip,length,effector,contactFrame,contactTime,hitFraction,authoredHitTime");
            foreach (var row in results)
            {
                builder.Append(row.Style).Append(',')
                    .Append(row.Clip).Append(',')
                    .Append(SamplesCsv.Format(row.Length)).Append(',')
                    .Append(row.Effector).Append(',')
                    .Append(row.ContactFrame.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(SamplesCsv.Format(row.ContactTime)).Append(',')
                    .Append(SamplesCsv.Format(row.HitFraction)).Append(',')
                    .Append(row.AuthoredHitTime.HasValue ? SamplesCsv.Format(row.AuthoredHitTime.Value) : string.Empty)
                    .AppendLine();
            }
            File.WriteAllText(path, builder.ToString());
        }
    }
}
