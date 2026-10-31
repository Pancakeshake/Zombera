using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Logic.StatsDamage
{
    /// <summary>
    ///     Attribute-to-derived maths. Every expectation is the written formula at the documented
    ///     endpoints (level 1 = untrained, level 100 = mastered), computed by hand from the serialized
    ///     defaults: StatT = (level - 1) / 99, then lerp(endpoint0, endpoint100, StatT).
    /// </summary>
    public sealed class DerivedStatsTests
    {
        [Test]
        public void StaminaPool_ScalesWithEndurance()
        {
            var stats = UnitFactory.NewStats();
            Assert.That(stats.MaxStamina, Is.EqualTo(100f).Within(0.0001f), "100 base at Endurance 1");

            stats.SetAttribute(UnitAttributeType.Endurance, 100);

            Assert.That(stats.GetEnduranceStaminaMultiplier(), Is.EqualTo(2f).Within(0.0001f),
                "+100% stamina at Endurance 100");
            Assert.That(stats.MaxStamina, Is.EqualTo(200f).Within(0.0001f));
        }

        [Test]
        public void StaminaRegen_ScalesWithEndurance()
        {
            var stats = UnitFactory.NewStats();
            Assert.That(stats.StaminaRegenPerSecondIdle, Is.EqualTo(8f).Within(0.0001f));
            Assert.That(stats.StaminaRegenPerSecondWalk, Is.EqualTo(4f).Within(0.0001f));

            stats.SetAttribute(UnitAttributeType.Endurance, 100);

            Assert.That(stats.GetEnduranceRegenMultiplier(), Is.EqualTo(1.75f).Within(0.0001f));
            Assert.That(stats.StaminaRegenPerSecondIdle, Is.EqualTo(14f).Within(0.0001f));
            Assert.That(stats.StaminaRegenPerSecondWalk, Is.EqualTo(7f).Within(0.0001f));
        }

        [Test]
        public void StaminaRatio_IsCurrentAgainstTheEnduranceScaledPool()
        {
            var stats = UnitFactory.NewStats();
            stats.SetAttribute(UnitAttributeType.Endurance, 100);
            stats.DrainStamina(70f);

            Assert.That(stats.Stamina, Is.EqualTo(30f).Within(0.0001f));
            Assert.That(stats.StaminaRatio, Is.EqualTo(0.15f).Within(0.0001f), "30 of 200");
        }

        [Test]
        public void DrainStamina_StopsAtZero()
        {
            var stats = UnitFactory.NewStats();

            stats.DrainStamina(250f);

            Assert.That(stats.Stamina, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(stats.StaminaRatio, Is.EqualTo(0f).Within(0.0001f));
        }

        [Test]
        public void RegenStamina_StopsAtThePoolMaximum()
        {
            var stats = UnitFactory.NewStats();
            stats.DrainStamina(10f);

            stats.RegenStamina(500f);

            Assert.That(stats.Stamina, Is.EqualTo(100f).Within(0.0001f));
        }

        [Test]
        public void ToughnessReduction_IsDerivedFromConstitution()
        {
            var stats = UnitFactory.NewStats();
            Assert.That(stats.GetToughnessDamageReduction(), Is.EqualTo(0f).Within(0.0001f));

            stats.SetAttribute(UnitAttributeType.Constitution, 100);

            Assert.That(stats.GetToughnessDamageReduction(), Is.EqualTo(0.5f).Within(0.0001f),
                "the serialized ceiling is 50% at Constitution 100");
            Assert.That(stats.ApplyToughnessDamageReduction(40f), Is.EqualTo(20f).Within(0.0001f));
            Assert.That(stats.ApplyToughnessDamageReduction(-5f), Is.EqualTo(0f),
                "damage cannot become healing");
        }

        [Test]
        public void StrengthDamageScaling_LerpsToTheAuthoredCeiling()
        {
            var stats = UnitFactory.NewStats();
            Assert.That(stats.GetStrengthDamageMultiplier(), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(stats.ApplyStrengthDamageScaling(-10f), Is.EqualTo(0f));

            stats.SetAttribute(UnitAttributeType.Strength, 100);

            Assert.That(stats.GetStrengthDamageMultiplier(), Is.EqualTo(2f).Within(0.0001f));
            Assert.That(stats.ApplyStrengthDamageScaling(10f), Is.EqualTo(20f).Within(0.0001f));
        }

        [Test]
        public void ShootingAndMeleeScaling_UseTheirOwnCeilings()
        {
            var stats = UnitFactory.NewStats();
            Assert.That(stats.ApplyShootingDamageScaling(10f), Is.EqualTo(10f).Within(0.0001f));
            Assert.That(stats.ApplyMeleeDamageScaling(10f), Is.EqualTo(10f).Within(0.0001f));

            stats.SetSkill(UnitSkillType.Shooting, 100);
            stats.SetSkill(UnitSkillType.Melee, 100);

            Assert.That(stats.ApplyShootingDamageScaling(10f), Is.EqualTo(15f).Within(0.0001f));
            Assert.That(stats.ApplyMeleeDamageScaling(10f), Is.EqualTo(17.5f).Within(0.0001f));
            Assert.That(stats.ApplyShootingDamageScaling(-1f), Is.EqualTo(0f));
        }

        [Test]
        public void OtherSkillMultipliers_ReachTheirDocumentedEndpoints()
        {
            var stats = UnitFactory.NewStats();
            Assert.That(stats.GetMedicalHealMultiplier(), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(stats.GetAgilityMoveSpeedMultiplier(), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(stats.GetStealthDetectionRadiusMultiplier(), Is.EqualTo(1f).Within(0.0001f));

            stats.SetAttribute(UnitAttributeType.Agility, 100);
            stats.SetSkill(UnitSkillType.Medical, 100);
            stats.SetSkill(UnitSkillType.Stealth, 100);

            Assert.That(stats.GetAgilityMoveSpeedMultiplier(), Is.EqualTo(1.4f).Within(0.0001f));
            Assert.That(stats.GetMedicalHealMultiplier(), Is.EqualTo(1.5f).Within(0.0001f));
            Assert.That(stats.GetStealthDetectionRadiusMultiplier(), Is.EqualTo(0.4f).Within(0.0001f));
        }

        [Test]
        public void HeavyCarry_StartsAtTheSerializedThreshold()
        {
            var stats = UnitFactory.NewStats();

            Assert.That(stats.IsHeavyCarry(0.699f), Is.False);
            Assert.That(stats.IsHeavyCarry(0.7f), Is.True, "the threshold is inclusive");
            Assert.That(stats.IsHeavyCarry(1f), Is.True);
            Assert.That(stats.IsHeavyCarry(2f), Is.True, "the ratio is clamped first");
        }

        [Test]
        public void EncumbrancePenalty_LerpsToTheCeiling()
        {
            var stats = UnitFactory.NewStats();

            Assert.That(stats.GetEncumbranceSpeedMultiplier(0.35f), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(stats.GetEncumbranceSpeedMultiplier(0.7f), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(stats.GetEncumbranceSpeedMultiplier(1f), Is.EqualTo(0.65f).Within(0.0001f),
                "35% penalty at full load");
            Assert.That(stats.GetEncumbranceSpeedMultiplier(1.5f), Is.EqualTo(0.65f).Within(0.0001f));
        }

        [Test]
        public void Posture_ChangesSpeedAndDetection()
        {
            var stats = UnitFactory.NewStats();

            Assert.That(stats.SetPostureState(PostureState.Crouching), Is.EqualTo(0.275f).Within(0.0001f));
            Assert.That(stats.GetPostureDetectionMultiplier(), Is.EqualTo(0.65f).Within(0.0001f));

            Assert.That(stats.SetPostureState(PostureState.Crawling), Is.EqualTo(0.14f).Within(0.0001f));
            Assert.That(stats.GetPostureDetectionMultiplier(), Is.EqualTo(0.35f).Within(0.0001f));

            Assert.That(stats.SetPostureState(PostureState.Upright), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(stats.GetPostureDetectionMultiplier(), Is.EqualTo(1f).Within(0.0001f));

            stats.SetSkill(UnitSkillType.Stealth, 100);
            Assert.That(stats.SetPostureState(PostureState.Crouching), Is.EqualTo(1.1f).Within(0.0001f));
            Assert.That(stats.SetPostureState(PostureState.Crawling), Is.EqualTo(0.56f).Within(0.0001f));
        }

        [Test]
        public void PostureDetection_UsesTheLastSetPosture()
        {
            var stats = UnitFactory.NewStats();
            Assert.That(stats.CurrentPosture, Is.EqualTo(PostureState.Upright));

            stats.SetPostureState(PostureState.Crawling);
            Assert.That(stats.CurrentPosture, Is.EqualTo(PostureState.Crawling));
        }
    }
}
