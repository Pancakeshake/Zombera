// Brute-force no-arbitrage invariant: sell <= buy for every item, context, skill, quality and theft state.
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class NoArbitrageTests
    {
        private static readonly string[] DefIds =
        {
            "food_canned", "med_bandage", "med_painkillers",
            "ammo_9mm", "weapon_glock", "jacket"
        };

        [Test]
        public void SellNeverExceedsBuy_OverTheFullSweep()
        {
            var prices = TestSupport.ReferencePrices();
            var violations = 0;
            var cells = 0;
            for (var skill = 1; skill <= 100; skill++)
            {
                for (var step = 0; step < 16; step++)
                {
                    var collapse = step * 0.05;
                    for (var trust = -100; trust <= 100; trust += 100)
                    {
                        for (var mood = -100; mood <= 100; mood += 100)
                        {
                            for (var mode = 0; mode < 2; mode++)
                            {
                                var context = mode == 0
                                    ? TestSupport.Trader(collapse, trust, mood, 0)
                                    : new TraderContext(false, 0.45, false, 1.0, trust, mood, collapse, 0);
                                violations += CountViolations(prices, context, skill);
                                cells += 60;
                            }
                        }
                    }
                }
            }

            Assert.That(violations, Is.EqualTo(0), "arbitrage violations over " + cells + " cells");
        }

        private static int CountViolations(PriceModel prices, TraderContext context, int skill)
        {
            var skills = TestSupport.Skills(skill);
            var violations = 0;
            for (var i = 0; i < DefIds.Length; i++)
            {
                for (var quality = 0; quality < 5; quality++)
                {
                    var buy = prices.BuyPriceDollars(DefIds[i], (byte)quality, context, skills);
                    for (var stolen = 0; stolen < 2; stolen++)
                    {
                        var sell = prices.SellPriceDollars(
                            DefIds[i],
                            (byte)quality,
                            context,
                            skills,
                            0,
                            stolen == 1);
                        if (sell > buy)
                        {
                            violations++;
                        }
                    }
                }
            }

            return violations;
        }
    }
}
