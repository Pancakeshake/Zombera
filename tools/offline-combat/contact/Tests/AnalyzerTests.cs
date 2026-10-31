using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Zombera.ContactFrames.Tests
{
    [TestFixture]
    public sealed class AnalyzerTests
    {
        private const double Fps = 30.0;

        [Test]
        public void SinglePeak_PicksPeakFrameAndHalfFraction()
        {
            ClipTrack track = Synthetic.Build("Jab", 1.0, new Dictionary<string, double[]>
            {
                { "RightHand", Synthetic.Gaussian(31, 15, 1.0, 3.0) }
            });

            ContactResult result = ContactAnalyzer.Analyze(track);

            Assert.That(result.Effector, Is.EqualTo("RightHand"));
            Assert.That(result.ContactFrame, Is.EqualTo(15));
            Assert.That(result.HitFraction, Is.EqualTo(0.5).Within(1e-6));
        }

        [Test]
        public void Plateau_PicksFirstFrameOfPlateau()
        {
            double[] profile = Synthetic.Plateau(31, 12, 16, 0.2, 1.0);
            ClipTrack track = Synthetic.Build("Jab", 1.0, new Dictionary<string, double[]>
            {
                { "RightHand", profile }
            });

            ContactResult result = ContactAnalyzer.Analyze(track);

            Assert.That(result.ContactFrame, Is.EqualTo(12));
        }

        [Test]
        public void ComboDoublePeak_PicksLastPeakAtLeastEightyPercent()
        {
            double[] profile = Synthetic.Sum(Synthetic.Gaussian(61, 20, 1.0, 2.0),
                                             Synthetic.Gaussian(61, 45, 0.85, 2.0));
            ClipTrack track = Synthetic.Build("Combo", 2.0, new Dictionary<string, double[]>
            {
                { "RightHand", profile }
            });

            ContactResult result = ContactAnalyzer.Analyze(track);

            Assert.That(result.Effector, Is.EqualTo("RightHand"));
            Assert.That(result.ContactFrame, Is.EqualTo(45));
        }

        [Test]
        public void ComboPeakBelowEightyPercent_IsIgnored()
        {
            double[] profile = Synthetic.Sum(Synthetic.Gaussian(61, 20, 1.0, 2.0),
                                             Synthetic.Gaussian(61, 45, 0.70, 2.0));
            ClipTrack track = Synthetic.Build("Combo", 2.0, new Dictionary<string, double[]>
            {
                { "RightHand", profile }
            });

            ContactResult result = ContactAnalyzer.Analyze(track);

            Assert.That(result.ContactFrame, Is.EqualTo(20));
        }

        [Test]
        public void ComboLateWeakOtherLimb_IsIgnoredAgainstTheGlobalMaximum()
        {
            ClipTrack track = Synthetic.Build("Combo", 2.0, new Dictionary<string, double[]>
            {
                { "RightHand", Synthetic.Gaussian(61, 20, 1.0, 2.0) },
                { "LeftFoot", Synthetic.Gaussian(61, 45, 0.70, 2.0) }
            });

            ContactResult result = ContactAnalyzer.Analyze(track);

            Assert.That(result.Effector, Is.EqualTo("RightHand"));
            Assert.That(result.ContactFrame, Is.EqualTo(20));
        }

        [Test]
        public void EffectorChoice_FurtherHandWins()
        {
            ClipTrack right = Synthetic.Build("Jab", 1.0, new Dictionary<string, double[]>
            {
                { "LeftHand", Synthetic.Gaussian(31, 12, 0.4, 2.0) },
                { "RightHand", Synthetic.Gaussian(31, 15, 1.0, 2.0) }
            });
            ClipTrack left = Synthetic.Build("Jab", 1.0, new Dictionary<string, double[]>
            {
                { "LeftHand", Synthetic.Gaussian(31, 15, 1.0, 2.0) },
                { "RightHand", Synthetic.Gaussian(31, 12, 0.4, 2.0) }
            });

            Assert.That(ContactAnalyzer.Analyze(right).Effector, Is.EqualTo("RightHand"));
            Assert.That(ContactAnalyzer.Analyze(left).Effector, Is.EqualTo("LeftHand"));
        }

        [Test]
        public void Knee_UsesTheFurtherFoot()
        {
            ClipTrack track = Synthetic.Build("Knee", 1.0, new Dictionary<string, double[]>
            {
                { "LeftFoot", Synthetic.Gaussian(31, 16, 1.0, 2.0) },
                { "RightFoot", Synthetic.Gaussian(31, 10, 0.3, 2.0) }
            });

            ContactResult result = ContactAnalyzer.Analyze(track);

            Assert.That(result.Effector, Is.EqualTo("LeftFoot"));
            Assert.That(result.ContactFrame, Is.EqualTo(16));
        }

        [Test]
        public void Sword_UsesRightHandEvenWhenLeftHandTravelsFurther()
        {
            ClipTrack track = Synthetic.Build("SwordSlash", 1.0, new Dictionary<string, double[]>
            {
                { "LeftHand", Synthetic.Gaussian(31, 10, 2.0, 2.0) },
                { "RightHand", Synthetic.Gaussian(31, 14, 0.5, 2.0) }
            });

            ContactResult result = ContactAnalyzer.Analyze(track);

            Assert.That(result.Effector, Is.EqualTo("RightHand"));
            Assert.That(result.ContactFrame, Is.EqualTo(14));
        }

        [Test]
        public void ZombieBite_UsesHead()
        {
            ClipTrack track = Synthetic.Build("ZombieBite", 1.5, new Dictionary<string, double[]>
            {
                { "Head", Synthetic.Gaussian(46, 20, 1.0, 3.0) },
                { "RightHand", Synthetic.Gaussian(46, 30, 4.0, 2.0) }
            });

            ContactResult result = ContactAnalyzer.Analyze(track);

            Assert.That(result.Effector, Is.EqualTo("Head"));
            Assert.That(result.ContactFrame, Is.EqualTo(20));
        }

        [Test]
        public void PeakAfterExitFraction_IsIgnored()
        {
            ClipTrack track = Synthetic.Build("Jab", 1.0, new Dictionary<string, double[]>
            {
                { "RightHand", Synthetic.Sum(Synthetic.Gaussian(31, 12, 0.5, 2.0),
                                             Synthetic.Gaussian(31, 28, 5.0, 1.0)) }
            });

            ContactResult result = ContactAnalyzer.Analyze(track);

            Assert.That(result.ContactFrame, Is.EqualTo(12));
        }

        [Test]
        public void SeededNoise_RobustAroundTheTruePeak()
        {
            const int truePeak = 15;
            double[] profile = Synthetic.Gaussian(31, truePeak, 1.0, 5.0);
            var random = new Random(20260517);
            for (int frame = 0; frame < profile.Length; frame++)
            {
                profile[frame] += (random.NextDouble() - 0.5) * 0.02;
            }

            ClipTrack track = Synthetic.Build("Jab", 1.0, new Dictionary<string, double[]>
            {
                { "RightHand", profile }
            });

            ContactResult result = ContactAnalyzer.Analyze(track);

            Assert.That(Math.Abs(result.ContactFrame - truePeak), Is.LessThanOrEqualTo(2),
                "seeded noise moved the contact frame from " + truePeak + " to " + result.ContactFrame);
        }

        [Test]
        public void RuleFor_MapsEveryMeasuredStyle()
        {
            Assert.That(ContactAnalyzer.RuleFor("Jab"), Is.EqualTo(StrikeRule.HandFurthestForward));
            Assert.That(ContactAnalyzer.RuleFor("Combo"), Is.EqualTo(StrikeRule.LastStrikeAcrossLimbs));
            Assert.That(ContactAnalyzer.RuleFor("SwordHeavyA"), Is.EqualTo(StrikeRule.RightHand));
            Assert.That(ContactAnalyzer.RuleFor("ZombieScratch"), Is.EqualTo(StrikeRule.HandFurthestForward));
            Assert.That(ContactAnalyzer.RuleFor("ZombieBite"), Is.EqualTo(StrikeRule.Head));
            Assert.That(ContactAnalyzer.RuleFor("LowKick"), Is.EqualTo(StrikeRule.FootFurthestForward));
        }
    }

    internal static class Synthetic
    {
        private static readonly string[] Bones =
        {
            "Hips", "Head", "LeftHand", "RightHand", "LeftFoot", "RightFoot"
        };

        public static ClipTrack Build(string style, double length, IDictionary<string, double[]> profiles,
            string clip = null)
        {
            int lastFrame = (int)Math.Round(length * 30.0);
            var times = new double[lastFrame + 1];
            for (int frame = 0; frame <= lastFrame; frame++) times[frame] = frame / 30.0;

            var track = new ClipTrack
            {
                Clip = clip ?? style + "_Synthetic",
                Style = style,
                Length = length,
                Times = times,
                HipsForward = new Point3(0, 0, 1)
            };

            foreach (var bone in Bones)
            {
                var positions = new Point3[lastFrame + 1];
                double[] profile = null;
                bool hasProfile = profiles != null && profiles.TryGetValue(bone, out profile);
                for (int frame = 0; frame <= lastFrame; frame++)
                {
                    double forward = hasProfile ? profile[frame] : 0.0;
                    positions[frame] = new Point3(0, 0, forward);
                }
                track.Positions[bone] = positions;
            }
            return track;
        }

        public static double[] Gaussian(int frames, int peak, double amplitude, double width)
        {
            var values = new double[frames];
            for (int frame = 0; frame < frames; frame++)
            {
                double x = (frame - peak) / width;
                values[frame] = amplitude * Math.Exp(-0.5 * x * x);
            }
            return values;
        }

        public static double[] Plateau(int frames, int first, int last, double floor, double top)
        {
            var values = new double[frames];
            for (int frame = 0; frame < frames; frame++)
            {
                values[frame] = frame >= first && frame <= last ? top : floor;
            }
            return values;
        }

        public static double[] Sum(double[] a, double[] b)
        {
            var values = new double[a.Length];
            for (int frame = 0; frame < a.Length; frame++) values[frame] = a[frame] + b[frame];
            return values;
        }
    }
}
