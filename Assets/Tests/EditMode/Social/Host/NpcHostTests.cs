// Scope: P2 host seams that are pure enough to assert without a scene - mapping, dispatch, save round-trip.
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Factions;
using Zombera.Social;

namespace Zombera.Tests.Social.Host
{
    public sealed class NpcHostTests
    {
        private static NpcProfile StubProfile()
        {
            var profile = NpcProfileJson.Read(
                "{\"schemaVersion\":1,\"npcKey\":\"s:abc\",\"seedSource\":\"survivor\",\"firstName\":\"Dale\"," +
                "\"lastName\":\"Fenwick\",\"age\":52,\"sex\":\"male\",\"occupation\":\"clerk\"," +
                "\"traits\":[\"greedy\",\"suspicious\",\"proud\"],\"wealth\":63,\"cash\":6800," +
                "\"baseStats\":{\"trust\":-30,\"fear\":35,\"mood\":-15,\"hunger\":25,\"attraction\":5}," +
                "\"romanceOpen\":false,\"faction\":\"survivors\",\"homePlace\":\"Alder Street, Deadspring\"}");
            profile.EnsureCollections();
            return profile;
        }

        [Test]
        public void ContextBuilder_MapsStateAndFactionLabels()
        {
            var profile = StubProfile();
            var state = NpcSocialState.CreateDefault(profile.Key, profile);
            var context = SocialCheckContext.Create(profile, state, 2);

            Assert.AreEqual(-30, context.Trust);
            Assert.AreEqual(35, context.Fear);
            Assert.AreEqual(25 + SocialTuning.HungerPerDay * 2, context.Hunger);
            Assert.AreEqual(0, context.RelationshipStage);
            Assert.AreEqual(FactionIds.SurvivorNeutral, SocialContextBuilder.FactionIdFor(profile));
            Assert.AreEqual(FactionIds.BanditRaiders, SocialContextBuilder.FactionIdFor(new NpcProfile { Faction = "raiders" }));
            Assert.AreEqual(string.Empty, SocialContextBuilder.FactionIdFor(new NpcProfile { Faction = "militia" }));
            // FactionId outranks the legacy label, and the obsolete police id folds into Government.
            Assert.AreEqual(FactionIds.Government, SocialContextBuilder.FactionIdFor(new NpcProfile { Faction = "raiders", FactionId = FactionIds.LawPolice }));
            Assert.AreEqual(FactionIds.SettlementIronhaven, SocialContextBuilder.FactionIdFor(new NpcProfile { FactionId = FactionIds.SettlementIronhaven }));
        }

        [Test]
        public void EffectExecutor_DispatchesSkillsToTheirStatKeys()
        {
            Assert.AreEqual(UnitStatKey.Leadership, SocialEffectExecutor.StatKeyFor(SocialSkillId.Leadership));
            Assert.AreEqual(UnitStatKey.Negotiation, SocialEffectExecutor.StatKeyFor(SocialSkillId.Negotiation));
            // TODO(skills-patch): Charm and Intimidation have no UnitStatKey yet; the interim mapping is asserted here.
            Assert.AreEqual(UnitStatKey.Negotiation, SocialEffectExecutor.StatKeyFor(SocialSkillId.Charm));
            Assert.AreEqual(UnitStatKey.Strength, SocialEffectExecutor.StatKeyFor(SocialSkillId.Intimidation));

            var cash = new NullSocialCashService();
            Assert.IsFalse(cash.HasCurrency(null), "currency stays pending until money-trade lands");
            Assert.AreEqual(0, cash.CashOf(null));
            Assert.AreEqual(-1, cash.NpcCashOf("s:abc"), "-1 means the profile's generated cash is used");
            Assert.IsFalse(cash.TryGiveFromNpc("s:abc", 5, null, out var given));
            Assert.AreEqual(0, given);
            Assert.IsFalse(cash.TryPayToNpc(null, "s:abc", 5, out var paid));
            Assert.AreEqual(0, paid);
        }

