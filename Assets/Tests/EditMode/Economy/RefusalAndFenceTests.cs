// Fence bid path, civilian/owner refusals, trust gate, and the cash-acceptance gate.
using System;
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class RefusalAndFenceTests
    {
        [Test]
        public void FenceBid_IsSixtyPercentOfTheTraderBid()
        {
            var prices = TestSupport.ReferencePrices();
            var context = TestSupport.Trader(0.55);
            var skills = TestSupport.Skills(50);
            var cleanBid = prices.Bid("weapon_glock", context, skills, false);
            var worth = CashWorth.W(0.55);
            var expected = (int)Math.Floor(cleanBid * 0.60 / worth);
            var actual = prices.SellPriceDollars("weapon_glock", context, skills, true);
            Assert.That(actual, Is.EqualTo(expected));
            Assert.That(actual, Is.LessThan(prices.SellPriceDollars("weapon_glock", context, skills, false)));
        }

        [Test]
        public void Civilian_RefusesStolenGoods()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = new NpcWallet("p:7", 100, false, StockTemplate.Pockets, 1, 0, EconomyTuning.Default);
            var offer = new TradeOffer().AddPlayerGives(
                "food_canned",
                1,
                EconomyKeys.PersonOwnerKey(99));
            var evaluation = TradeEvaluator.Evaluate(
                offer,
                TestSupport.Civilian(0),
                TestSupport.Skills(50),
                prices,
                wallet,
                1000);
            Assert.That(evaluation.Refusal, Is.EqualTo(TradeRefusal.CivilianRefusesStolen));
            Assert.That(evaluation.Accept, Is.False);
        }

        [Test]
        public void TradingTheOwner_RefusesAndSignalsMinusFifteenTrust()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = new NpcWallet("p:7", 100, true, StockTemplate.Grocer, 1, 0, EconomyTuning.Default);
            var offer = new TradeOffer().AddPlayerGives(
                "food_canned",
                1,
                EconomyKeys.PersonOwnerKey(7));
            var evaluation = TradeEvaluator.Evaluate(
                offer,
                TestSupport.Trader(0, 0, 0, EconomyKeys.PersonOwnerKey(7)),
                TestSupport.Skills(50),
                prices,
                wallet,
                1000);
            Assert.That(evaluation.Refusal, Is.EqualTo(TradeRefusal.OwnerRefusesStolen));
            Assert.That(evaluation.TrustDelta, Is.EqualTo(-15));
        }

        [Test]
        public void OwnerRefusal_DoesNotFireForAnotherOwnerKey()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = new NpcWallet("p:7", 100, true, StockTemplate.Grocer, 1, 0, EconomyTuning.Default);
            var offer = new TradeOffer().AddPlayerGives(
                "food_canned",
                1,
                EconomyKeys.PersonOwnerKey(8));
            var evaluation = TradeEvaluator.Evaluate(
                offer,
                TestSupport.Trader(0, 0, 0, EconomyKeys.PersonOwnerKey(7)),
                TestSupport.Skills(50),
                prices,
                wallet,
                1000);
            Assert.That(evaluation.Refusal, Is.Not.EqualTo(TradeRefusal.OwnerRefusesStolen));
        }

        [TestCase("weapon_glock")]
        [TestCase("jacket")]
        [TestCase("mat_scrap_metal")]
        public void Civilian_RefusesToBuyWeaponGenericMaterial(string defId)
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = new NpcWallet("p:7", 100, false, StockTemplate.Pockets, 1, 0, EconomyTuning.Default);
            var offer = new TradeOffer().AddPlayerGives(defId, 1);
            var evaluation = TradeEvaluator.Evaluate(
                offer,
                TestSupport.Civilian(0),
                TestSupport.Skills(50),
                prices,
                wallet,
                1000);
            Assert.That(evaluation.Refusal, Is.EqualTo(TradeRefusal.CivilianRefusesCategory));
        }

        [TestCase("food_canned")]
        [TestCase("med_bandage")]
        [TestCase("ammo_9mm")]
        public void Civilian_BuysFoodMedicalAmmo(string defId)
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = new NpcWallet("p:7", 100, false, StockTemplate.Pockets, 1, 0, EconomyTuning.Default);
            var offer = new TradeOffer().AddPlayerGives(defId, 1);
            var evaluation = TradeEvaluator.Evaluate(
                offer,
                TestSupport.Civilian(0),
                TestSupport.Skills(50),
                prices,
                wallet,
                1000);
            Assert.That(evaluation.Refusal, Is.Not.EqualTo(TradeRefusal.CivilianRefusesCategory));
        }

        [Test]
        public void TrustBelowMinusFifty_RefusesAllTrades()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = new NpcWallet("p:7", 100, true, StockTemplate.Grocer, 1, 0, EconomyTuning.Default);
            var offer = new TradeOffer().AddPlayerGives("food_canned", 1);
            var evaluation = TradeEvaluator.Evaluate(
                offer,
                TestSupport.Trader(0, -51, 0, 0),
                TestSupport.Skills(50),
                prices,
                wallet,
                1000);
            Assert.That(evaluation.Refusal, Is.EqualTo(TradeRefusal.TrustTooLow));
        }

        [Test]
        public void Cash_IsRefusedWhenWorthIsBelowFifteenPercent_PlayerPays()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = new NpcWallet("p:7", 100, true, StockTemplate.Grocer, 1, 0, EconomyTuning.Default);
            var offer = new TradeOffer().AddPlayerCash(10);
            var evaluation = TradeEvaluator.Evaluate(
                offer,
                TestSupport.Trader(0.90),
                TestSupport.Skills(50),
                prices,
                wallet,
                1000);
            Assert.That(evaluation.Refusal, Is.EqualTo(TradeRefusal.CashRefused));
        }

        [Test]
        public void Cash_IsRefusedWhenWorthIsBelowFifteenPercent_NpcPays()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = new NpcWallet("p:7", 100, true, StockTemplate.Grocer, 1, 0, EconomyTuning.Default);
            var offer = new TradeOffer().AddNpcCash(10);
            var evaluation = TradeEvaluator.Evaluate(
                offer,
                TestSupport.Trader(0.90),
                TestSupport.Skills(50),
                prices,
                wallet,
                1000);
            Assert.That(evaluation.Refusal, Is.EqualTo(TradeRefusal.CashRefused));
        }

        [Test]
        public void Cash_IsAcceptedWhenWorthStaysAboveTheThreshold()
        {
            var prices = TestSupport.ReferencePrices();
            var wallet = new NpcWallet("p:7", 100, true, StockTemplate.Grocer, 1, 0, EconomyTuning.Default);
            var offer = new TradeOffer().AddPlayerCash(10).AddPlayerGives("food_canned", 1);
            var evaluation = TradeEvaluator.Evaluate(
                offer,
                TestSupport.Trader(0.70),
                TestSupport.Skills(50),
                prices,
                wallet,
                1000);
            Assert.That(evaluation.Refusal, Is.Not.EqualTo(TradeRefusal.CashRefused));
        }
    }
}
