// Scope: talk chance and outcome, join gate, and the tier starting-resistance table.
using NUnit.Framework;

namespace Zombera.Prison.Tests
{
    /// <summary>Recruitment talks and starting resistance.</summary>
    public sealed class TalkRulesTests
    {
        private static PrisonerRecord Prisoner(float resistance)
        {
            return new PrisonerRecord
            {
                Key = PrisonerKey.Person(1),
                Resistance = resistance,
                Mood01 = 0.5f,
                Hunger01 = 0f,
                HpFraction = 1f,
                Awake = true
            };
        }

        [Test]
        public void TalkChance_RisesWithSkillAndFallsWithResistance()
        {
            var t = new PrisonTuning();
            Assert.That(PrisonRules.TalkSuccessChance(50, 50f, t), Is.EqualTo(0.35f).Within(1e-6f));
            Assert.That(PrisonRules.TalkSuccessChance(25, 50f, t), Is.EqualTo(0.10f).Within(1e-6f));
        }

        [Test]
        public void TalkChance_ClampsToFloorAndCeiling()
        {
            var t = new PrisonTuning();
            Assert.That(PrisonRules.TalkSuccessChance(0, 200f, t), Is.EqualTo(0.05f).Within(1e-6f));
            Assert.That(PrisonRules.TalkSuccessChance(200, 0f, t), Is.EqualTo(0.9f).Within(1e-6f));
        }

        [Test]
        public void Success_DropsResistanceByBasePlusSkillAndRaisesMood()
        {
            var t = new PrisonTuning();
            var r = Prisoner(50f);
            var outcome = PrisonRules.ResolveTalk(ref r, 50, t, new ScriptedRandom(0f));

            Assert.That(outcome, Is.EqualTo(TalkOutcome.Success));
            Assert.That(r.Resistance, Is.EqualTo(43f).Within(1e-4f));
            Assert.That(r.Mood01, Is.EqualTo(0.55f).Within(1e-6f));
        }

        [Test]
        public void Fail_DropsResistanceByTwo()
        {
            var t = new PrisonTuning();
            var r = Prisoner(50f);
            var outcome = PrisonRules.ResolveTalk(ref r, 50, t, new ScriptedRandom(0.99f, 0.99f));

            Assert.That(outcome, Is.EqualTo(TalkOutcome.Fail));
            Assert.That(r.Resistance, Is.EqualTo(48f).Within(1e-4f));
        }

        [Test]
        public void Backfire_RaisesResistanceByFive()
        {
            var t = new PrisonTuning();
            var r = Prisoner(50f);
            var outcome = PrisonRules.ResolveTalk(ref r, 50, t, new ScriptedRandom(0.99f, 0f));

            Assert.That(outcome, Is.EqualTo(TalkOutcome.Backfire));
            Assert.That(r.Resistance, Is.EqualTo(55f).Within(1e-4f));
        }

        [Test]
        public void Resistance_ClampsToZeroAndHundred()
        {
            var t = new PrisonTuning();
            var low = Prisoner(1f);
            PrisonRules.ResolveTalk(ref low, 100, t, new ScriptedRandom(0f));
            Assert.That(low.Resistance, Is.EqualTo(0f));

            var high = Prisoner(99f);
            PrisonRules.ResolveTalk(ref high, 50, t, new ScriptedRandom(0.99f, 0f));
            Assert.That(high.Resistance, Is.EqualTo(100f));
        }

        [Test]
        public void Success_ClampsMoodAtOne()
        {
            var t = new PrisonTuning();
            var r = Prisoner(50f);
            r.Mood01 = 0.98f;
            PrisonRules.ResolveTalk(ref r, 50, t, new ScriptedRandom(0f));
            Assert.That(r.Mood01, Is.EqualTo(1f));
        }

        [Test]
        public void JoinGate_RequiresAllThreeThresholds()
        {
            var t = new PrisonTuning();
            var r = Prisoner(5f);
            r.Mood01 = 0.3f;
            r.Hunger01 = 0.69f;
            Assert.That(PrisonRules.CanOfferJoin(r, t), Is.True);

            r.Resistance = 5.01f;
            Assert.That(PrisonRules.CanOfferJoin(r, t), Is.False);

            r.Resistance = 5f;
            r.Mood01 = 0.29f;
            Assert.That(PrisonRules.CanOfferJoin(r, t), Is.False);

            r.Mood01 = 0.3f;
            r.Hunger01 = 0.7f;
            Assert.That(PrisonRules.CanOfferJoin(r, t), Is.False);
        }

        [Test]
        public void StartingResistance_Table()
        {
            Assert.That(PrisonRules.StartingResistance("bandit.amateur", PrisonRank.RankAndFile, 0f), Is.EqualTo(20f));
            Assert.That(PrisonRules.StartingResistance("bandit.thug", PrisonRank.RankAndFile, 0f), Is.EqualTo(35f));
            Assert.That(PrisonRules.StartingResistance("bandit.raider", PrisonRank.RankAndFile, 0f), Is.EqualTo(50f));
            Assert.That(PrisonRules.StartingResistance("survivor.deserter", PrisonRank.RankAndFile, 0f), Is.EqualTo(30f));
            Assert.That(PrisonRules.StartingResistance("survivor.group", PrisonRank.RankAndFile, 0f), Is.EqualTo(15f));
            Assert.That(PrisonRules.StartingResistance("ironhaven.resident", PrisonRank.RankAndFile, 0f), Is.EqualTo(15f));
            Assert.That(PrisonRules.StartingResistance("civilian", PrisonRank.RankAndFile, 0f), Is.EqualTo(15f));
            Assert.That(PrisonRules.StartingResistance("ironhaven.guard", PrisonRank.RankAndFile, 0f), Is.EqualTo(45f));
            Assert.That(PrisonRules.StartingResistance("police.officer", PrisonRank.RankAndFile, 0f), Is.EqualTo(55f));
        }

        [Test]
        public void StartingResistance_UnknownNullOrTrait()
        {
            Assert.That(PrisonRules.StartingResistance("bandit.unknown", PrisonRank.RankAndFile, 0f), Is.EqualTo(40f));
            Assert.That(PrisonRules.StartingResistance(null, PrisonRank.RankAndFile, 0f), Is.EqualTo(40f));
            Assert.That(PrisonRules.StartingResistance("bandit.amateur", PrisonRank.RankAndFile, 7.5f), Is.EqualTo(27.5f));
        }

        [Test]
        public void StartingResistance_RankAndClamp()
        {
            Assert.That(PrisonRules.StartingResistance("bandit.amateur", PrisonRank.Lieutenant, 0f), Is.EqualTo(45f));
            Assert.That(PrisonRules.StartingResistance("bandit.amateur", PrisonRank.Leader, 0f), Is.EqualTo(45f));
            Assert.That(PrisonRules.StartingResistance("police.officer", PrisonRank.Leader, 30f), Is.EqualTo(100f));
            Assert.That(PrisonRules.StartingResistance("civilian", PrisonRank.RankAndFile, -100f), Is.EqualTo(0f));
        }
    }
}
