using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Logic.StatsDamage
{
    /// <summary>
    ///     Level / XP rules. The bands are 1..100 (UnitStats header: "Tier 1 — attributes" / skills;
    ///     SkillXpCost.MinLevel/MaxLevel). Expected XP values come from the written curve:
    ///     base 25 + 5 per level for Medical (the authored AttributeConfiguration row), and
    ///     round(6 + 100 * Eased(level)) for Strength (SkillXpCost's documented decision 1).
    /// </summary>
    public sealed class StatProgressionTests
    {
        [Test]
        public void SetStat_ClampsToTheDocumentedLevelBand()
        {
            var stats = UnitFactory.NewStats();

            stats.SetStat(UnitStatKey.Strength, 0);
            Assert.That(stats.Strength, Is.EqualTo(1), "levels start at 1");

            stats.SetStat(UnitStatKey.Strength, 101);
            Assert.That(stats.Strength, Is.EqualTo(100), "levels stop at 100");

            stats.SetStat(UnitStatKey.Strength, 42);
            Assert.That(stats.Strength, Is.EqualTo(42));
        }

        [Test]
        public void SetStatProgress_ClampsLevelAndXpToTheBand()
        {
            var stats = UnitFactory.NewStats();

            stats.SetStatProgress(UnitStatKey.Medical, 0, -5f);
            Assert.That(stats.GetStatLevel(UnitStatKey.Medical), Is.EqualTo(1));
            Assert.That(stats.GetStatExperience(UnitStatKey.Medical), Is.EqualTo(0f));

            stats.SetStatProgress(UnitStatKey.Medical, 2, 999f);
            Assert.That(stats.GetStatLevel(UnitStatKey.Medical), Is.EqualTo(2));
            Assert.That(stats.GetStatExperience(UnitStatKey.Medical), Is.LessThan(30f),
                "XP must stay below the next level's requirement");
            Assert.That(stats.GetStatExperience(UnitStatKey.Medical), Is.GreaterThan(29.9f),
                "a large value clamps to just under the threshold");

            stats.SetStatProgress(UnitStatKey.Medical, 500, 50f);
            Assert.That(stats.GetStatLevel(UnitStatKey.Medical), Is.EqualTo(100));
            Assert.That(stats.GetStatExperience(UnitStatKey.Medical), Is.EqualTo(0f),
                "at max level the XP bar is empty");
        }

        [Test]
        public void ExperienceRequiredForNextLevel_FollowsTheAuthoredCurve()
        {
            var stats = UnitFactory.NewStats();

            Assert.That(stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Medical),
                Is.EqualTo(25f).Within(0.0001f), "level 1 -> 2 is 25 XP (base 25, growth 5)");

            stats.SetStatProgress(UnitStatKey.Medical, 2, 0f);
            Assert.That(stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Medical),
                Is.EqualTo(30f).Within(0.0001f), "level 2 -> 3 adds one growth step");

            stats.SetStat(UnitStatKey.Medical, 100);
            Assert.That(stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Medical),
                Is.EqualTo(0f), "no XP is required at level 100");

            Assert.That(stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Toughness),
                Is.EqualTo(0f), "the reserved Toughness slot is not trainable");
        }

        [Test]
        public void RecordStatExperience_LevelsUpOnlyAtTheThreshold()
        {
            var stats = UnitFactory.NewStats();

            stats.RecordStatExperience(UnitStatKey.Medical, 24f);
            Assert.That(stats.Medical, Is.EqualTo(1));
            Assert.That(stats.GetStatExperience(UnitStatKey.Medical), Is.EqualTo(24f).Within(0.0001f));

            stats.RecordStatExperience(UnitStatKey.Medical, 1f);
            Assert.That(stats.Medical, Is.EqualTo(2), "exactly 25 XP reaches level 2");
            Assert.That(stats.GetStatExperience(UnitStatKey.Medical), Is.EqualTo(0f).Within(0.0001f));

            stats.RecordStatExperience(UnitStatKey.Medical, 29f);
            Assert.That(stats.Medical, Is.EqualTo(2));
            stats.RecordStatExperience(UnitStatKey.Medical, 1f);
            Assert.That(stats.Medical, Is.EqualTo(3), "30 more XP reaches level 3");
        }

        [Test]
        public void RecordStatExperience_IgnoresNonPositiveAndMaxLevel()
        {
            var stats = UnitFactory.NewStats();

            stats.RecordStatExperience(UnitStatKey.Medical, 0f);
            stats.RecordStatExperience(UnitStatKey.Medical, -5f);
            Assert.That(stats.Medical, Is.EqualTo(1));
            Assert.That(stats.GetStatExperience(UnitStatKey.Medical), Is.EqualTo(0f));

            stats.SetStat(UnitStatKey.Medical, 100);
            stats.RecordStatExperience(UnitStatKey.Medical, 1000f);
            Assert.That(stats.Medical, Is.EqualTo(100));
            Assert.That(stats.GetStatExperience(UnitStatKey.Medical), Is.EqualTo(0f));

            Assert.DoesNotThrow(() => stats.RecordStatExperience(UnitStatKey.Toughness, 10f),
                "the retired slot must not throw when content still awards it");
            Assert.That(stats.Strength, Is.EqualTo(1));
        }

        [Test]
        public void StrengthXp_UsesTheSharedFrontLoadedCurve()
        {
            var stats = UnitFactory.NewStats();

            Assert.That(stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Strength),
                Is.EqualTo(6f).Within(0.0001f), "Eased(1) = 0, so level 1 -> 2 costs the 6 base");

            stats.RecordStatExperience(UnitStatKey.Strength, 6f);
            Assert.That(stats.Strength, Is.EqualTo(2));

            Assert.That(stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Strength),
                Is.EqualTo(8f).Within(0.0001f), "Eased(2) adds ~1.6 to the 6 base");
        }

        [Test]
        public void GetTotalStatExperienceEarned_SumsEveryPriorLevelPlusCurrentXp()
        {
            var stats = UnitFactory.NewStats();
            stats.SetStatProgress(UnitStatKey.Medical, 3, 10f);

            Assert.That(stats.GetTotalStatExperienceEarned(UnitStatKey.Medical),
                Is.EqualTo(65f).Within(0.0001f), "25 (1->2) + 30 (2->3) + 10 banked");
        }

        [Test]
        public void Awake_ClampsEveryTrainableStatIntoTheBand()
        {
            // ClampSkillsToBounds runs from Awake (and OnValidate) so an out-of-range authored prefab
            // value cannot reach gameplay.
            var stats = UnitFactory.NewStats();
            UnitFactory.SetSerializedField(stats, "strength", 500);
            UnitFactory.SetSerializedField(stats, "agility", 0);
            UnitFactory.SetSerializedField(stats, "driving", -20);

            UnitFactory.RerunAwake(stats);

            Assert.That(stats.Strength, Is.EqualTo(100));
            Assert.That(stats.Agility, Is.EqualTo(1));
            Assert.That(stats.Driving, Is.EqualTo(1));
        }

        [Test]
        public void ResetAllSkillsToLevelOne_ResetsEveryTrainableStatAndXp()
        {
            var stats = UnitFactory.NewStats();
            stats.SetStat(UnitStatKey.Strength, 50);
            stats.SetStat(UnitStatKey.Driving, 70);
            stats.SetStat(UnitStatKey.Perception, 30);
            stats.RecordStatExperience(UnitStatKey.Medical, 5f);

            stats.ResetAllSkillsToLevelOne();

            var keys = UnitStatCatalog.TrainableStatKeys;
            for (var i = 0; i < keys.Length; i++)
            {
                Assert.That(stats.GetStatLevel(keys[i]), Is.EqualTo(1), keys[i].ToString());
                Assert.That(stats.GetStatExperience(keys[i]), Is.EqualTo(0f), keys[i].ToString());
            }
        }

        [Test]
        public void EquipmentBonus_RaisesStatValueButNotTheRawLevel()
        {
            var stats = UnitFactory.NewStats();
            stats.SetStat(UnitStatKey.Strength, 98);

            stats.AddEquipmentBonus(UnitStatKey.Strength, 5);

            Assert.That(stats.Strength, Is.EqualTo(98), "raw level is untouched");
            Assert.That(stats.GetStatValue(UnitStatKey.Strength), Is.EqualTo(100),
                "the bonus-aware read clamps at 100");

            stats.RemoveEquipmentBonus(UnitStatKey.Strength, 5);
            Assert.That(stats.GetStatValue(UnitStatKey.Strength), Is.EqualTo(98));
        }

        [Test]
        public void EquipmentBonus_ForTheReservedToughnessSlot_IsRejectedWithAWarning()
        {
            var stats = UnitFactory.NewStats();
            var warningsBefore = UnityEngine.Debug.Warnings.Count;

            stats.AddEquipmentBonus(UnitStatKey.Toughness, 5);

            Assert.That(UnityEngine.Debug.Warnings.Count, Is.EqualTo(warningsBefore + 1));
            Assert.That(UnityEngine.Debug.Warnings[warningsBefore], Does.Contain("Ignoring equipment bonus"));
            Assert.That(stats.GetStatValue(UnitStatKey.Strength), Is.EqualTo(1), "nothing was applied");
        }

        [Test]
        public void EquipmentBonus_OfZero_DoesNothing()
        {
            var stats = UnitFactory.NewStats();
            var warningsBefore = UnityEngine.Debug.Warnings.Count;

            stats.AddEquipmentBonus(UnitStatKey.Strength, 0);
            stats.RemoveEquipmentBonus(UnitStatKey.Strength, 0);

            Assert.That(UnityEngine.Debug.Warnings.Count, Is.EqualTo(warningsBefore));
            Assert.That(stats.GetStatValue(UnitStatKey.Strength), Is.EqualTo(1));
        }

        [Test]
        public void ReservedToughnessSlot_HasNoStoredLevelOrExperience()
        {
            var stats = UnitFactory.NewStats();

            Assert.Throws<System.InvalidOperationException>(() => stats.GetStatLevel(UnitStatKey.Toughness));
            Assert.Throws<System.InvalidOperationException>(() => stats.GetStatExperience(UnitStatKey.Toughness));
        }
    }
}
