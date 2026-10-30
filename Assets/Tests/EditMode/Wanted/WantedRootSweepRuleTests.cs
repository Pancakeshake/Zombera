// Pure tests for the hidden-root sweep rule. These pin the exact-name matching and the "leftover" predicate
// the Unity sweep applies before Install: parentless AND HideAndDontSave AND one of the three host names.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class WantedRootSweepRuleTests
    {
        [Test]
        public void AllThreeHostRootNames_AreRecognised()
        {
            Assert.IsTrue(WantedRootSweepRule.IsRootName("~WantedService"));
            Assert.IsTrue(WantedRootSweepRule.IsRootName("~PoliceOfficerPool"));
            Assert.IsTrue(WantedRootSweepRule.IsRootName("~PoliceOfficers"));
        }

        [Test]
        public void SimilarNames_AreNotRoots()
        {
            Assert.IsFalse(WantedRootSweepRule.IsRootName("~WantedService (1)"));
            Assert.IsFalse(WantedRootSweepRule.IsRootName("My~WantedService"));
            Assert.IsFalse(WantedRootSweepRule.IsRootName("~PoliceOfficer"));
            Assert.IsFalse(WantedRootSweepRule.IsRootName("~PoliceOfficerPoolChild"));
            Assert.IsFalse(WantedRootSweepRule.IsRootName("WantedService"));
            Assert.IsFalse(WantedRootSweepRule.IsRootName(""));
            Assert.IsFalse(WantedRootSweepRule.IsRootName(null));
        }

        [Test]
        public void ParentlessHiddenRoot_ShouldBeDestroyed()
        {
            Assert.IsTrue(WantedRootSweepRule.ShouldDestroy("~WantedService", false, true));
            Assert.IsTrue(WantedRootSweepRule.ShouldDestroy("~PoliceOfficerPool", false, true));
            Assert.IsTrue(WantedRootSweepRule.ShouldDestroy("~PoliceOfficers", false, true));
        }

        [Test]
        public void ParentedRoot_IsNotALeak()
        {
            Assert.IsFalse(WantedRootSweepRule.ShouldDestroy("~WantedService", true, true));
            Assert.IsFalse(WantedRootSweepRule.ShouldDestroy("~PoliceOfficers", true, true));
        }

        [Test]
        public void RootWithoutHideAndDontSave_IsNotSwept()
        {
            Assert.IsFalse(WantedRootSweepRule.ShouldDestroy("~WantedService", false, false));
            Assert.IsFalse(WantedRootSweepRule.ShouldDestroy("~PoliceOfficerPool", false, false));
        }

        [Test]
        public void NamedNonRoot_IsNeverDestroyed()
        {
            Assert.IsFalse(WantedRootSweepRule.ShouldDestroy("PoliceOfficer", false, true));
            Assert.IsFalse(WantedRootSweepRule.ShouldDestroy("~WantedService (1)", false, true));
            Assert.IsFalse(WantedRootSweepRule.ShouldDestroy(null, false, true));
        }
    }
}
