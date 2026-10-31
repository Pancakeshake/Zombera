using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Zombera.ContactFrames
{
    /// <summary>One row of <c>samples.csv</c>: a bone's world position at one sampled frame.</summary>
    public sealed class SampleRow
    {
        public string Clip;
        public string Style;
        public int Frame;
        public double Time;
        public string Bone;
        public double X;
        public double Y;
        public double Z;
    }

    /// <summary>
    /// Reads and writes the fixed <c>clip,style,frame,time,bone,x,y,z</c> format produced by
    /// <c>MeasureContactFrames</c>. Deliberately strict: a malformed row is a data error, not a row to skip.
    /// </summary>
    public static class SamplesCsv
    {
        public const string Header = "clip,style,frame,time,bone,x,y,z";
        private const int ColumnCount = 8;

        public static List<SampleRow> ReadFile(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (!File.Exists(path)) throw new FileNotFoundException("samples.csv not found", path);
            return ReadLines(File.ReadLines(path));
        }

        public static List<SampleRow> ReadLines(IEnumerable<string> lines)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            var rows = new List<SampleRow>();
            int lineNumber = 0;
            foreach (var raw in lines)
            {
                lineNumber++;
                string line = raw == null ? string.Empty : raw.Trim();
                if (line.Length == 0) continue;
                if (lineNumber == 1 && line.StartsWith("clip,", StringComparison.Ordinal)) continue;
                rows.Add(Parse(line, lineNumber));
            }
            if (rows.Count == 0) throw new FormatException("samples.csv has no data rows");
            return rows;
        }

        private static SampleRow Parse(string line, int lineNumber)
        {
            string[] parts = line.Split(',');
            if (parts.Length != ColumnCount)
            {
                throw new FormatException("samples.csv line " + lineNumber + ": expected " + ColumnCount +
                                          " columns, found " + parts.Length);
            }

            int frame;
            double time;
            double x;
            double y;
            double z;
            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out frame))
            {
                throw new FormatException("samples.csv line " + lineNumber + ": frame is not an integer");
            }
            if (!TryDouble(parts[3], out time) || !TryDouble(parts[5], out x) ||
                !TryDouble(parts[6], out y) || !TryDouble(parts[7], out z))
            {
                throw new FormatException("samples.csv line " + lineNumber + ": a numeric column is not a number");
            }
            if (parts[0].Length == 0) throw new FormatException("samples.csv line " + lineNumber + ": clip is empty");
            if (parts[1].Length == 0) throw new FormatException("samples.csv line " + lineNumber + ": style is empty");
            if (parts[4].Length == 0) throw new FormatException("samples.csv line " + lineNumber + ": bone is empty");

            return new SampleRow
            {
                Clip = parts[0],
                Style = parts[1],
                Frame = frame,
                Time = time,
                Bone = parts[4],
                X = x,
                Y = y,
                Z = z
            };
        }

        private static bool TryDouble(string text, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        public static void WriteFile(string path, IEnumerable<SampleRow> rows)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (rows == null) throw new ArgumentNullException(nameof(rows));

            var builder = new StringBuilder();
            builder.AppendLine(Header);
            foreach (var row in rows)
            {
                builder.Append(row.Clip).Append(',')
                    .Append(row.Style).Append(',')
                    .Append(row.Frame.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(Format(row.Time)).Append(',')
                    .Append(row.Bone).Append(',')
                    .Append(Format(row.X)).Append(',')
                    .Append(Format(row.Y)).Append(',')
                    .Append(Format(row.Z)).AppendLine();
            }
            File.WriteAllText(path, builder.ToString());
        }

        public static string Format(double value)
        {
            return value.ToString("0.######", CultureInfo.InvariantCulture);
        }
    }
}
