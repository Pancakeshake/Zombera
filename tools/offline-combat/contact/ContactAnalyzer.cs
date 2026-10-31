using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.ContactFrames
{
    public enum StrikeRule
    {
        HandFurthestForward,
        FootFurthestForward,
        RightHand,
        Head,
        LastStrikeAcrossLimbs
    }

    public sealed class ContactResult
    {
        public string Clip { get; set; }
        public string Style { get; set; }
        public double Length { get; set; }
        public string Effector { get; set; }
        public int ContactFrame { get; set; }
        public double ContactTime { get; set; }
        public double HitFraction { get; set; }

        public double? AuthoredHitTime { get; set; }

        public double? Delta
        {
            get { return AuthoredHitTime.HasValue ? ContactTime - AuthoredHitTime.Value : (double?)null; }
        }
    }

    /// <summary>
    /// Offline contact-frame rule. The strike is the frame of maximum forward displacement of the striking
    /// effector, measured relative to the hips along the frame-0 hips-forward axis, inside [0, 0.85 * length].
    /// </summary>
    public static class ContactAnalyzer
    {
        public const double ExitFraction = 0.85;
        public const double ComboPeakFloor = 0.80;
        private const double Epsilon = 1e-9;

        private static readonly string[] LimbPriority =
        {
            "RightHand", "LeftHand", "RightFoot", "LeftFoot"
        };

        public static ContactResult Analyze(ClipTrack track)
        {
            if (track == null) throw new ArgumentNullException(nameof(track));
            if (track.FrameCount == 0) throw new FormatException("clip '" + track.Clip + "' has no frames");
            if (track.Length <= 0) throw new FormatException("clip '" + track.Clip + "' has no positive length");

            int lastFrame = WindowEndFrame(track);
            var result = new ContactResult
            {
                Clip = track.Clip,
                Style = track.Style,
                Length = track.Length
            };

            switch (RuleFor(track.Style))
            {
                case StrikeRule.RightHand:
                    return MakeResult(result, track, "RightHand", lastFrame, false);
                case StrikeRule.Head:
                    return MakeResult(result, track, "Head", lastFrame, false);
                case StrikeRule.FootFurthestForward:
                    return Furthest(result, track, lastFrame, new[] { "LeftFoot", "RightFoot" });
                case StrikeRule.LastStrikeAcrossLimbs:
                    return LastStrike(result, track, lastFrame);
                default:
                    return Furthest(result, track, lastFrame, new[] { "LeftHand", "RightHand" });
            }
        }

        public static StrikeRule RuleFor(string style)
        {
            switch (style)
            {
                case "Knee":
                case "LowKick":
                    return StrikeRule.FootFurthestForward;
                case "SwordSlash":
                case "SwordLightB":
                case "SwordLightC":
                case "SwordLightD":
                case "SwordHeavyA":
                    return StrikeRule.RightHand;
                case "ZombieBite":
                    return StrikeRule.Head;
                case "Combo":
                    return StrikeRule.LastStrikeAcrossLimbs;
                default:
                    return StrikeRule.HandFurthestForward;
            }
        }

        /// <summary>Last frame whose sample time is inside the state window (the state exits at 0.85).</summary>
        internal static int WindowEndFrame(ClipTrack track)
        {
            double limit = (track.Length * ExitFraction) + 1e-6;
            int last = 0;
            for (int frame = 0; frame < track.FrameCount; frame++)
            {
                if (track.Times[frame] <= limit) last = frame;
            }
            return last;
        }

        /// <summary>
        /// Forward displacement relative to the hips, with the frame-0 relative projection removed so the
        /// series starts at zero. Only frames 0..lastFrame are filled.
        /// </summary>
        internal static double[] Displacement(ClipTrack track, string bone, int lastFrame)
        {
            Point3[] hips = track.RequireBone(ClipTrackBuilder.Hips);
            Point3[] target = track.RequireBone(bone);
            Point3 forward = track.HipsForward;
            double origin = (target[0] - hips[0]).Dot(forward);

            var values = new double[lastFrame + 1];
            for (int frame = 0; frame <= lastFrame; frame++)
            {
                values[frame] = (target[frame] - hips[frame]).Dot(forward) - origin;
            }
            return values;
        }

        /// <summary>First frame of the maximum for a single strike; for a combo, the last real local maximum >= 80%.</summary>
        internal static int ContactFrame(double[] displacement, bool lastStrike)
        {
            if (displacement == null || displacement.Length == 0)
            {
                throw new ArgumentException("displacement series is empty", nameof(displacement));
            }

            int maxFrame = ArgMax(displacement);
            double max = displacement[maxFrame];
            if (!lastStrike) return maxFrame;

            if (max <= Epsilon) return 0;

            double floor = max * ComboPeakFloor;
            int chosen = -1;
            for (int frame = 1; frame < displacement.Length - 1; frame++)
            {
                if (displacement[frame] + Epsilon < floor) continue;
                bool risingEdge = displacement[frame] >= displacement[frame - 1] - Epsilon;
                bool fallingEdge = displacement[frame] >= displacement[frame + 1] - Epsilon;
                bool strict = displacement[frame] > displacement[frame - 1] + Epsilon ||
                              displacement[frame] > displacement[frame + 1] + Epsilon;
                if (risingEdge && fallingEdge && strict) chosen = frame;
            }
            return chosen >= 0 ? chosen : maxFrame;
        }

        internal static int ArgMax(double[] values)
        {
            int best = 0;
            for (int frame = 1; frame < values.Length; frame++)
            {
                if (values[frame] > values[best]) best = frame;
            }
            return best;
        }

        private static ContactResult Furthest(ContactResult result, ClipTrack track, int lastFrame, string[] bones)
        {
            string bestBone = bones[0];
            int bestFrame = -1;
            double bestPeak = double.NegativeInfinity;
            foreach (var bone in bones)
            {
                double[] values = Displacement(track, bone, lastFrame);
                int frame = ArgMax(values);
                double peak = values[frame];
                if (bestFrame < 0 || peak > bestPeak)
                {
                    bestBone = bone;
                    bestFrame = frame;
                    bestPeak = peak;
                }
            }
            return MakeResult(result, track, bestBone, lastFrame, false);
        }

        private static ContactResult LastStrike(ContactResult result, ClipTrack track, int lastFrame)
        {
            // Combo: the hands and feet form one envelope. "The last local maximum >= 80% of the global
            // maximum" is evaluated on that envelope, so a late strike that is weak against the strongest
            // strike in the clip is not promoted just because it is that limb's own best frame.
            var envelope = new double[lastFrame + 1];
            var owners = new string[lastFrame + 1];
            foreach (var bone in LimbPriority)
            {
                double[] values = Displacement(track, bone, lastFrame);
                for (int frame = 0; frame <= lastFrame; frame++)
                {
                    if (owners[frame] == null || values[frame] > envelope[frame])
                    {
                        envelope[frame] = values[frame];
                        owners[frame] = bone;
                    }
                }
            }

            int contactFrame = ContactFrame(envelope, true);
            result.Effector = owners[contactFrame] ?? LimbPriority[0];
            SetTime(result, track, contactFrame);
            return result;
        }

        private static ContactResult MakeResult(ContactResult result, ClipTrack track, string bone, int lastFrame,
            bool lastStrike)
        {
            double[] values = Displacement(track, bone, lastFrame);
            int frame = ContactFrame(values, lastStrike);
            result.Effector = bone;
            SetTime(result, track, frame);
            return result;
        }

        private static void SetTime(ContactResult result, ClipTrack track, int frame)
        {
            result.ContactFrame = frame;
            result.ContactTime = frame < track.Times.Length ? track.Times[frame] : frame / 30.0;
            result.HitFraction = result.Length > 1e-9 ? result.ContactTime / result.Length : 0.0;
        }

        public static string FormatTable(IEnumerable<ContactResult> results)
        {
            var builder = new System.Text.StringBuilder();
            builder.AppendLine("Style        Clip                          Len    Effector    Frame  Contact  HitFrac  Authored  Delta");
            builder.AppendLine("------------ ----------------------------- ------ ----------- ------ -------- -------- --------- -------");
            foreach (var row in results)
            {
                string authored = row.AuthoredHitTime.HasValue
                    ? row.AuthoredHitTime.Value.ToString("0.000", CultureInfo.InvariantCulture)
                    : "-";
                string delta = row.Delta.HasValue
                    ? row.Delta.Value.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture)
                    : "-";
                builder.AppendFormat(CultureInfo.InvariantCulture,
                    "{0,-12} {1,-29} {2,6:0.000} {3,-11} {4,6} {5,8:0.000} {6,8:0.000} {7,9} {8,7}",
                    row.Style, row.Clip, row.Length, row.Effector, row.ContactFrame, row.ContactTime,
                    row.HitFraction, authored, delta);
                builder.AppendLine();
            }
            return builder.ToString();
        }
    }
}
