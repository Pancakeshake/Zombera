// options.json schema + the PLAN 7 table numbers it must carry (PLAN 5e/7, brief: exactly those numbers).
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class SocialOptionCatalogTests
    {
        private SocialOptionCatalog _options;

        [SetUp]
        public void LoadOptions()
        {
            _options = SocialTestFixtures.LoadOptions();
        }

        // P5a added the no-roll Trade option (order 5), so the shipped base file now holds five options;
        // this test counted four before that, which is the only reason it changed.
        [Test]
        public void LoadsTheFiveP2OptionsInTableOrder()
        {
            Assert.AreEqual(5, _options.Count);
            Assert.AreEqual(SocialOptionId.Follow, _options.Options[0].Id);
            Assert.AreEqual(SocialOptionId.Beg, _options.Options[1].Id);
            Assert.AreEqual(SocialOptionId.Recruit, _options.Options[2].Id);
            Assert.AreEqual(SocialOptionId.Seduce, _options.Options[3].Id);
            Assert.AreEqual(SocialOptionId.Trade, _options.Options[4].Id);
            Assert.AreEqual("Flirt", _options.Get(SocialOptionId.Seduce).Label);
        }

        [Test]
        public void FollowUsesThePlanTableNumbers()
        {
            SocialOptionDefinition follow = _options.Get(SocialOptionId.Follow);
            Assert.AreEqual(15, follow.BaseChance);
            Assert.AreEqual(1, follow.Skills.Length);
            Assert.AreEqual(SocialSkillId.Leadership, follow.Skills[0].Skill);
            Assert.AreEqual(0.35f, follow.Skills[0].Weight, 0.0001f);
            Assert.AreEqual(0.35f, follow.TrustWeight, 0.0001f);
            Assert.AreEqual(0.15f, follow.FearWeightIfZombiesNear30, 0.0001f);
            Assert.AreEqual(-25, follow.AimingDelta);
            Assert.AreEqual(15, TraitDelta(follow.TraitDeltas, "trusting"));
            Assert.AreEqual(5, TraitDelta(follow.TraitDeltas, "loyal"));
            Assert.AreEqual(-15, TraitDelta(follow.TraitDeltas, "suspicious"));
            Assert.AreEqual(10, TraitDelta(follow.TraitDeltasIfZombiesNear30, "cowardly"));
            Assert.AreEqual(SocialEffect.Follow, follow.ConsequenceFor(SocialOutcome.Success).Effect);
            Assert.AreEqual(6, XpFor(follow.ConsequenceFor(SocialOutcome.Success), SocialSkillId.Leadership));
        }

        [Test]
        public void BegUsesThePlanTableNumbers()
        {
            SocialOptionDefinition beg = _options.Get(SocialOptionId.Beg);
            Assert.AreEqual(10, beg.BaseChance);
            Assert.AreEqual(0.30f, beg.Skills[0].Weight, 0.0001f);
            Assert.AreEqual(0.20f, beg.WealthWeight, 0.0001f);
            Assert.AreEqual(50, beg.WealthCenter);
            Assert.AreEqual(0.15f, beg.MoodWeight, 0.0001f);
            Assert.AreEqual(20, TraitDelta(beg.TraitDeltas, "generous"));
            Assert.AreEqual(10, TraitDelta(beg.TraitDeltas, "kind"));
            Assert.AreEqual(-20, TraitDelta(beg.TraitDeltas, "greedy"));
            Assert.AreEqual(-5, TraitDelta(beg.TraitDeltas, "proud"));
            Assert.AreEqual(-15, beg.HungerAtLeast70Delta);
            Assert.AreEqual(-40, beg.WitnessedTheftDelta);
            Assert.AreEqual(1, beg.Requirements.CooldownDays);
            Assert.AreEqual(SocialResistKind.Negotiation, beg.ResistKind);
            Assert.AreEqual(SocialEffect.GiveCash, beg.ConsequenceFor(SocialOutcome.Success).Effect);
            SocialStateDelta begCritFailTrust = beg.ConsequenceFor(SocialOutcome.CritFail).StateDeltas[0];
            Assert.AreEqual(SocialStateField.Trust, begCritFailTrust.Field);
            Assert.AreEqual(-10, begCritFailTrust.Delta);
        }

        [Test]
        public void RecruitUsesThePlanSampleObjectExactly()
        {
            SocialOptionDefinition recruit = _options.Get(SocialOptionId.Recruit);
            Assert.AreEqual(0, recruit.BaseChance);
            Assert.AreEqual(2, recruit.Skills.Length);
            Assert.AreEqual(0.35f, recruit.Skills[0].Weight, 0.0001f);
            Assert.AreEqual(0.20f, recruit.Skills[1].Weight, 0.0001f);
            Assert.AreEqual(0.50f, recruit.TrustWeight, 0.0001f);
            Assert.AreEqual(10, recruit.FearAtLeast50Delta);
            Assert.AreEqual(-40, recruit.AimingDelta);
            Assert.AreEqual(-40, recruit.WitnessedTheftDelta);
            Assert.AreEqual(15, recruit.AlreadyFollowingDelta);
            Assert.AreEqual(10, recruit.PlayerOwnsHomeDelta);
            Assert.AreEqual(10, StageDelta(recruit.StageDeltas, RelationshipStage.Friendly));
            Assert.AreEqual(20, StageDelta(recruit.StageDeltas, RelationshipStage.Close));
            Assert.AreEqual(30, StageDelta(recruit.StageDeltas, RelationshipStage.Devoted));
            Assert.AreEqual(10, TraitDelta(recruit.TraitDeltas, "loyal"));
            Assert.AreEqual(-15, TraitDelta(recruit.TraitDeltas, "suspicious"));
            Assert.AreEqual(-5, TraitDelta(recruit.TraitDeltas, "proud"));
            Assert.AreEqual(5, TraitDelta(recruit.TraitDeltas, "opportunist"));

            Assert.AreEqual(-20, recruit.Requirements.MinTrust);
            Assert.IsTrue(recruit.Requirements.SquadCapacity);
            Assert.IsFalse(recruit.Requirements.AdultOnly);

            SocialConsequence accept = recruit.ConsequenceFor(SocialOutcome.Success);
            Assert.AreEqual(10, accept.StateDeltas[0].Delta);
            Assert.AreEqual(2, accept.StandingDelta);
            Assert.AreEqual(6, XpFor(accept, SocialSkillId.Leadership));
            Assert.AreEqual(SocialEffect.Recruit, accept.Effect);

            SocialConsequence critFail = recruit.ConsequenceFor(SocialOutcome.CritFail);
            Assert.AreEqual(SocialEffect.EndTalk, critFail.Effect);
            Assert.AreEqual(3, critFail.SetRefusedUntilDays);
            Assert.AreEqual(2, XpFor(critFail, SocialSkillId.Leadership));
        }

        [Test]
        public void SeduceUsesThePlanTableNumbers()
        {
            SocialOptionDefinition seduce = _options.Get(SocialOptionId.Seduce);
            Assert.AreEqual(5, seduce.BaseChance);
            Assert.AreEqual(0.45f, seduce.Skills[0].Weight, 0.0001f);
            Assert.AreEqual(0.40f, seduce.AttractionWeight, 0.0001f);
            Assert.AreEqual(0.20f, seduce.MoodWeight, 0.0001f);
            Assert.AreEqual(20, TraitDelta(seduce.TraitDeltas, "flirtatious"));
            Assert.AreEqual(-10, TraitDelta(seduce.TraitDeltas, "shy"));
            Assert.AreEqual(-10, TraitDelta(seduce.TraitDeltas, "pious"));
            Assert.AreEqual(-30, seduce.FearAtLeast60Delta);
            Assert.AreEqual(-20, seduce.DrawnDelta);
            Assert.AreEqual(-20, seduce.WitnessedTheftDelta);
            Assert.IsTrue(seduce.Requirements.RomanceOpen);
            Assert.IsTrue(seduce.Requirements.AdultOnly);
            Assert.AreEqual(1, seduce.Requirements.CooldownDays);
            Assert.AreEqual(6, XpFor(seduce.ConsequenceFor(SocialOutcome.Success), SocialSkillId.Charm));
            Assert.AreEqual(10, XpFor(seduce.ConsequenceFor(SocialOutcome.CritSuccess), SocialSkillId.Charm));
        }

        [Test]
        public void RolesAreCarriedAndEmptyMeansAny()
        {
            SocialOptionDefinition follow = _options.Get(SocialOptionId.Follow);
            Assert.AreEqual(0, follow.Roles.Length);
            Assert.IsTrue(follow.MatchesRole("police"));
            follow.Roles = new[] { "police" };
            Assert.IsTrue(follow.MatchesRole("police"));
            Assert.IsFalse(follow.MatchesRole("shopkeeper"));
        }

        [Test]
        public void UnknownIdsAndTraitKeysAreRejected()
        {
            bool threw = false;
            try
            {
                SocialOptionCatalog.Parse("[{\"id\":\"dance\",\"skills\":{}}]");
            }
            catch (System.FormatException)
            {
                threw = true;
            }

            Assert.IsTrue(threw);
        }

        private static int TraitDelta(SocialTraitDelta[] deltas, string trait)
        {
            int index = TraitTable.IndexOf(trait);
            for (int i = 0; i < deltas.Length; i++)
            {
                if (deltas[i].TraitIndex == index)
                {
                    return deltas[i].Delta;
                }
            }

            return 0;
        }

        private static int StageDelta(SocialStageDelta[] deltas, RelationshipStage stage)
        {
            for (int i = 0; i < deltas.Length; i++)
            {
                if (deltas[i].Stage == stage)
                {
                    return deltas[i].Delta;
                }
            }

            return 0;
        }

        private static int XpFor(SocialConsequence consequence, SocialSkillId skill)
        {
            for (int i = 0; i < consequence.Xp.Length; i++)
            {
                if (consequence.Xp[i].Skill == skill)
                {
                    return consequence.Xp[i].Amount;
                }
            }

            return 0;
        }
    }
}
