using NUnit.Framework;
using Zombera.Jobs.Presentation;

namespace Zombera.Tests.EditMode.Jobs
{
    public sealed class MemberStatusTextTests
    {
        [Test]
        public void DirectControlWinsOverEverything()
        {
            var text = MemberStatusText.Resolve(true, true, true, true, "Construct", 0.62f);
            Assert.AreEqual("Direct control", text);
        }

        [Test]
        public void OrderBeatsAsleepAndBlocked()
        {
            Assert.AreEqual("On orders", MemberStatusText.Resolve(false, true, true, true, "Construct", 0.62f));
        }

        [Test]
        public void AsleepBeatsBlocked()
        {
            Assert.AreEqual("Asleep", MemberStatusText.Resolve(false, false, true, true, "Construct", 0.62f));
        }

        [Test]
        public void BlockedBeatsWorking()
        {
            Assert.AreEqual("Blocked", MemberStatusText.Resolve(false, false, false, true, "Guard", 0.5f));
        }

        [Test]
        public void WorkingShowsColumnAndPercent()
        {
            Assert.AreEqual("Construct 62%", MemberStatusText.Resolve(false, false, false, false, "Construct", 0.62f));
        }

        [Test]
        public void IdleIsLowercase()
        {
            Assert.AreEqual("idle", MemberStatusText.Resolve(false, false, false, false, null, 0f));
        }

        [Test]
        public void PercentClampsAndRounds()
        {
            Assert.AreEqual(0, MemberStatusText.Percent(-1f));
            Assert.AreEqual(0, MemberStatusText.Percent(float.NaN));
            Assert.AreEqual(100, MemberStatusText.Percent(1.4f));
            Assert.AreEqual(63, MemberStatusText.Percent(0.625f));
        }

        [Test]
        public void PrecedenceIsMonotonic()
        {
            Assert.Less(MemberStatusText.Order(MemberStatusKind.Idle), MemberStatusText.Order(MemberStatusKind.Working));
            Assert.Less(MemberStatusText.Order(MemberStatusKind.Working), MemberStatusText.Order(MemberStatusKind.Blocked));
            Assert.Less(MemberStatusText.Order(MemberStatusKind.Blocked), MemberStatusText.Order(MemberStatusKind.Asleep));
            Assert.Less(MemberStatusText.Order(MemberStatusKind.Asleep), MemberStatusText.Order(MemberStatusKind.OnOrders));
            Assert.Less(MemberStatusText.Order(MemberStatusKind.OnOrders), MemberStatusText.Order(MemberStatusKind.DirectControl));
        }

        [Test]
        public void AllFlagsSetResolvesToTheTopStateKind()
        {
            var input = new MemberStatusInput(true, true, true, true, "Haul", 0.1f);
            Assert.AreEqual(MemberStatusKind.DirectControl, MemberStatusText.Kind(input));
        }
    }
}
