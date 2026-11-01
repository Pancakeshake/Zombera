// Decision 3: c: keys come from the crowd's decimal civilian id; p: parsing is untouched.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class NpcCrowdKeyTests
    {
        [Test]
        public void DecimalCivilianIdsGiveDistinctValidKeys()
        {
            Assert.IsTrue(NpcKey.TryCrowd("7", out var seven), "a decimal civilian id must parse");
            Assert.IsTrue(seven.IsValid);
            Assert.AreEqual(NpcKey.CrowdPrefix, seven.Prefix);
            Assert.AreEqual("0000000000000007", seven.Value, "c: stays the 16-hex wire form");

            Assert.IsTrue(NpcKey.TryCrowd("8", out var eight));
            Assert.AreNotEqual(seven, eight, "two civilian ids must be two keys");
        }

        [Test]
        public void MalformedCrowdIdIsInvalid()
        {
            Assert.IsFalse(NpcKey.TryCrowd("garbage", out var garbage));
            Assert.IsFalse(garbage.IsValid, "garbage must never become c:ffffffffffffffff");
            Assert.IsFalse(NpcKey.TryCrowd("-1", out _));
            Assert.IsFalse(NpcKey.TryCrowd(string.Empty, out _));
        }

        [Test]
        public void PersonKeyParsingIsUnchanged()
        {
            var person = NpcKey.Person(42);
            Assert.AreEqual(NpcKey.PersonPrefix, person.Prefix);
            Assert.AreEqual("42", person.Value);
            Assert.AreEqual(42, person.NumericId(-1));
        }
    }
}
