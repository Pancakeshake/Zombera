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
            new[] { 8, 4, 7, 5, 7, 5, 26, 18, 8, 4 },
            new[] { 13, 7, 12, 8, 11, 9, 54, 38, 13, 7 },
            new[] { 33, 17, 30, 20, 28, 22, 133, 95, 32, 18 },
            new[] { 3, 1, 3, 1, 3, 1, 9, 6, 3, 1 },
            new[] { 325, 175, 291, 209, 273, 227, 777, 560, 311, 189 },
            new[] { 52, 28, 47, 33, 44, 36, 63, 45, 50, 30 }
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
