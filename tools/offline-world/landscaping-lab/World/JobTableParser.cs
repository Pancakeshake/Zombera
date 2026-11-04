// Reads artifacts/landscaping/job-time-table.md into rows the estimator can replay.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Zombera.Landscaping;

namespace Zombera.LandscapingLab.World
{
    internal sealed class JobTableRow
    {
        public string Job;
        public string Dimensions;
        public string CrewText;
        public float CutM3;
        public float FillM3;
        public float ExpectedWallGameHours;
        public float ExpectedWorkGameMinutes;
        public LandscapeOp Op;
        public float StoneFraction;
        public bool Rain;
        public int Count;
        public int Level;
        public bool Steel;
        public bool Hands;
    }

    internal static class JobTableParser
    {
        public static List<JobTableRow> Parse(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("job-time table missing", path);
            var rows = new List<JobTableRow>();
            foreach (string line in File.ReadAllLines(path))
            {
                if (!line.StartsWith("|", StringComparison.Ordinal)) continue;
                string[] cols = line.Split('|');
                if (cols.Length < 8) continue;
                string job = Clean(cols[1]);
                if (job.Length == 0 || job.StartsWith("---", StringComparison.Ordinal) ||
                    job.Equals("job", StringComparison.OrdinalIgnoreCase)) continue;
                string volume = Clean(cols[3]);
                string crew = Clean(cols[4]);
                if (!float.TryParse(Clean(cols[5]), NumberStyles.Float, CultureInfo.InvariantCulture, out float work))
                    continue;
                if (!TryParseVolume(volume, work, out float cut, out float fill)) continue;
                if (!CityLayout.TryParseRoadside(crew, out int count, out float level)) continue;
                if (!float.TryParse(Clean(cols[6]), NumberStyles.Float, CultureInfo.InvariantCulture, out float wall))
                    continue;
                var row = new JobTableRow
                {
                    Job = job,
                    Dimensions = Clean(cols[2]),
                    CrewText = crew,
                    CutM3 = cut,
                    FillM3 = fill,
                    ExpectedWallGameHours = wall,
                    ExpectedWorkGameMinutes = work,
                    Count = count,
                    Level = (int)level,
                    Op = OpOf(job),
                    StoneFraction = crew.IndexOf("pickaxe", StringComparison.OrdinalIgnoreCase) >= 0 ? 1f : 0f,
                    Rain = job.IndexOf("storm", StringComparison.OrdinalIgnoreCase) >= 0,
                    Steel = crew.IndexOf("steel", StringComparison.OrdinalIgnoreCase) >= 0,
                    Hands = crew.IndexOf("hands", StringComparison.OrdinalIgnoreCase) >= 0,
                };
                rows.Add(row);
            }

            if (rows.Count == 0) throw new InvalidDataException("job-time table has no rows");
            return rows;
        }

        public static CrewMember[] Crew(JobTableRow row, out float rain)
        {
            int tier = row.Hands ? -1 : (row.Steel ? 2 : 1);
            float tool = WorkRates.ToolMultiplier(tier);
            float eased = Eased(row.Level);
            var crew = new CrewMember[row.Count];
            for (int i = 0; i < crew.Length; i++) crew[i] = new CrewMember(eased, tool);
            rain = row.Rain ? 1f : 0f;
            return crew;
        }

        public static float Eased(int level)
        {
            if (level <= 1) return 0f;
            if (level >= 100) return 1f;
            double normalized = (level - 1) / 99.0;
            return (float)(1.0 - Math.Pow(1.0 - normalized, 1.5849625));
        }

        private static LandscapeOp OpOf(string job)
        {
            if (job.StartsWith("Pad", StringComparison.OrdinalIgnoreCase)) return LandscapeOp.Flatten;
            if (job.StartsWith("Berm", StringComparison.OrdinalIgnoreCase)) return LandscapeOp.Raise;
            if (job.StartsWith("Smooth", StringComparison.OrdinalIgnoreCase)) return LandscapeOp.Smooth;
            return LandscapeOp.Lower;
        }

        private static bool TryParseVolume(string text, float workGameMinutes, out float cut, out float fill)
        {
            cut = 0f;
            fill = 0f;
            string cleaned = text.Replace("*", string.Empty);
            int slash = cleaned.IndexOf('/');
            if (slash >= 0)
            {
                return float.TryParse(cleaned.Substring(0, slash).Trim(), NumberStyles.Float,
                                      CultureInfo.InvariantCulture, out cut) &&
                       float.TryParse(cleaned.Substring(slash + 1).Trim(), NumberStyles.Float,
                                      CultureInfo.InvariantCulture, out fill);
            }

            // "47.1 moved" is the rounded display volume; smooth work is 10 min per m3, so the
            // work column carries the unrounded 47.12 m3 the row was computed from.
            int space = cleaned.IndexOf(' ');
            string number = space >= 0 ? cleaned.Substring(0, space) : cleaned;
            if (!float.TryParse(number.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out cut))
                return false;
            if (cleaned.IndexOf("moved", StringComparison.OrdinalIgnoreCase) >= 0)
                cut = workGameMinutes / 10f;
            return true;
        }

        private static string Clean(string text)
        {
            return text.Replace("¹", string.Empty).Replace("**", string.Empty).Trim();
        }
    }
}
