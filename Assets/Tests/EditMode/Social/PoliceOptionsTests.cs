// P2a wanted-police contract: the second options file, the wanted-stars/currency visibility gate,
// noCheck options that never roll, and the pure outcome-event payload (PLAN 5e Roles + outcome event).
using System;
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class PoliceOptionsTests
    {
        private SocialOptionCatalog _options;

        [SetUp]
        public void LoadOptions()
        {
            _options = SocialTestFixtures.LoadAllOptions();
        }

        // Was 9 before P5a: the base file gained the no-roll Trade option, so the merge now holds ten.
        [Test]
        public void MergedCatalogCarriesTheFiveP2OptionsAndFivePoliceOptions()
        {
            Assert.AreEqual(10, _options.Count);
            Assert.AreEqual("Surrender", _options.Get(SocialOptionId.PoliceSurrender).Label);
            Assert.AreEqual("Offer a bribe", _options.Get(SocialOptionId.PoliceBribe).Label);
            Assert.AreEqual("Talk your way out", _options.Get(SocialOptionId.PoliceTalkDown).Label);
            Assert.AreEqual("Intimidate the officer", _options.Get(SocialOptionId.PoliceIntimidate).Label);
            Assert.AreEqual("Run", _options.Get(SocialOptionId.PoliceFlee).Label);
            for (int id = (int)SocialOptionId.PoliceSurrender; id <= (int)SocialOptionId.PoliceFlee; id++)
            {
                SocialOptionDefinition option = _options.Get((SocialOptionId)id);
                Assert.AreEqual(1, option.Roles.Length, "role on " + SocialEnumText.Option(option.Id));
                Assert.AreEqual("police", option.Roles[0]);
            }

            Assert.AreEqual("police_surrender", SocialEnumText.Option(SocialOptionId.PoliceSurrender));
            Assert.AreEqual("police_flee", SocialEnumText.Option(SocialOptionId.PoliceFlee));
            SocialOptionId parsed;
            Assert.IsTrue(SocialEnumText.TryParseOption("police_talk_down", out parsed));
            Assert.AreEqual(SocialOptionId.PoliceTalkDown, parsed);
        }

        [Test]
        public void AuthoredPoliceDataIsCarriedWithoutRenumberingTheOldOptions()
        {
            SocialOptionDefinition bribe = _options.Get(SocialOptionId.PoliceBribe);
            Assert.AreEqual(40, bribe.BaseChance);
            Assert.AreEqual(0.25f, bribe.Skills[0].Weight, 0.0001f);
            Assert.AreEqual(1, bribe.Requirements.MinWantedStars);
            Assert.AreEqual(2, bribe.Requirements.MaxWantedStars);
            Assert.IsTrue(bribe.Requirements.RequiresCurrency);
            Assert.AreEqual(20, TraitDelta(bribe.TraitDeltas, "greedy"));
            Assert.AreEqual(-25, TraitDelta(bribe.TraitDeltas, "pious"));
            Assert.Less(TraitTable.IndexOf("honest"), 0, "honest is not one of our 20 traits");
            Assert.AreEqual(0, TraitDelta(bribe.TraitDeltas, "honest"));

            // The original ids keep their numbers.
            Assert.AreEqual(0, (int)SocialOptionId.Greet);
            Assert.AreEqual(9, (int)SocialOptionId.Threaten);
            Assert.AreEqual(10, (int)SocialOptionId.PoliceSurrender);
            Assert.AreEqual(14, (int)SocialOptionId.PoliceFlee);
            Assert.AreEqual(4, _options.Get(SocialOptionId.Seduce).Order);
        }

        [Test]
        public void SurrenderIsHiddenOutsideOneToThreeStars()
        {
            AssertStars(1, 0, 4, SocialOptionId.PoliceSurrender);
        }

        [Test]
        public void BribeIsHiddenWithoutCurrencyAndOutsideOneToTwoStars()
        {
            SocialOptionDefinition bribe = _options.Get(SocialOptionId.PoliceBribe);
            Assert.AreEqual(SocialLockReason.Hidden, Reason(bribe, 1, false));
            Assert.AreEqual(SocialLockReason.None, Reason(bribe, 1, true));
            Assert.AreEqual(SocialLockReason.None, Reason(bribe, 2, true));
            Assert.AreEqual(SocialLockReason.Hidden, Reason(bribe, 0, true));
            Assert.AreEqual(SocialLockReason.Hidden, Reason(bribe, 3, true));
        }

        [Test]
        public void TalkDownIsHiddenOutsideOneToTwoStars()
        {
            AssertStars(1, 0, 3, SocialOptionId.PoliceTalkDown);
        }

        [Test]
        public void IntimidateIsHiddenOutsideOneStar()
        {
            SocialOptionDefinition option = _options.Get(SocialOptionId.PoliceIntimidate);
            Assert.AreEqual(SocialLockReason.None, Reason(option, 1, false));
            Assert.AreEqual(SocialLockReason.Hidden, Reason(option, 0, false));
            Assert.AreEqual(SocialLockReason.Hidden, Reason(option, 2, false));
        }

        [Test]
        public void FleeIsHiddenOutsideOneToTwoStars()
        {
            AssertStars(1, 0, 3, SocialOptionId.PoliceFlee);
        }

        [Test]
        public void HiddenIsDistinctFromLocked()
        {
            var option = new SocialOptionDefinition
            {
                Id = SocialOptionId.Follow,
                Requirements = new SocialRequirements { MinTrust = 50, MinStage = RelationshipStage.Stranger }
            };
            SocialLockReason locked = Reason(option, 1, false);
            Assert.AreEqual(SocialLockReason.NeedsTrust, locked);
            Assert.IsFalse(SocialOptionAvailability.IsHidden(locked));
            Assert.IsFalse(string.IsNullOrEmpty(SocialOptionAvailability.Describe(locked)));

            SocialLockReason hidden = Reason(_options.Get(SocialOptionId.PoliceFlee), 4, false);
            Assert.IsTrue(SocialOptionAvailability.IsHidden(hidden));
            Assert.IsTrue(string.IsNullOrEmpty(SocialOptionAvailability.Describe(hidden)));
        }

        [Test]
        public void NoCheckOptionsSucceedWithoutConsumingRng()
        {
            var random = new CountingSocialRandom();
            var context = new SocialCheckContext();
            SocialCheckResult result = SocialCheckModel.Resolve(context, _options.Get(SocialOptionId.PoliceSurrender), random);
            Assert.AreEqual(SocialOutcome.Success, result.Outcome);
            Assert.AreEqual(100, result.Chance);
            Assert.AreEqual(0f, result.Roll, 0.000001f);
            Assert.AreEqual(1f, result.Margin01, 0.000001f);
            Assert.AreEqual(0, random.Calls, "noCheck must not draw from the RNG");

            SocialCheckResult flee = SocialCheckModel.Resolve(context, _options.Get(SocialOptionId.PoliceFlee), random);
            Assert.AreEqual(SocialOutcome.Success, flee.Outcome);
            Assert.AreEqual(100, flee.Chance);
            Assert.AreEqual(0, random.Calls);
        }

        [Test]
        public void ACheckedOptionStillConsumesExactlyOneRoll()
        {
            var random = new CountingSocialRandom();
            SocialCheckModel.Resolve(new SocialCheckContext(), _options.Get(SocialOptionId.Follow), random);
            Assert.AreEqual(1, random.Calls);
        }

        [Test]
        public void OutcomeEventDataCarriesThePurePayload()
        {
            var context = new SocialCheckContext();
            SocialOptionDefinition option = _options.Get(SocialOptionId.PoliceSurrender);
            SocialCheckResult result = SocialCheckModel.Resolve(context, option, null);
            SocialOutcomeEventData data = SocialOutcomeEventData.FromCheck("p:1042", 1042, option.Id, result);
            Assert.AreEqual("p:1042", data.NpcKey);
            Assert.AreEqual(1042, data.PersonId);
            Assert.AreEqual("police_surrender", data.OptionId);
            Assert.AreEqual(SocialOutcome.Success, data.Outcome);
            Assert.IsTrue(data.Success);
            Assert.AreEqual(100, data.Chance);
        }

        [Test]
        public void MergeRejectsADuplicateIdAcrossFiles()
        {
            string options = SocialTestFixtures.ReadDialogueFile("options.json");
            Assert.Throws<FormatException>(() => SocialOptionCatalog.Merge(options, options));
            string police = SocialTestFixtures.ReadDialogueFile("options.police.json");
            Assert.Throws<FormatException>(() => SocialOptionCatalog.Merge(police, police));
        }

        private void AssertStars(int min, int below, int above, SocialOptionId id)
        {
            SocialOptionDefinition option = _options.Get(id);
            for (int stars = min; stars <= above - 1; stars++)
            {
                Assert.AreEqual(SocialLockReason.None, Reason(option, stars, false), "stars " + stars);
            }

            Assert.AreEqual(SocialLockReason.Hidden, Reason(option, below, false), "below " + below);
            Assert.AreEqual(SocialLockReason.Hidden, Reason(option, above, false), "above " + above);
        }

        private static SocialLockReason Reason(SocialOptionDefinition option, int wantedStars, bool hasCurrency)
        {
            var state = new NpcSocialState();
            var context = new SocialCheckContext
            {
                SquadHasRoom = true,
                WantedStars = wantedStars,
                HasCurrency = hasCurrency
            };
            return SocialOptionAvailability.Check(context, null, state, option);
        }

        private static int TraitDelta(SocialTraitDelta[] deltas, string trait)
        {
            int index = TraitTable.IndexOf(trait);
            for (int i = 0; i < deltas.Length; i++)
            {
                if (deltas[i].TraitIndex == index && index >= 0)
                {
                    return deltas[i].Delta;
                }
            }

            return 0;
        }
    }
}
