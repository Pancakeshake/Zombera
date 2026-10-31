using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Logic.StatsDamage
{
    /// <summary>
    ///     The melee / shooting XP entry points. The per-target ring is documented as
    ///     100/60/30/10/0% for the first five hits on one target, and kill XP is flat.
    /// </summary>
    public sealed class MeleeXpTests
    {
        [Test]
        public void RecordConfirmedHit_PaysTheRingMultipliers()
        {
            var stats = UnitFactory.NewStats();

            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 42, true, 10f, 0f),
                Is.EqualTo(10f).Within(0.0001f));
            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 42, true, 10f, 1f),
                Is.EqualTo(6f).Within(0.0001f));
            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 42, true, 10f, 2f),
                Is.EqualTo(3f).Within(0.0001f));
            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 42, true, 10f, 3f),
                Is.EqualTo(1f).Within(0.0001f));
            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 42, true, 10f, 4f),
                Is.EqualTo(0f).Within(0.0001f));

            Assert.That(stats.GetTotalStatExperienceEarned(UnitStatKey.Melee),
                Is.EqualTo(20f).Within(0.0001f), "10 + 6 + 3 + 1 + 0");
        }

        [Test]
        public void RecordConfirmedHit_IneligibleTargetAwardsNothingAndKeepsTheRing()
        {
            var stats = UnitFactory.NewStats();

            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 9, false, 10f, 0f),
                Is.EqualTo(0f), "an ineligible target pays nothing");
            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 9, true, 10f, 1f),
                Is.EqualTo(10f).Within(0.0001f), "the ring slot was not consumed");
        }

        [Test]
        public void RecordConfirmedHit_RejectsUnsupportedStatsAndNonPositiveXp()
        {
            var stats = UnitFactory.NewStats();

            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Medical, 1, true, 10f, 0f), Is.EqualTo(0f));
            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 1, true, 0f, 0f), Is.EqualTo(0f));
            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 1, true, -5f, 0f), Is.EqualTo(0f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Medical), Is.EqualTo(0f));
        }

        [Test]
        public void RecordKill_IsFlatAndPaysEveryAcceptedCombatStat()
        {
            var stats = UnitFactory.NewStats();

            Assert.That(stats.RecordKill(UnitStatKey.Strength, 1, true, 25f, 0f),
                Is.EqualTo(25f).Within(0.0001f));
            Assert.That(stats.RecordKill(UnitStatKey.Strength, 1, true, 25f, 1f),
                Is.EqualTo(25f).Within(0.0001f), "kills do not use the hit ring");
            Assert.That(stats.GetTotalStatExperienceEarned(UnitStatKey.Strength),
                Is.EqualTo(50f).Within(0.0001f), "both flat kills paid");

            Assert.That(stats.RecordKill(UnitStatKey.Medical, 1, true, 5f, 0f), Is.EqualTo(0f));
            Assert.That(stats.RecordKill(UnitStatKey.Melee, 1, false, 5f, 0f), Is.EqualTo(0f),
                "an ineligible kill pays nothing");
        }

        [Test]
        public void RecordMeleeTakedown_PaysAssassinateAndKnockoutAmounts()
        {
            var stats = UnitFactory.NewStats();

            Assert.That(stats.RecordMeleeTakedown(true), Is.EqualTo(10f).Within(0.0001f),
                "+10 Melee for an assassinate");
            Assert.That(stats.RecordMeleeTakedown(false), Is.EqualTo(6f).Within(0.0001f),
                "+6 Melee for a knockout");
            Assert.That(stats.GetTotalStatExperienceEarned(UnitStatKey.Melee),
                Is.EqualTo(16f).Within(0.0001f), "10 + 6");
        }
    }
}
