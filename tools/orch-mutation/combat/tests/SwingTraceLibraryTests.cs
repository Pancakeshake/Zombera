using System;
using NUnit.Framework;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace OrchMutation.Combat.Tests
{
    [TestFixture]
    public sealed class SwingTraceLibraryTests
    {
        [Test]
        public void EvaluateLocal_EmptyAndSingleSampleFallbacks()
        {
            var empty = new SwingTraceClip { ClipName = "Empty", ReachM = 1.5f, PeakHandSpeed = 7.2f, Samples = null };
            empty.EvaluateLocal(0.5f, out var b0, out var t0, out var spd0, out var rv0);
            Assert.That(b0.y, Is.EqualTo(1.15f).Within(1e-4f));
            Assert.That(b0.z, Is.EqualTo(0.45f).Within(1e-4f));
            Assert.That(t0.z, Is.EqualTo(1.35f).Within(1e-4f));
            Assert.That(spd0, Is.EqualTo(7.2f).Within(1e-4f));
            Assert.That(rv0.x, Is.EqualTo(0f));

            var shortReach = new SwingTraceClip { ClipName = "Short", ReachM = 0.2f, PeakHandSpeed = 3f, Samples = new SwingTraceSample[0] };
            shortReach.EvaluateLocal(0.2f, out _, out var tShort, out _, out _);
            Assert.That(tShort.z, Is.EqualTo(0.85f).Within(1e-4f));

            var single = new SwingTraceClip
            {
                ClipName = "Single",
                PeakHandSpeed = 5.5f,
                Samples = new[] { new SwingTraceSample(0.5f, 0.1f, 1.2f, 0.3f, 0.4f, 1.3f, 1.1f, 0.2f, 0.5f) }
            };
            single.EvaluateLocal(0.5f, out var b1, out var t1, out var spd1, out var rv1);
            Assert.That(b1.x, Is.EqualTo(0.1f).Within(1e-4f));
            Assert.That(b1.y, Is.EqualTo(1.2f).Within(1e-4f));
            Assert.That(b1.z, Is.EqualTo(0.3f).Within(1e-4f));
            Assert.That(t1.x, Is.EqualTo(0.4f).Within(1e-4f));
            Assert.That(t1.y, Is.EqualTo(1.3f).Within(1e-4f));
            Assert.That(t1.z, Is.EqualTo(1.1f).Within(1e-4f));
            Assert.That(spd1, Is.EqualTo(5.5f).Within(1e-4f));
            Assert.That(rv1.y, Is.EqualTo(0f));
        }

        [Test]
        public void EvaluateLocal_Full3DSlerpAsymmetricAlphaAndVelocities()
        {
            // Non-zero X, Y, Z blade deltas and different lengths (len0=2, len1=4) with asymmetric alpha=0.25!
            var clip = new SwingTraceClip
            {
                ClipName = "Arc3D",
                Duration = 2.0f,
                Samples = new[]
                {
                    new SwingTraceSample(0.0f, 0f, 1f, 0f, 2f, 1f, 0f, 0.1f, 0.2f),
                    new SwingTraceSample(0.2f, 0.2f, 1.0f, 0.1f, 0.2f + 1.2f, 1.0f + 1.6f, 0.1f, 0.3f, 0.4f), // d0=(1.2,1.6,0) len=2
                    new SwingTraceSample(0.6f, 0.6f, 1.4f, 0.5f, 0.6f, 1.4f + 2.4f, 0.5f + 3.2f, 1.1f, 2.0f), // d1=(0,2.4,3.2) len=4
                    new SwingTraceSample(1.0f, 0.6f, 1.4f, 0.5f, 0.6f, 1.4f + 2.4f, 0.5f + 3.2f, 1.1f, 2.0f)
                }
            };

            // t = 0.30 is alpha = (0.30 - 0.20) / (0.60 - 0.20) = 0.25 between sample[1] and sample[2]
            clip.EvaluateLocal(0.30f, out var b, out var tip, out var spd, out var rv);
            Assert.That(b.x, Is.EqualTo(0.3f).Within(1e-4f));
            Assert.That(b.y, Is.EqualTo(1.1f).Within(1e-4f));
            Assert.That(b.z, Is.EqualTo(0.2f).Within(1e-4f));

            // Expected SLERP of u0=(0.6,0.8,0) to u1=(0,0.6,0.8), dot=0.48, len=Lerp(2,4,0.25)=2.5
            var omega = (float)Math.Acos(0.48f);
            var invSin = 1f / (float)Math.Sin(omega);
            var w0 = (float)Math.Sin(0.75f * omega) * invSin;
            var w1 = (float)Math.Sin(0.25f * omega) * invSin;
            var dir = new SimVec3(0.6f * w0, 0.8f * w0 + 0.6f * w1, 0.8f * w1).Normalized;
            Assert.That(tip.x, Is.EqualTo(b.x + dir.x * 2.5f).Within(1e-3f));
            Assert.That(tip.y, Is.EqualTo(b.y + dir.y * 2.5f).Within(1e-3f));
            Assert.That(tip.z, Is.EqualTo(b.z + dir.z * 2.5f).Within(1e-3f));

            // Exact handSpeed & rootVelLocal: dt = 0.4 * 2.0 = 0.8s
            var dtx = 0.6f - 1.4f;
            var dty = 3.8f - 2.6f;
            var dtz = 3.7f - 0.1f;
            var expectedSpd = SimMath.Sqrt(dtx * dtx + dty * dty + dtz * dtz) / 0.8f;
            Assert.That(spd, Is.EqualTo(expectedSpd).Within(1e-3f));
            Assert.That(rv.x, Is.EqualTo((1.1f - 0.3f) / 0.8f).Within(1e-3f));
            Assert.That(rv.y, Is.EqualTo((2.0f - 0.4f) / 0.8f).Within(1e-3f));

            // Identical direction segment (omega <= 1e-3f)
            clip.EvaluateLocal(0.8f, out _, out var tSame, out var spdSame, out _);
            Assert.That(tSame.z, Is.EqualTo(3.7f).Within(1e-4f));
            Assert.That(spdSame, Is.EqualTo(0f).Within(1e-4f));

            // Clamped ends
            clip.EvaluateLocal(-0.5f, out _, out var tLo, out _, out _);
            Assert.That(tLo.x, Is.EqualTo(2f).Within(1e-4f));
            clip.EvaluateLocal(1.5f, out _, out var tHi, out _, out _);
            Assert.That(tHi.z, Is.EqualTo(3.7f).Within(1e-4f));
        }

        [Test]
        public void EvaluateLocal_ZeroLengthBlade_AntiparallelAndZeroSpan()
        {
            // Zero-length on s0 and on s1
            var deg0 = new SwingTraceClip
            {
                ClipName = "Deg0", Duration = 1f,
                Samples = new[]
                {
                    new SwingTraceSample(0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 0f),
                    new SwingTraceSample(1f, 0f, 1f, 0f, 0f, 1f, 2f, 0f, 0f)
                }
            };
            deg0.EvaluateLocal(0.5f, out _, out var t0, out _, out _);
            Assert.That(t0.z, Is.EqualTo(1f).Within(1e-4f));

            var deg1 = new SwingTraceClip
            {
                ClipName = "Deg1", Duration = 1f,
                Samples = new[]
                {
                    new SwingTraceSample(0f, 0f, 1f, 0f, 0f, 1f, 2f, 0f, 0f),
                    new SwingTraceSample(1f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 0f)
                }
            };
            deg1.EvaluateLocal(0.5f, out _, out var t1, out _, out _);
            Assert.That(t1.z, Is.EqualTo(1f).Within(1e-4f));

            // Antiparallel (dot = -1 <= -0.98) vs near-antiparallel (dot = -0.90 > -0.98)
            var anti = new SwingTraceClip
            {
                ClipName = "Anti", Duration = 1f,
                Samples = new[]
                {
                    new SwingTraceSample(0f, 0f, 1f, 0f, 1f, 1f, 0f, 0f, 0f),
                    new SwingTraceSample(1f, 0f, 1f, 0f, -1f, 1f, 0f, 0f, 0f)
                }
            };
            anti.EvaluateLocal(0.25f, out _, out var tAnti, out _, out _);
            Assert.That(tAnti.x, Is.EqualTo(1f).Within(1e-3f));

            var wide = new SwingTraceClip
            {
                ClipName = "Wide", Duration = 1f,
                Samples = new[]
                {
                    new SwingTraceSample(0f, 0f, 1f, 0f, 1f, 1f, 0f, 0f, 0f),
                    new SwingTraceSample(1f, 0f, 1f, 0f, -0.9f, 1f + 0.4359f, 0f, 0f, 0f)
                }
            };
            wide.EvaluateLocal(0.5f, out _, out var tWide, out _, out _);
            Assert.That(tWide.y, Is.GreaterThan(1.9f));

            // Zero span duplicate timestamps
            var dup = new SwingTraceClip
            {
                ClipName = "Dup", Duration = 1f,
                Samples = new[]
                {
                    new SwingTraceSample(0.5f, 1f, 1f, 0f, 2f, 1f, 0f, 0f, 0f),
                    new SwingTraceSample(0.5f, 3f, 1f, 0f, 4f, 1f, 0f, 0f, 0f)
                }
            };
            dup.EvaluateLocal(0.5f, out var bDup, out _, out _, out _);
            Assert.That(bDup.x, Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void ResolveActiveReleaseEndNorm_IgnoresOutOfWindowSpikesAndUses3DSpeed()
        {
            var noSamples = new SwingTraceClip { ReleaseEnd = 0.80f, Samples = null };
            Assert.That(noSamples.ResolveActiveReleaseEndNorm(0.30f), Is.EqualTo(0.80f).Within(1e-4f));
            var lowEnd = new SwingTraceClip { ReleaseEnd = 0.31f, Samples = new[] { new SwingTraceSample(0f, 0, 0, 0, 0, 0, 0, 0, 0) } };
            Assert.That(lowEnd.ResolveActiveReleaseEndNorm(0.30f), Is.EqualTo(0.345f).Within(1e-4f));

            // Huge spike BEFORE relStart (0.10) and AFTER ReleaseEnd (0.95) must NOT inflate peak or activeEnd!
            // Inside [0.20, 0.70]: peak at 0.35 (3D delta (2,2,1) len=3 over 0.1s -> 30 m/s, 12% = 3.6 m/s > 3.5),
            // second sample at 0.45 has speed 4.0 m/s >= 3.6 (kept), 0.60 has 2.0 m/s < 3.6 (excluded)!
            var clip = new SwingTraceClip
            {
                Duration = 1.0f,
                ReleaseStart = 0.20f,
                ReleaseEnd = 0.70f,
                Samples = new[]
                {
                    new SwingTraceSample(0.00f, 0, 1, 0, 0f, 1f, 0f, 0, 0),
                    new SwingTraceSample(0.10f, 0, 1, 0, 50f, 1f, 0f, 0, 0),  // Pre-window 500 m/s spike -> ignored!
                    new SwingTraceSample(0.20f, 0, 1, 0, 50f, 1f, 0f, 0, 0),  // At relStart: 0 m/s
                    new SwingTraceSample(0.25f, 0, 1, 0, 50.5f, 1f, 0f, 0, 0), // 10 m/s (first peak)
                    new SwingTraceSample(0.35f, 0, 1, 0, 52.5f, 3f, 1f, 0, 0), // 30 m/s (true higher peak!)
                    new SwingTraceSample(0.35f, 0, 1, 0, 52.5f, 3f, 1f, 0, 0), // dt=0 -> 0 m/s
                    new SwingTraceSample(0.45f, 0, 1, 0, 52.5f, 3f, 1.4f, 0, 0), // 4.0 m/s >= 3.6 -> activeEnd=0.45!
                    new SwingTraceSample(0.60f, 0, 1, 0, 52.8f, 3f, 1.4f, 0, 0), // 2.0 m/s < 3.6 -> excluded!
                    new SwingTraceSample(0.70f, 0, 1, 0, 52.8f, 3f, 1.4f, 0, 0),
                    new SwingTraceSample(0.95f, 0, 1, 0, 99f, 3f, 1.4f, 0, 0)    // Post-window spike -> ignored!
                }
            };
            Assert.That(clip.ResolveActiveReleaseEndNorm(0.20f), Is.EqualTo(0.45f).Within(1e-4f));

            // Slow swing below 3.5 m/s clamps to relStart + 0.045
            var slow = new SwingTraceClip
            {
                Duration = 1.0f, ReleaseStart = 0.20f, ReleaseEnd = 0.80f,
                Samples = new[]
                {
                    new SwingTraceSample(0.20f, 0, 1, 0, 0f, 1, 0, 0, 0),
                    new SwingTraceSample(0.50f, 0, 1, 0, 0.5f, 1, 0, 0, 0)
                }
            };
            Assert.That(slow.ResolveActiveReleaseEndNorm(0.20f), Is.EqualTo(0.245f).Within(1e-4f));
        }

        [Test]
        public void SwingTraceSet_AddReplaceMergeAndArbitraryYawTransform()
        {
            var setA = new SwingTraceSet();
            setA.AddOrReplace(null);
            setA.AddOrReplace(new SwingTraceClip { ClipName = "" });
            Assert.That(setA.Count, Is.EqualTo(0));
            Assert.That(setA.TryGet(null, out _), Is.False);
            Assert.That(setA.TryGet("", out _), Is.False);

            var c1 = new SwingTraceClip
            {
                ClipName = "SlashA", Duration = 1.0f,
                Samples = new[]
                {
                    new SwingTraceSample(0f, 1f, 1.2f, 2f, 1f, 1.2f, 3f, 0f, 0f),
                    new SwingTraceSample(1f, 1f, 1.2f, 2f, 1f, 1.2f, 3f, 1.5f, 2.5f)
                }
            };
            setA.AddOrReplace(c1);
            setA.AddOrReplace(c1);
            Assert.That(setA.Count, Is.EqualTo(1));
            Assert.That(setA.ClipNames.Count, Is.EqualTo(1));
            Assert.That(setA.TryGet("slasha", out var got), Is.True);
            Assert.That(got.ClipName, Is.EqualTo("SlashA"));

            setA.MergeFrom(null);
            var setB = new SwingTraceSet();
            setB.AddOrReplace(new SwingTraceClip { ClipName = "SlashB", Duration = 0.8f });
            setA.MergeFrom(setB);
            Assert.That(setA.Count, Is.EqualTo(2));

            // Missing clip fallback at 37 deg (non-zero sin & cos)
            var yaw = 37f;
            var sin = SimMath.Sin(yaw * SimMath.Deg2Rad);
            var cos = SimMath.Cos(yaw * SimMath.Deg2Rad);
            var okMiss = setA.EvaluateWorld("NoSuch", 0.5f, new SimVec3(2f, 0.5f, 3f), yaw, out var mb, out var mt, out var mSpd, out var mRv);
            Assert.That(okMiss, Is.False);
            Assert.That(mb.y, Is.EqualTo(1.65f).Within(1e-4f));
            Assert.That(mt.x, Is.EqualTo(2f + sin).Within(1e-3f));
            Assert.That(mt.z, Is.EqualTo(3f + cos).Within(1e-3f));
            Assert.That(mSpd, Is.EqualTo(4f).Within(1e-4f));
            Assert.That(mRv.x, Is.EqualTo(0f));

            // Present clip at 37 deg verifies all 4 trig terms in TransformLocalToWorld and rootVelXZ
            var okHit = setA.EvaluateWorld("SlashA", 0.5f, new SimVec3(10f, 0.5f, 20f), yaw, out var wb, out var wt, out _, out var wrv);
            Assert.That(okHit, Is.True);
            Assert.That(wb.x, Is.EqualTo(10f + 1f * cos + 2f * sin).Within(1e-3f));
            Assert.That(wb.y, Is.EqualTo(1.7f).Within(1e-3f));
            Assert.That(wb.z, Is.EqualTo(20f - 1f * sin + 2f * cos).Within(1e-3f));
            Assert.That(wt.x, Is.EqualTo(10f + 1f * cos + 3f * sin).Within(1e-3f));
            Assert.That(wt.z, Is.EqualTo(20f - 1f * sin + 3f * cos).Within(1e-3f));
            Assert.That(wrv.x, Is.EqualTo(1.5f * cos + 2.5f * sin).Within(1e-3f));
            Assert.That(wrv.y, Is.EqualTo(-1.5f * sin + 2.5f * cos).Within(1e-3f));
        }
    }
}
