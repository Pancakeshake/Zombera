// cashToBalance sign/rounding, exact vu values, and Accept iff valid and the payer holds cash.
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class TradeEvaluationTests
    {
        private static NpcWallet EmptyWallet(int cash)
        {
            return new NpcWallet("p:7", cash, true, StockTemplate.Medical, 3, 0, EconomyTuning.Default);
        }

        [Test]
        public void CashToBalance_PositiveWhenTheNpcOwesValue()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = EmptyWallet(100);
            var offer = new TradeOffer().AddNpcGives("med_bandage", 1);
            var evaluation = TradeEvaluator.Evaluate(
                offer, TestSupport.Trader(0), TestSupport.Skills(50), prices, wallet, 1000);
            Assert.That(evaluation.CashToBalance, Is.EqualTo(233));
        }

        [Test]
        public void CashToBalance_NegativeWhenThePlayerOwesValue()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = new NpcWallet("p:7", 100, true, StockTemplate.Hardware, 3, 0, EconomyTuning.Default);
            var offer = new TradeOffer().AddPlayerGives("med_bandage", 1);
            var evaluation = TradeEvaluator.Evaluate(
                offer, TestSupport.Trader(0), TestSupport.Skills(50), prices, wallet, 1000);
            Assert.That(evaluation.CashToBalance, Is.EqualTo(-167));
        }

        [Test]
        public void CashToBalance_UsesCeilOnPositiveAtCollapse()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = EmptyWallet(100);
            var offer = new TradeOffer().AddNpcGives("food_canned", 1);
            var evaluation = TradeEvaluator.Evaluate(
                offer, TestSupport.Trader(0.55), TestSupport.Skills(50), prices, wallet, 1000);
            Assert.That(evaluation.CashToBalance, Is.EqualTo(505));
        }

        [Test]
        public void Accept_IsTrueForAFairBarter()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = EmptyWallet(100);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 3)
                .AddNpcGives("med_bandage", 1);
            var evaluation = TradeEvaluator.Evaluate(
                offer, TestSupport.Trader(0), TestSupport.Skills(50), prices, wallet, 1000);
            Assert.That(evaluation.IsValid, Is.True);
            Assert.That(evaluation.Accept, Is.True);
            Assert.That(evaluation.Refusal, Is.EqualTo(TradeRefusal.None));
        }

        [Test]
        public void Accept_IsFalseWhenTheNpcReceivesLessValue()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = EmptyWallet(100);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 1)
                .AddNpcGives("med_bandage", 1);
            var evaluation = TradeEvaluator.Evaluate(
                offer, TestSupport.Trader(0), TestSupport.Skills(50), prices, wallet, 1000);
            Assert.That(evaluation.IsValid, Is.False);
            Assert.That(evaluation.Accept, Is.False);
        }

        [Test]
        public void Accept_IsFalseWhenThePlayerCannotPayTheOfferedCash()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = EmptyWallet(1000);
            var offer = new TradeOffer()
                .AddPlayerCash(100)
                .AddPlayerGives("food_canned", 3)
                .AddNpcGives("med_bandage", 1);
            var evaluation = TradeEvaluator.Evaluate(
                offer, TestSupport.Trader(0), TestSupport.Skills(50), prices, wallet, 50);
            Assert.That(evaluation.Refusal, Is.EqualTo(TradeRefusal.CashUnavailable));
            Assert.That(evaluation.Accept, Is.False);
        }

        [Test]
        public void Accept_IsFalseWhenTheNpcCannotPayTheOfferedCash()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = EmptyWallet(20);
            var offer = new TradeOffer()
                .AddNpcCash(50)
                .AddPlayerGives("food_canned", 3);
            var evaluation = TradeEvaluator.Evaluate(
                offer, TestSupport.Trader(0), TestSupport.Skills(50), prices, wallet, 1000);
            Assert.That(evaluation.Refusal, Is.EqualTo(TradeRefusal.CashUnavailable));
            Assert.That(evaluation.Accept, Is.False);
        }

        [Test]
        public void EmptyOffer_IsInvalid()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = EmptyWallet(100);
            var evaluation = TradeEvaluator.Evaluate(
                new TradeOffer(), TestSupport.Trader(0), TestSupport.Skills(50), prices, wallet, 1000);
            Assert.That(evaluation.Refusal, Is.EqualTo(TradeRefusal.InvalidOffer));
        }

        [Test]
        public void ValueToNpc_IsTheSumOfTheTwentyMarginalBids()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = EmptyWallet(100);
            var skills = TestSupport.Skills(50);
            var context = TestSupport.Trader(0);
            var held = wallet.Count("food_canned");
            Assert.That(held, Is.EqualTo(0));

            var expected = 0.0;
            for (var i = 0; i < 20; i++)
            {
                expected += prices.Bid("food_canned", context, skills, held + i, false);
            }

            var offer = new TradeOffer().AddPlayerGives("food_canned", 20);
            var evaluation = TradeEvaluator.Evaluate(offer, context, skills, prices, wallet, 1000);
            Assert.That(evaluation.ValueToNpc, Is.EqualTo(expected).Within(1e-9));
        }

        [Test]
        public void ValueToNpc_ForOneUnit_IsTheOldSingleBid()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = EmptyWallet(100);
            var skills = TestSupport.Skills(50);
            var context = TestSupport.Trader(0);
            var held = wallet.Count("food_canned");
            var expected = prices.Bid("food_canned", context, skills, held, false);
            var offer = new TradeOffer().AddPlayerGives("food_canned", 1);
            var evaluation = TradeEvaluator.Evaluate(offer, context, skills, prices, wallet, 1000);
            Assert.That(evaluation.ValueToNpc, Is.EqualTo(expected).Within(1e-9));
        }
    }
}
