// P5a: the shipped Trade option (no roll, Trade effect, no XP/standing/cooldown), its refusal -> line
// mapping and the corpus cells those refusal lines come from.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Economy;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class TradeOptionTests
    {
        [Test]
        public void TradeLoadsAsANoCheckOptionWithTheTradeEffect()
        {
            SocialOptionCatalog options = SocialTestFixtures.LoadOptions();
            SocialOptionDefinition trade = options.Get(SocialOptionId.Trade);

            Assert.AreEqual("Trade", trade.Label);
            Assert.IsTrue(trade.NoCheck, "trade must not roll");
            Assert.AreEqual(0, trade.Requirements.CooldownDays, "no cooldown");
            Assert.AreEqual(-100, trade.Requirements.MinTrust);

            SocialConsequence accept = trade.ConsequenceFor(SocialOutcome.Success);
            Assert.AreEqual(SocialEffect.Trade, accept.Effect);
            Assert.AreEqual(0, accept.Xp.Length, "no XP");
            Assert.AreEqual(0, accept.StateDeltas.Length, "no state change");
            Assert.AreEqual(0, accept.StandingDelta, "no standing");

            var random = new CountingSocialRandom();
            SocialCheckResult result = SocialCheckModel.Resolve(
                SocialTestFixtures.GoldenContext(SocialTestFixtures.ProfileNamed("Dale")), trade, random);
            Assert.AreEqual(SocialOutcome.Success, result.Outcome);
            Assert.AreEqual(0, random.Calls, "a no-check option must not draw RNG");
        }

        [Test]
        public void EveryTradeRefusalValueMapsToALineCategory()
        {
            var seen = new HashSet<LineOutcome>();
            foreach (TradeRefusal refusal in Enum.GetValues(typeof(TradeRefusal)))
            {
                LineOutcome line = TradeRefusalLines.LineFor(refusal);
                Assert.IsTrue(line == LineOutcome.Refuse || line == LineOutcome.Angry,
                    refusal + " mapped outside the trade refusal cells: " + line);
                seen.Add(line);
            }

            Assert.AreEqual(2, seen.Count, "both refusal cells are reachable");
            Assert.AreNotEqual(
                TradeRefusalLines.LineFor(TradeRefusal.NoNpc),
                TradeRefusalLines.LineFor(TradeRefusal.TrustTooLow),
                "TrustTooLow must not read as the generic decline");
            Assert.AreEqual(LineOutcome.Refuse, TradeRefusalLines.LineFor(TradeRefusal.NoNpc));
            Assert.AreEqual(LineOutcome.Refuse, TradeRefusalLines.LineFor(TradeRefusal.InvalidOffer));
            Assert.AreEqual(LineOutcome.Refuse, TradeRefusalLines.LineFor(TradeRefusal.WrongMode));
        }

        [Test]
        public void EveryTradeRefusalCellCarriesTheValidatorMinimumLines()
        {
            DialogueLineLibrary lines =
                DialogueLineLibrary.Parse(SocialTestFixtures.ReadDialogueFile("lines.json"));

            var cells = new HashSet<LineOutcome>();
            foreach (TradeRefusal refusal in Enum.GetValues(typeof(TradeRefusal)))
            {
                LineOutcome line = TradeRefusalLines.LineFor(refusal);
                if (line != LineOutcome.Open)
                {
                    cells.Add(line);
                }
            }

            foreach (LineOutcome cell in cells)
            {
                int count = lines.CellCount(SocialOptionId.Trade, cell);
                Assert.GreaterOrEqual(count, 12,
                    "trade." + SocialEnumText.LineOutcomeText(cell) + " has " + count +
                    " lines, validator minimum is 12");
            }

            Assert.GreaterOrEqual(lines.CellCount(SocialOptionId.Trade, LineOutcome.Open), 1,
                "a brief trade open line exists");
        }

        [Test]
        public void TradeIsOfferedAndUnlockedForAStranger()
        {
            Assert.IsTrue(SocialOptionOffering.IsOffered(SocialOptionId.Trade));
            Assert.IsFalse(SocialOptionOffering.IsOffered(SocialOptionId.Info),
                "info is not a panel option at this HEAD");

            SocialOptionCatalog options = SocialTestFixtures.LoadOptions();
            NpcProfile dale = SocialTestFixtures.ProfileNamed("Dale");
            NpcSocialState state = SocialTestFixtures.StateFor(dale);
            SocialCheckContext context = SocialCheckContext.Create(dale, state, 0);

            Assert.AreEqual(SocialLockReason.None,
                SocialOptionAvailability.Check(context, dale, state, options.Get(SocialOptionId.Trade)));
        }
    }
}
