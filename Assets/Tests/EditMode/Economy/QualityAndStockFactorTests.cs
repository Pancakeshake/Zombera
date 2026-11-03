// Quality tiers multiply V before spread; StockFactor must use the PriceModel's own tuning.
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class QualityAndStockFactorTests
    {
        [TestCase(0, 0.6)]
        [TestCase(1, 1.0)]
        [TestCase(2, 1.3)]
        [TestCase(3, 1.7)]
        [TestCase(4, 2.5)]
        public void QualityMultiplier_MatchesCraftingTable(byte quality, double expected)
        {
            var prices = TestSupport.ReferencePrices();
            Assert.That(prices.QualityMultiplier(quality), Is.EqualTo(expected).Within(1e-12));
            Assert.That(
                prices.UnitValue("food_canned", quality, 0.0),
                Is.EqualTo(120.0 * expected).Within(1e-9));
        }

        [TestCase(0, 94, 50)]
        [TestCase(1, 156, 84)]
        [TestCase(2, 203, 109)]
        [TestCase(3, 266, 142)]
        [TestCase(4, 390, 210)]
        public void PerTierBuyAndSellPrices_ScaleBeforeSpread(byte quality, int buy, int sell)
        {
            var prices = TestSupport.ReferencePrices();
            var context = TestSupport.Trader(0);
            var skills = TestSupport.Skills(1);
            Assert.That(
                prices.BuyPriceDollars("food_canned", quality, context, skills),
                Is.EqualTo(buy));
            Assert.That(
                prices.SellPriceDollars("food_canned", quality, context, skills, 0, false),
                Is.EqualTo(sell));
        }

        [Test]
        public void Cash_IgnoresQuality()
        {
            var prices = TestSupport.ReferencePrices();
            var context = TestSupport.Trader(0.55);
            var skills = TestSupport.Skills(50);
            Assert.That(
                prices.UnitValue(EconomyIds.CurrencyCash, 4, 0.55),
                Is.EqualTo(CashWorth.W(0.55)).Within(1e-12));
            Assert.That(
                prices.BuyPriceDollars(EconomyIds.CurrencyCash, 4, context, skills),
                Is.EqualTo(1));
            Assert.That(
                prices.SellPriceDollars(EconomyIds.CurrencyCash, 4, context, skills, 0, false),
                Is.EqualTo(1));
        }

        [Test]
        public void StockFactor_UsesTheInstanceTuning()
        {
            var custom = new PriceModel(
                TestSupport.ReferenceTable(),
                new EconomyTuning(0.5, 0.25));
            Assert.That(custom.StockFactor(0), Is.EqualTo(1.0).Within(1e-12));
            Assert.That(custom.StockFactor(1), Is.EqualTo(0.5).Within(1e-12));
            Assert.That(custom.StockFactor(3), Is.EqualTo(0.25).Within(1e-12));

            var standard = TestSupport.ReferencePrices();
            Assert.That(standard.StockFactor(1), Is.EqualTo(0.95).Within(1e-12));
        }
    }
}
