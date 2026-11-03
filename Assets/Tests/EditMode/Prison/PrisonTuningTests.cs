// Scope: asserts every shipped default in PrisonTuning.
using NUnit.Framework;

namespace Zombera.Prison.Tests
{
    /// <summary>Default tuning values are a contract; a change here changes saved-game behaviour.</summary>
    public sealed class PrisonTuningTests
    {
        [Test]
        public void EscapeDefaults_MatchBrief()
        {
            var t = new PrisonTuning();
            Assert.That(t.BaseAttemptPerHour, Is.EqualTo(0.04f));
            Assert.That(t.RestraintFactor.Length, Is.EqualTo(4));
            Assert.That(t.RestraintFactor[0], Is.EqualTo(1.0f));
            Assert.That(t.RestraintFactor[1], Is.EqualTo(0.5f));
            Assert.That(t.RestraintFactor[2], Is.EqualTo(0.25f));
            Assert.That(t.RestraintFactor[3], Is.EqualTo(0.08f));
            Assert.That(t.CoverageWeight, Is.EqualTo(0.85f));
            Assert.That(t.MaxAttemptPerHour, Is.EqualTo(0.5f));
            Assert.That(t.LowHpThreshold, Is.EqualTo(0.3f));
            Assert.That(t.LowHpAttemptFactor, Is.EqualTo(0.5f));
            Assert.That(t.CooldownHours, Is.EqualTo(24f));
            Assert.That(t.BreakBase, Is.EqualTo(0.8f));
            Assert.That(t.BreakPerQuality, Is.EqualTo(0.2f));
            Assert.That(t.FailedBreakMoodLoss, Is.EqualTo(0.1f));
            Assert.That(t.FailedBreakResistanceGain, Is.EqualTo(5f));
        }

        [Test]
        public void CustodyDefaults_MatchBrief()
        {
            var t = new PrisonTuning();
            Assert.That(t.HungerPerHour, Is.EqualTo(1f / 72f));
            Assert.That(t.StarvingHpLossPerHour, Is.EqualTo(0.02f));
            Assert.That(t.StarveResistanceThreshold, Is.EqualTo(0.7f));
            Assert.That(t.StarveResistanceMultiplier, Is.EqualTo(1.5f));
            Assert.That(t.InjuryHealPerFedDay, Is.EqualTo(0.01f));
            Assert.That(t.MoodDriftPerHour, Is.EqualTo(0.02f));
            Assert.That(t.ResistanceDecayBasePerDay, Is.EqualTo(0.5f));
            Assert.That(t.ResistanceDecayLowMoodPerDay, Is.EqualTo(2f));
        }

        [Test]
        public void TalkDefaults_MatchBrief()
        {
            var t = new PrisonTuning();
            Assert.That(t.TalkBaseChance, Is.EqualTo(0.35f));
            Assert.That(t.TalkMinChance, Is.EqualTo(0.05f));
            Assert.That(t.TalkMaxChance, Is.EqualTo(0.9f));
            Assert.That(t.TalkSuccessBase, Is.EqualTo(4f));
            Assert.That(t.TalkSuccessPerSkill, Is.EqualTo(0.06f));
            Assert.That(t.TalkFailDrop, Is.EqualTo(2f));
            Assert.That(t.TalkBackfireShareOfFails, Is.EqualTo(0.1f));
            Assert.That(t.TalkBackfireGain, Is.EqualTo(5f));
            Assert.That(t.TalkSuccessMoodGain, Is.EqualTo(0.05f));
        }

        [Test]
        public void JoinAndCatchDefaults_MatchBrief()
        {
            var t = new PrisonTuning();
            Assert.That(t.JoinMaxResistance, Is.EqualTo(5f));
            Assert.That(t.JoinMinMood, Is.EqualTo(0.3f));
            Assert.That(t.JoinMaxHunger, Is.EqualTo(0.7f));
            Assert.That(t.CatchBase, Is.EqualTo(0.5f));
            Assert.That(t.CatchMin, Is.EqualTo(0.05f));
            Assert.That(t.CatchMax, Is.EqualTo(0.95f));
            Assert.That(t.OffscreenCatchPerGuard, Is.EqualTo(0.7f));
            Assert.That(t.CampPassiveDailyChance, Is.EqualTo(0.05f));
            Assert.That(t.CampUnderAttackMultiplier, Is.EqualTo(2f));
        }

        [Test]
        public void LabourRescueAndCarryDefaults_MatchBrief()
        {
            var t = new PrisonTuning();
            Assert.That(t.LabourWorkMultiplier, Is.EqualTo(0.6f));
            Assert.That(t.LabourMoodLossPerDay, Is.EqualTo(0.05f));
            Assert.That(t.LabourResistanceDropPerFedDay, Is.EqualTo(1f));
            Assert.That(t.LabourRestraint, Is.EqualTo(RestraintQuality.Q1));
            Assert.That(t.RescueBasePerDay, Is.EqualTo(0.03f));
            Assert.That(t.RescueRankMultiplier.Length, Is.EqualTo(4));
            Assert.That(t.RescueRankMultiplier[0], Is.EqualTo(1f));
            Assert.That(t.RescueRankMultiplier[1], Is.EqualTo(3f));
            Assert.That(t.RescueRankMultiplier[2], Is.EqualTo(5f));
            Assert.That(t.RescueRankMultiplier[3], Is.EqualTo(10f));
            Assert.That(t.RescueEscapeeMultiplier, Is.EqualTo(2f));
            Assert.That(t.RescueFullDistance, Is.EqualTo(2000f));
            Assert.That(t.RescueDaysPerStep, Is.EqualTo(0.1f));
            Assert.That(t.RescueDaysFactorMax, Is.EqualTo(2f));
            Assert.That(t.RescueMaxPerDay, Is.EqualTo(0.95f));
            Assert.That(t.BodyKg, Is.EqualTo(70f));
            Assert.That(t.CarrySpeedFactor, Is.EqualTo(0.6f));
            Assert.That(t.CarryMinSpeedFactor, Is.EqualTo(0.2f));
        }
    }
}
