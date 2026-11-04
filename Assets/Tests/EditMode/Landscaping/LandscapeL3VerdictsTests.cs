// L2k: the L3 probe's pure verdicts, moved to Core so they have an offline NUnit table.
// Every case below is a real recorded run, an exact boundary, or a missing-sample case.
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class LandscapeL3VerdictsTests
    {
        [TestCase(18, 0.68f, 4.18f, 18, 2.52f, 18, 1.66f, "failed", TestName = "Commit r3 real run is failed")]
        [TestCase(18, 0.66f, 2.83f, 18, 1.40f, 18, 0.40f, "engine-bound",
            TestName = "Commit r2 real shape is engine-bound")]
        [TestCase(18, 0.50f, 0.90f, 18, 0.40f, 18, 0.20f, "strict",
            TestName = "Commit under 1 ms is strict")]
        [TestCase(18, 0.50f, 1.00f, 18, 0.40f, 18, 0.20f, "strict",
            TestName = "Commit p95 exact boundary 1.00 is strict")]
        [TestCase(18, 0.50f, 1.01f, 18, 0.90f, 18, 0.20f, "failed",
            TestName = "Commit above 1 ms with no engine-bound setHeights is failed")]
        [TestCase(18, 1.00f, 3.00f, 18, 1.10f, 18, 0.50f, "engine-bound",
            TestName = "Engine-bound exact boundaries 3.00 / 1.00 / 0.50 pass")]
        [TestCase(18, 1.01f, 2.83f, 18, 1.10f, 18, 0.20f, "failed",
            TestName = "Engine-bound above p50 1 ms is failed")]
        [TestCase(18, 0.66f, 2.83f, 18, 1.10f, 18, 0.51f, "failed",
            TestName = "Engine-bound above otherMs 0.50 is failed")]
        [TestCase(18, 0.66f, 2.83f, 18, 1.00f, 18, 0.20f, "failed",
            TestName = "Engine-bound requires setHeights p95 strictly above 1 ms")]
        [TestCase(18, 0.50f, 3.01f, 18, 1.10f, 18, 0.20f, "failed",
            TestName = "Engine-bound above p95 3.00 is failed")]
        [TestCase(18, 0.50f, 0.90f, 0, 0f, 0, 0f, "strict",
            TestName = "No breakdown samples means strict only, and strict still passes")]
        [TestCase(18, 0.50f, 2.83f, 0, 0f, 0, 0f, "failed",
            TestName = "No breakdown samples cannot make a 2.83 ms commit engine-bound")]
        [TestCase(18, 0.50f, 2.83f, 0, 1.20f, 18, 0.20f, "failed",
            TestName = "Missing setHeights samples block engine-bound")]
        [TestCase(18, 0.50f, 2.83f, 18, 1.20f, 0, 0f, "failed",
            TestName = "Missing otherMs samples block engine-bound")]
        public void CommitRule_Table(
            int commitCount, float p50, float p95,
            int setHeightsCount, float setHeightsP95,
            int otherCount, float otherP95,
            string expected)
        {
            LandscapeL3Verdicts.CommitVerdict verdict = LandscapeL3Verdicts.Commit(
                commitCount, p50, p95, setHeightsCount, setHeightsP95, otherCount, otherP95);

            Assert.AreEqual(expected, LandscapeL3Verdicts.Name(verdict.Rule));
            Assert.AreEqual(expected != "failed", verdict.Pass);
        }

        [Test]
        public void ColliderResolution_UsesTheWorldExpectedHeight()
        {
            // r3's real world values: both sides are world Y, so the sample resolves.
            Assert.IsTrue(LandscapeL3Verdicts.ColliderResolved(29.60f, 29.60f));
            // r3's old pair: SampleHeight (29.60, relative) against a world expected (229.60) never resolves.
            Assert.IsFalse(LandscapeL3Verdicts.ColliderResolved(29.60f, 229.60f));
            // Inside the tolerance, and outside it.
            Assert.IsTrue(LandscapeL3Verdicts.ColliderResolved(10f, 10.04f));
            Assert.IsFalse(LandscapeL3Verdicts.ColliderResolved(10f, 10.20f));
        }

        [Test]
        public void Changed_ComparesWorldWithWorld()
        {
            Assert.IsFalse(LandscapeL3Verdicts.Changed(-200f, -200f));
            Assert.IsTrue(LandscapeL3Verdicts.Changed(-199.9f, -200f));
            Assert.IsFalse(LandscapeL3Verdicts.Changed(-200.01f, -200f));
            // The r3 bug shape: a terrain-relative height compared with a world baseline is always "changed".
            Assert.IsTrue(LandscapeL3Verdicts.Changed(-200f, 0f));
        }

        [Test]
        public void WorldY_AddsTheTerrainBase()
        {
            Assert.AreEqual(29.6f, LandscapeL3Verdicts.WorldY(-200f, 229.6f), 0.0001f);
            Assert.AreEqual(229.6f, LandscapeL3Verdicts.WorldY(0f, 229.6f), 0.0001f);
            Assert.AreEqual(-200f, LandscapeL3Verdicts.WorldY(-200f, 0f), 0.0001f);
        }

        [Test]
        public void RebakeBounds_FromAWorldGroundHeight_ContainThatGround()
        {
            WorldAabb bounds = LandscapeL3Verdicts.RebakeBounds(504f, 506f, -197f);

            Assert.IsTrue(bounds.Contains(504f, -197f, 506f));
            Assert.AreEqual(492f, bounds.MinX, 0.0001f);
            Assert.AreEqual(516f, bounds.MaxX, 0.0001f);
            Assert.AreEqual(-200f, bounds.MinY, 0.0001f);
            Assert.AreEqual(-194f, bounds.MaxY, 0.0001f);
            Assert.AreEqual(494f, bounds.MinZ, 0.0001f);
            Assert.AreEqual(518f, bounds.MaxZ, 0.0001f);
        }
    }
}
