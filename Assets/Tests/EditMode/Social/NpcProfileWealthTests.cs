// P2a: money-trade reads an NPC wallet from a seed, so ComputeWealthAndCash must equal Generate exactly.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class NpcProfileWealthTests
    {
        [Test]
        public void ComputeWealthAndCashMatchesGenerateOverOneThousandSeeds()
        {
            NamePoolSet names = NamePoolsForTests.Create();
            for (int seed = 0; seed < 1000; seed++)
            {
                NpcSeedInputs inputs = NpcProfileGeneratorTests.Inputs(seed);
                NpcProfile profile = NpcProfileGenerator.Generate(inputs, names);
                int wealth;
                int cash;
                NpcProfileGenerator.ComputeWealthAndCash(inputs, out wealth, out cash);
                Assert.AreEqual(profile.Wealth, wealth, "wealth for seed " + seed);
                Assert.AreEqual(profile.Cash, cash, "cash for seed " + seed);
            }
        }
    }
}
