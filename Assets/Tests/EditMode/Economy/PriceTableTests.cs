// Every cell of the PLAN section 3 example table, buy and sell, as separate NUnit cases.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class PriceTableTests
    {
        private static readonly string[] DefIds =
        {
            "food_canned", "med_bandage", "med_painkillers",
            "ammo_9mm", "weapon_glock", "jacket"
        };

        private static readonly int[] Levels = { 1, 50, 100, 50, 50 };
        private static readonly double[] Collapses = { 0.0, 0.0, 0.0, 0.55, 0.0 };
        private static readonly bool[] Civilians = { false, false, false, false, true };

        private static readonly int[][] Expected =
        {
            new[] { 156, 84, 140, 100, 131, 109, 505, 364, 150, 90 },
            new[] { 260, 140, 233, 167, 219, 182, 1062, 766, 249, 151 },
            new[] { 650, 350, 581, 419, 545, 455, 2654, 1917, 621, 379 },
            new[] { 52, 28, 47, 33, 44, 36, 169, 121, 50, 30 },
            new[] { 6500, 3500, 5806, 4194, 5450, 4550, 15524, 11214, 6209, 3791 },
            new[] { 1040, 560, 929, 671, 873, 728, 1250, 902, 994, 606 }
        };

        public static IEnumerable<TestCaseData> Cells()
        {
            for (var item = 0; item < DefIds.Length; item++)
            {
                for (var column = 0; column < 5; column++)
                {
                    var buy = Expected[item][column * 2];
                    var sell = Expected[item][column * 2 + 1];
                    yield return new TestCaseData(DefIds[item], column, true, buy)
                        .SetName("Buy_" + DefIds[item] + "_col" + column);
                    yield return new TestCaseData(DefIds[item], column, false, sell)
                        .SetName("Sell_" + DefIds[item] + "_col" + column);
                }
            }
        }

        [TestCaseSource(nameof(Cells))]
        public void ExampleTable_MatchesPlanCheck(string defId, int column, bool buy, int expected)
        {
            var prices = TestSupport.ReferencePrices();
            var context = Civilians[column]
                ? TestSupport.Civilian(Collapses[column])
                : TestSupport.Trader(Collapses[column]);
            var skills = TestSupport.Skills(Levels[column]);
            var actual = buy
                ? prices.BuyPriceDollars(defId, context, skills)
                : prices.SellPriceDollars(defId, context, skills, false);
            Assert.That(actual, Is.EqualTo(expected), "column " + column);
        }

        [Test]
        public void ExampleTable_HasSixtyCells()
        {
            var count = 0;
            foreach (var unused in Cells())
            {
                count++;
            }

            Assert.That(count, Is.EqualTo(60));
        }
    }
}
