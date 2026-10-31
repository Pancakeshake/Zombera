// EncounterStartDistanceRule: preferred distance + arrival slack, clamped to the manager's EngageRange.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class EncounterStartDistanceRuleTests
    {
        [Test]
        public void ResolveStartLimit_WidensThePreferredDistanceByTheArrivalSlack()
        {
            Assert.AreEqual(12f, EncounterStartDistanceRule.ResolveStartLimit(10f, 2f, 20f), 0.0001f);
        }

        [Test]
        public void ResolveStartLimit_NeverExceedsTheEngageRange()
        {
            Assert.AreEqual(8f, EncounterStartDistanceRule.ResolveStartLimit(10f, 2f, 8f), 0.0001f);
            Assert.AreEqual(12f, EncounterStartDistanceRule.ResolveStartLimit(10f, 2f, 12f), 0.0001f);
        }

        [TestCase(0f)]
        [TestCase(-5f)]
        public void ResolveStartLimit_NonPositiveEngageRange_IsZero(float engageRange)
        {
            Assert.AreEqual(0f, EncounterStartDistanceRule.ResolveStartLimit(10f, 2f, engageRange), 0.0001f);
        }

        [Test]
        public void ResolveStartLimit_NegativePreferredOrSlackCountsAsZero()
        {
            Assert.AreEqual(3f, EncounterStartDistanceRule.ResolveStartLimit(-5f, 3f, 20f), 0.0001f);
            Assert.AreEqual(10f, EncounterStartDistanceRule.ResolveStartLimit(10f, -5f, 20f), 0.0001f);
            Assert.AreEqual(0f, EncounterStartDistanceRule.ResolveStartLimit(-5f, -5f, 20f), 0.0001f);
        }

        [Test]
        public void ResolveStartLimit_InfiniteEngageRange_StillAddsTheSlack()
        {
            Assert.AreEqual(12f,
                EncounterStartDistanceRule.ResolveStartLimit(10f, 2f, float.PositiveInfinity), 0.0001f);
        }

        [Test]
        public void IsWithinStartDistance_IncludesBothEndsOfTheBand()
        {
            Assert.IsTrue(EncounterStartDistanceRule.IsWithinStartDistance(0f, 10f, 2f, 20f));
            Assert.IsTrue(EncounterStartDistanceRule.IsWithinStartDistance(12f, 10f, 2f, 20f));
            Assert.IsFalse(EncounterStartDistanceRule.IsWithinStartDistance(12.001f, 10f, 2f, 20f));
        }

        [Test]
        public void IsWithinStartDistance_RespectsTheEngageRangeClamp()
        {
            Assert.IsTrue(EncounterStartDistanceRule.IsWithinStartDistance(8f, 10f, 2f, 8f));
            Assert.IsFalse(EncounterStartDistanceRule.IsWithinStartDistance(8.001f, 10f, 2f, 8f));
        }

        [Test]
        public void IsWithinStartDistance_NegativeDistanceIsOutside()
        {
            Assert.IsFalse(EncounterStartDistanceRule.IsWithinStartDistance(-0.001f, 10f, 2f, 20f));
        }

        [TestCase(0f)]
        [TestCase(-1f)]
        public void IsWithinStartDistance_NonPositiveEngageRangeIsOutside(float engageRange)
        {
            Assert.IsFalse(EncounterStartDistanceRule.IsWithinStartDistance(0f, 10f, 2f, engageRange));
        }

        [Test]
        public void IsWithinStartDistance_NaNOrInfiniteDistanceIsOutside()
        {
            Assert.IsFalse(EncounterStartDistanceRule.IsWithinStartDistance(float.NaN, 10f, 2f, 20f));
            Assert.IsFalse(EncounterStartDistanceRule.IsWithinStartDistance(float.PositiveInfinity, 10f, 2f, 20f));
        }
    }
}
