using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.ContactFrames
{
    /// <summary>Double-precision 3D point. The CSV is float-derived; the analysis keeps doubles for stable ties.</summary>
    public readonly struct Point3
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;

        public Point3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Point3 operator -(Point3 a, Point3 b)
        {
            return new Point3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        public static Point3 operator +(Point3 a, Point3 b)
        {
            return new Point3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

        public static Point3 operator *(Point3 a, double scale)
        {
            return new Point3(a.X * scale, a.Y * scale, a.Z * scale);
        }

        public double Dot(Point3 other)
        {
            return (X * other.X) + (Y * other.Y) + (Z * other.Z);
        }

        public double Magnitude
        {
            get { return Math.Sqrt((X * X) + (Y * Y) + (Z * Z)); }
        }

        public Point3 Normalized()
        {
            double magnitude = Magnitude;
            if (magnitude < 1e-9) return new Point3(0, 0, 1);
            return new Point3(X / magnitude, Y / magnitude, Z / magnitude);
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "({0:0.###},{1:0.###},{2:0.###})", X, Y, Z);
        }
    }

    /// <summary>All samples for one clip: a dense frame grid plus the frame-0 hips-forward axis.</summary>
    public sealed class ClipTrack
    {
        public string Clip { get; set; }
        public string Style { get; set; }
        public double Length { get; set; }
        public double[] Times { get; set; }
        public Point3 HipsForward { get; set; } = new Point3(0, 0, 1);
        public Dictionary<string, Point3[]> Positions { get; } =
            new Dictionary<string, Point3[]>(StringComparer.Ordinal);

        public int FrameCount
        {
            get { return Times == null ? 0 : Times.Length; }
        }

        public Point3[] RequireBone(string bone)
        {
            Point3[] frames;
            if (!Positions.TryGetValue(bone, out frames) || frames == null)
            {
                throw new FormatException("clip '" + Clip + "' has no samples for bone '" + bone + "'");
            }
            return frames;
        }
    }

    /// <summary>Groups parsed CSV rows into per-clip tracks and validates that every bone is densely sampled.</summary>
    public static class ClipTrackBuilder
    {
        public const string Hips = "Hips";
        public const string HipsForwardBone = "HipsForward";
        private const string KeySeparator = "\u0001";

        public static List<ClipTrack> Build(IEnumerable<SampleRow> rows)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));

            var order = new List<string>();
            var groups = new Dictionary<string, List<SampleRow>>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                string key = row.Clip + KeySeparator + row.Style;
                List<SampleRow> group;
                if (!groups.TryGetValue(key, out group))
                {
                    group = new List<SampleRow>();
                    groups.Add(key, group);
                    order.Add(key);
                }
                group.Add(row);
            }

            var tracks = new List<ClipTrack>(order.Count);
            foreach (var key in order) tracks.Add(BuildOne(groups[key]));
            return tracks;
        }

        private static ClipTrack BuildOne(List<SampleRow> rows)
        {
            SampleRow first = rows[0];
            int lastFrame = 0;
            double length = 0;
            foreach (var row in rows)
            {
                if (row.Frame < 0)
                {
                    throw new FormatException("clip '" + first.Clip + "': negative frame " + row.Frame);
                }
                if (row.Frame > lastFrame) lastFrame = row.Frame;
                if (row.Time > length) length = row.Time;
            }

            var track = new ClipTrack
            {
                Clip = first.Clip,
                Style = first.Style,
                // The sampler emits f/30 for f = 0..round(length*30), so the last time is the clip length to
                // within 1/60 s. That is the denominator used for hitFraction.
                Length = length,
                Times = new double[lastFrame + 1]
            };

            var covered = new Dictionary<string, bool[]>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                track.Times[row.Frame] = row.Time;
                if (string.Equals(row.Bone, HipsForwardBone, StringComparison.Ordinal))
                {
                    if (row.Frame == 0)
                    {
                        track.HipsForward = new Point3(row.X, row.Y, row.Z).Normalized();
                    }
                    continue;
                }

                Point3[] frames;
                bool[] seen;
                if (!track.Positions.TryGetValue(row.Bone, out frames))
                {
                    frames = new Point3[lastFrame + 1];
                    seen = new bool[lastFrame + 1];
                    track.Positions.Add(row.Bone, frames);
                    covered.Add(row.Bone, seen);
                }
                else
                {
                    seen = covered[row.Bone];
                }

                frames[row.Frame] = new Point3(row.X, row.Y, row.Z);
                seen[row.Frame] = true;
            }

            if (!track.Positions.ContainsKey(Hips))
            {
                throw new FormatException("clip '" + first.Clip + "' has no Hips samples");
            }

            foreach (var pair in covered)
            {
                for (int frame = 0; frame <= lastFrame; frame++)
                {
                    if (!pair.Value[frame])
                    {
                        throw new FormatException("clip '" + first.Clip + "': bone '" + pair.Key +
                                                  "' is missing frame " + frame);
                    }
                }
            }

            return track;
        }
    }
}
