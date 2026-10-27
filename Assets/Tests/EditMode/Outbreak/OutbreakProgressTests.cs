// OutbreakProgressTests.cs
// EditMode matrix for the continuous outbreak progress used by the spawn budget. Pure, no scene.

using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Outbreak
{
    public sealed class OutbreakProgressTests
    {
        [TestCase(2, 0f, 0f)]
        [TestCase(2, 0.5f, 0.125f)]
        [TestCase(2, 1f, 0.25f)]
        [TestCase(3, 0f, 0.25f)]
        [TestCase(3, 0.5f, 0.375f)]
        [TestCase(4, 0f, 0.5f)]
        [TestCase(5, 0.5f, 0.875f)]
        [TestCase(6, 0f, 1f)]
        [TestCase(10, 0f, 1f)]
        public void DefaultRamp_RisesContinuouslyThroughTheDay(int day, float dayFraction, float expected)
        {
            Assert.AreEqual(expected, OutbreakGate.ResolveOutbreakProgress(day, dayFraction, 2, 4f), 0.0001f);
        }

        [Test]
        public void DayTwoStart_IsApproximatelyZero_AndRisesMonotonically()
        {
            Assert.AreEqual(0f, OutbreakGate.ResolveOutbreakProgress(2, 0f, 2, 4f), 0.0001f);

            var previous = -1f;

            for (var day = 2; day <= 6; day++)
                for (var step = 0; step <= 20; step++)
                {
                    var progress = OutbreakGate.ResolveOutbreakProgress(day, step / 20f, 2, 4f);

                    Assert.GreaterOrEqual(progress, previous,
                        $"progress fell at day {day} fraction {step / 20f}");
                    Assert.GreaterOrEqual(progress, 0f);
                    Assert.LessOrEqual(progress, 1f);

                    previous = progress;
                }

            Assert.AreEqual(1f, previous, 0.0001f);
        }

        [Test]
        public void DayBoundary_IsContinuous()
        {
            Assert.AreEqual(
                OutbreakGate.ResolveOutbreakProgress(2, 1f, 2, 4f),
                OutbreakGate.ResolveOutbreakProgress(3, 0f, 2, 4f), 0.0001f);
        }

        [Test]
        public void BeforeStartDay_IsZero_AndStartPlusRamp_IsOne()
        {
            Assert.AreEqual(0f, OutbreakGate.ResolveOutbreakProgress(1, 0.99f, 2, 4f), 0.0001f);
            Assert.AreEqual(1f, OutbreakGate.ResolveOutbreakProgress(6, 0f, 2, 4f), 0.0001f);
        }

        [Test]
        public void InvalidInputs_AreSanitised()
        {
            Assert.AreEqual(0f, OutbreakGate.ResolveOutbreakProgress(2, float.NaN, 2, 4f), 0.0001f);
            Assert.AreEqual(0.25f, OutbreakGate.ResolveOutbreakProgress(2, 2f, 2, 4f), 0.0001f);
            Assert.AreEqual(0.125f, OutbreakGate.ResolveOutbreakProgress(2, 0.5f, 2, float.NaN), 0.0001f);
            Assert.AreEqual(0.5f, OutbreakGate.ResolveOutbreakProgress(2, 0.5f, 2, 0f), 0.0001f);
        }
    }
}