        [Test]
        public void BegAmountUsesTheLiveNpcWalletWhenProvided()
        {
            var profile = new NpcProfile { Cash = 100 };
            var result = new SocialCheckResult { Outcome = SocialOutcome.Success, Margin01 = 0.5f };

            var fromProfile = SocialConsequenceApplier.ComputeBegAmount(profile, result);
            var fromWallet = SocialConsequenceApplier.ComputeBegAmount(profile, result, 800);

            Assert.AreEqual(fromProfile, SocialConsequenceApplier.ComputeBegAmount(profile, result, -1));
            Assert.AreEqual(52, fromWallet, "3% + 7% x margin of an 800 cash wallet");
        }

        [Test]
        public void StateStore_JsonRoundTrip()
        {
            var source = new NpcSocialStateStore();
            NpcKey.TryParse("a:marisol_vance", out var key);
            var state = source.GetOrCreate(key, StubProfile());
            state.Trust = 42;
            state.Fear = 7;
            state.Stage = RelationshipStage.Friendly;
            state.TimesTalked = 3;
            state.KnownName = true;
            state.LastBegDay = 4;

            var target = new NpcSocialStateStore();
            Assert.IsTrue(target.Restore(source.Capture(), out var error), error);
            Assert.IsTrue(target.TryGet(key, out var restored));
            Assert.AreEqual(42, restored.Trust);
            Assert.AreEqual(7, restored.Fear);
            Assert.AreEqual(RelationshipStage.Friendly, restored.Stage);
            Assert.AreEqual(3, restored.TimesTalked);
            Assert.AreEqual(4, restored.LastBegDay);
            Assert.IsTrue(restored.KnownName);
        }

        [Test]
        public void StateStore_RoundTripKeepsLastContactDayAndAnnoyance()
        {
            var source = new NpcSocialStateStore();
            NpcKey.TryParse("a:last_contact", out var key);
            var state = source.GetOrCreate(key, StubProfile());
            state.LastContactDay = 12;
            state.Annoyance = 9;

            var target = new NpcSocialStateStore();
            Assert.IsTrue(target.Restore(source.Capture(), out var error), error);
            Assert.IsTrue(target.TryGet(key, out var restored));
            Assert.AreEqual(12, restored.LastContactDay);
            Assert.AreEqual(9, restored.Annoyance);
        }

        [Test]
        public void StateStore_LegacyBlobWithoutLastContactDayLoadsMinusOne()
        {
            // Exactly what the pre-lastContactDay store wrote: one touched entry, no lastContactDay.
            const string legacy =
                "{\"schemaVersion\":1,\"touched\":[{\"npcKey\":\"a:legacy\",\"trust\":5,\"fear\":1,\"mood\":2," +
                "\"attraction\":3,\"relationshipStage\":\"Friendly\",\"followerUntilGameHour\":0," +
                "\"lastBegDay\":-1,\"lastRecruitAskDay\":-1,\"lastSeduceDay\":-1,\"refusedRecruitUntilDay\":-1," +
                "\"annoyance\":8,\"timesTalked\":2,\"seduceSuccesses\":0,\"knownName\":false}]}";

            NpcKey.TryParse("a:legacy", out var key);
            var store = new NpcSocialStateStore();
            Assert.IsTrue(store.Restore(legacy, out var error), error);
            Assert.IsTrue(store.TryGet(key, out var restored));
            Assert.AreEqual(-1, restored.LastContactDay);
            Assert.AreEqual(8, restored.Annoyance);
            Assert.AreEqual(RelationshipStage.Friendly, restored.Stage);
        }

        [Test]
        public void OldSave_WithoutNpcSocialState_Loads()
        {
            var save = new GameSaveData();
            Assert.IsTrue(string.IsNullOrEmpty(save.npcSocialState));

            var store = new NpcSocialStateStore();
            Assert.IsTrue(store.Restore(save.npcSocialState, out var error), error);
            Assert.AreEqual(0, store.Count);

            // A member entry from before P2 has both new fields null; the bridge must be a no-op, not throw.
            var member = new SquadMemberSaveData();
            Assert.IsNull(member.npcKey);
            Assert.IsNull(member.npcProfileJson);
            NpcMemberSaveBridge.Apply(null, member);
            NpcMemberSaveBridge.Capture(null, member);
        }
    }
}
