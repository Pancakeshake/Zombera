using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Logic.StatsDamage
{
    /// <summary>
    ///     The public XP entry points in UnitStats.Activities. Each trigger pays its serialized rate
    ///     (Constitution 0.02 per damage point, Strength 8 per rep, Medical 0.08 per heal point), and
    ///     non-positive work awards nothing.
    /// </summary>
    public sealed class ActivityXpTests
    {
        [Test]
        public void RecordDamageTaken_PaysConstitutionPerDamagePoint()
        {
            var stats = UnitFactory.NewStats();

            stats.RecordDamageTaken(50f);

            Assert.That(stats.GetStatExperience(UnitStatKey.Constitution),
                Is.EqualTo(1f).Within(0.0001f), "50 points * 0.02");
        }

        [Test]
        public void RecordDamageTaken_IgnoresNonPositiveDamage()
        {
            var stats = UnitFactory.NewStats();

            stats.RecordDamageTaken(0f);
            stats.RecordDamageTaken(-50f);

            Assert.That(stats.GetStatExperience(UnitStatKey.Constitution), Is.EqualTo(0f));
        }

        [Test]
        public void RecordWeightTrainingRep_ClampsIntensityToTheTenPercentFloor()
        {
            var stats = UnitFactory.NewStats();

            stats.RecordWeightTrainingRep(0.05f);

            Assert.That(stats.GetStatExperience(UnitStatKey.Strength),
                Is.EqualTo(0.8f).Within(0.0001f), "8 XP * the 0.1 floor");
        }

        [Test]
        public void RecordHealApplied_PaysMedicalPerHealPoint()
        {
            var stats = UnitFactory.NewStats();

            stats.RecordHealApplied(20f);

            Assert.That(stats.GetStatExperience(UnitStatKey.Medical),
                Is.EqualTo(1.6f).Within(0.0001f), "20 points * 0.08");
        }

        [Test]
        public void RecordDrivingExperience_AddsExactlyTheMeterAmount()
        {
            var stats = UnitFactory.NewStats();

            stats.RecordDrivingExperience(5f);
            Assert.That(stats.GetStatExperience(UnitStatKey.Driving), Is.EqualTo(5f).Within(0.0001f));

            stats.RecordDrivingExperience(0f);
            stats.RecordDrivingExperience(-5f);
            Assert.That(stats.GetStatExperience(UnitStatKey.Driving), Is.EqualTo(5f).Within(0.0001f),
                "the meter already decides the amount; non-positive values are ignored");
        }

        [Test]
        public void HealWithHealer_ScalesByTheHealersMedicalSkill()
        {
            UnitFactory.NewStatsWithHealth(out var health);
            var healer = UnitFactory.NewStats();
            healer.SetSkill(UnitSkillType.Medical, 100);
            health.SetHealth(50f);

            health.Heal(20f, healer);

            Assert.That(health.CurrentHealth, Is.EqualTo(80f).Within(0.001f),
                "20 * the 1.5 Medical multiplier");
        }
    }
}
