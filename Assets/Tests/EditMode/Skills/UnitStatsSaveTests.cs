using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Tests.Skills
{
    /// <summary>
    ///     Save/load coverage for the skills appended after the legacy snapshot:
    ///     <see cref="UnitStatKey.Thieving" />, <see cref="UnitStatKey.Takedown" />,
    ///     <see cref="UnitStatKey.Driving" />, <see cref="UnitStatKey.Electrician" /> and
    ///     <see cref="UnitStatKey.Smithing" />.
    /// </summary>
    /// <remarks>
    ///     TWO THINGS CAN GO WRONG HERE, AND NEITHER OF THEM THROWS.
    ///     <list type="bullet">
    ///         <item>
    ///             A stat added to the catalog but not to <c>UnitStatsSaveData</c> is silently never
    ///             persisted. <c>UnitStatCatalogTests</c> reflects over the DTO for that; this fixture
    ///             proves the new fields actually carry a value.
    ///         </item>
    ///         <item>
    ///             An old save has no <c>thieving</c>/<c>takedown</c>/<c>driving</c>/<c>electrician</c>/<c>smithing</c>
    ///             keys at all, so <c>JsonUtility</c> leaves the ints at 0. That is only harmless because
    ///             <c>SetStatProgress</c> clamps a level up to <c>MinSkillLevel</c> — two independent
    ///             pieces of code agreeing by accident, which is exactly what a test is for.
    ///         </item>
    ///     </list>
    ///     <para>
    ///         <c>BuildUnitStatsSaveData</c> / <c>ApplyUnitStatsSaveData</c> are private on purpose:
    ///         they are the only mapping of the DTO and nothing else should call them. This fixture
    ///         reaches them through reflection rather than widening the production API, because the
    ///         mapping is the thing under test.
    ///     </para>
    /// </remarks>
    [TestFixture]
    public sealed class UnitStatsSaveTests
    {
        private const string BuildMethodName = "BuildUnitStatsSaveData";
        private const string ApplyMethodName = "ApplyUnitStatsSaveData";

        private const int PostSnapshotStatCount = 5; // Thieving, Takedown, Driving, Electrician, Smithing

        private readonly List<GameObject> _spawned = new();

        /// <summary>
        ///     The pre-feature field set, copied so the JSON really is old-format (no new keys).
        ///     Keep this list frozen: it is a snapshot of what shipped before Thieving/Takedown/Driving.
        /// </summary>
        [Serializable]
        private sealed class UnitStatsSaveDataBeforeThieving
        {
            public bool hasSkillProgressionData;
            public float stamina;
            public int strength;
            public float strengthXp;
            public int shooting;
            public float shootingXp;
            public int melee;
            public float meleeXp;
            public int medical;
            public float medicalXp;
            public int engineering;
            public float engineeringXp;
            public int constitution;
            public float constitutionXp;
            public int agility;
            public float agilityXp;
            public int endurance;
            public float enduranceXp;
            public int scavenging;
            public float scavengingXp;
            public int stealth;
            public float stealthXp;
            public int perception;
            public float perceptionXp;
            public int crafting;
            public float craftingXp;
            public int cooking;
            public float cookingXp;
            public int vigilance;
            public float vigilanceXp;
            public int negotiation;
            public float negotiationXp;
            public int mechanics;
            public float mechanicsXp;
            public int leadership;
            public float leadershipXp;
        }

        /// <summary>
        ///     One row per stat the old save format carried. Levels are distinct so a swapped field
        ///     mapping cannot pass; every XP is far below that level's requirement so the clamp in
        ///     <c>SetStatProgress</c> never hides a bad value.
        /// </summary>
        private static readonly (UnitStatKey Key, int Level, float Xp)[] LegacyStats =
        {
            (UnitStatKey.Strength, 3, 1.5f),
            (UnitStatKey.Shooting, 4, 2.5f),
            (UnitStatKey.Melee, 5, 3.5f),
            (UnitStatKey.Medical, 6, 4.5f),
            (UnitStatKey.Engineering, 7, 5.5f),
            (UnitStatKey.Constitution, 8, 6.5f),
            (UnitStatKey.Agility, 9, 7.5f),
            (UnitStatKey.Endurance, 10, 8.5f),
            (UnitStatKey.Scavenging, 11, 9.5f),
            (UnitStatKey.Stealth, 12, 10.5f),
            (UnitStatKey.Perception, 13, 11.5f),
            (UnitStatKey.Crafting, 14, 12.5f),
            (UnitStatKey.Cooking, 15, 13.5f),
            (UnitStatKey.Vigilance, 16, 14.5f),
            (UnitStatKey.Negotiation, 17, 9.5f),
            (UnitStatKey.Mechanics, 18, 16.5f),
            (UnitStatKey.Leadership, 19, 17.5f)
        };

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null)
                    UnityEngine.Object.DestroyImmediate(_spawned[i]);

            _spawned.Clear();
        }

        [Test]
        public void OldFormatJson_WithoutNewFields_LoadsNewSkillsAtLevelOne()
        {
            Assert.AreEqual(UnitStatCatalog.NamedTrainableStatKeys.Length - PostSnapshotStatCount, LegacyStats.Length,
                "The old-format copy must list every stat that existed before Thieving/Takedown/Driving. " +
                "Extend UnitStatsSaveDataBeforeThieving and LegacyStats when a stat is appended.");

            var oldDto = new UnitStatsSaveDataBeforeThieving
            {
                hasSkillProgressionData = true,
                stamina = 88.5f
            };
            for (var i = 0; i < LegacyStats.Length; i++)
                SetLegacyField(oldDto, LegacyStats[i].Key, LegacyStats[i].Level, LegacyStats[i].Xp);

            var json = JsonUtility.ToJson(oldDto);
            StringAssert.DoesNotContain("thieving", json, "The old-format fixture must not carry the new fields.");
            StringAssert.DoesNotContain("takedown", json, "The old-format fixture must not carry the new fields.");
            StringAssert.DoesNotContain("driving", json, "The old-format fixture must not carry the new fields.");
            StringAssert.DoesNotContain("electrician", json, "The old-format fixture must not carry the new fields.");
            StringAssert.DoesNotContain("smithing", json, "The old-format fixture must not carry the new fields.");

            var data = JsonUtility.FromJson<UnitStatsSaveData>(json);
            Assert.AreEqual(0, data.thieving, "JsonUtility is expected to default a missing int to 0.");
            Assert.AreEqual(0, data.takedown, "JsonUtility is expected to default a missing int to 0.");
            Assert.AreEqual(0, data.driving, "JsonUtility is expected to default a missing int to 0.");
            Assert.AreEqual(0, data.electrician, "JsonUtility is expected to default a missing int to 0.");
            Assert.AreEqual(0, data.smithing, "JsonUtility is expected to default a missing int to 0.");

            var stats = NewStats();
            Apply(stats, data);

            Assert.AreEqual(UnitStats.MinSkillLevel, stats.Thieving,
                "An old save must load Thieving at level 1, not 0.");
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Thieving), 0.0001f);
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.Takedown,
                "An old save must load Takedown at level 1, not 0.");
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Takedown), 0.0001f);
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.Driving,
                "An old save must load Driving at level 1, not 0.");
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Driving), 0.0001f);
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.Electrician,
                "An old save must load Electrician at the level Driving gets, not 0.");
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Electrician), 0.0001f);
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.Smithing,
                "An old save must load Smithing at the level Driving gets, not 0.");
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Smithing), 0.0001f);

            for (var i = 0; i < LegacyStats.Length; i++)
            {
                var row = LegacyStats[i];
                Assert.AreEqual(row.Level, stats.GetStatLevel(row.Key),
                    $"{row.Key} level did not load from an old save.");
                Assert.AreEqual(row.Xp, stats.GetStatExperience(row.Key), 0.0001f,
                    $"{row.Key} XP did not load from an old save.");
            }

            Assert.AreEqual(88.5f, stats.Stamina, 0.001f, "Stamina did not load from an old save.");
        }

        [Test]
        public void SaveWithoutElectricianOrSmithing_StartsThemAtLevelOneAndLeavesDrivingAlone()
        {
            // A save written before these fields existed deserialises them as 0/0. Driving's own
            // level must survive untouched, and the new skills must start where an old save puts
            // Driving: MinSkillLevel with no XP.
            var data = new UnitStatsSaveData
            {
                hasSkillProgressionData = true,
                driving = 9,
                drivingXp = 3.25f
            };

            var stats = NewStats();
            Apply(stats, data);

            Assert.AreEqual(9, stats.Driving, "Adding fields must not disturb Driving's saved level.");
            Assert.AreEqual(3.25f, stats.GetStatExperience(UnitStatKey.Driving), 0.0001f);
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.Electrician,
                "Electrician must start at the same level an old save gives Driving.");
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Electrician), 0.0001f);
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.Smithing,
                "Smithing must start at the same level an old save gives Driving.");
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Smithing), 0.0001f);
        }

        [Test]
        public void NewFields_RoundTripThroughBuildApplyAndJson()
        {
            var source = NewStats();
            var rows = BuildAllStatRows();
            for (var i = 0; i < rows.Length; i++)
                source.SetStatProgress(rows[i].Key, rows[i].Level, rows[i].Xp);

            var built = Build(source);
            Assert.IsTrue(built.hasSkillProgressionData);
            Assert.AreEqual(source.Thieving, built.thieving, "Build must copy the Thieving level.");
            Assert.AreEqual(source.GetStatExperience(UnitStatKey.Thieving), built.thievingXp, 0.0001f);
            Assert.AreEqual(source.Takedown, built.takedown, "Build must copy the Takedown level.");
            Assert.AreEqual(source.GetStatExperience(UnitStatKey.Takedown), built.takedownXp, 0.0001f);
            Assert.AreEqual(source.Driving, built.driving, "Build must copy the Driving level.");
            Assert.AreEqual(source.GetStatExperience(UnitStatKey.Driving), built.drivingXp, 0.0001f);
            Assert.AreEqual(source.Electrician, built.electrician, "Build must copy the Electrician level.");
            Assert.AreEqual(source.GetStatExperience(UnitStatKey.Electrician), built.electricianXp, 0.0001f);
            Assert.AreEqual(source.Smithing, built.smithing, "Build must copy the Smithing level.");
            Assert.AreEqual(source.GetStatExperience(UnitStatKey.Smithing), built.smithingXp, 0.0001f);

            var json = JsonUtility.ToJson(built);
            StringAssert.Contains("\"thieving\"", json, "Thieving must be written by name.");
            StringAssert.Contains("\"thievingXp\"", json, "Thieving XP must be written by name.");
            StringAssert.Contains("\"takedown\"", json, "Takedown must be written by name.");
            StringAssert.Contains("\"takedownXp\"", json, "Takedown XP must be written by name.");
            StringAssert.Contains("\"driving\"", json, "Driving must be written by name.");
            StringAssert.Contains("\"drivingXp\"", json, "Driving XP must be written by name.");
            StringAssert.Contains("\"electrician\"", json, "Electrician must be written by name.");
            StringAssert.Contains("\"electricianXp\"", json, "Electrician XP must be written by name.");
            StringAssert.Contains("\"smithing\"", json, "Smithing must be written by name.");
            StringAssert.Contains("\"smithingXp\"", json, "Smithing XP must be written by name.");

            var restored = NewStats();
            Apply(restored, JsonUtility.FromJson<UnitStatsSaveData>(json));

            for (var i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                Assert.AreEqual(row.Level, restored.GetStatLevel(row.Key),
                    $"{row.Key} level did not survive the save round-trip.");
                Assert.AreEqual(row.Xp, restored.GetStatExperience(row.Key), 0.0001f,
                    $"{row.Key} XP did not survive the save round-trip.");
            }
        }

        [Test]
        public void AttemptTriggers_AwardMoreForSuccessAndTrainTheRightSkill()
        {
            var stats = NewStats();

            stats.RecordThievingAttempt(true);
            Assert.AreEqual(1f, stats.GetStatExperience(UnitStatKey.Thieving), 0.0001f,
                "A successful theft is worth 1.0 XP.");
            stats.RecordThievingAttempt(false);
            Assert.AreEqual(1.25f, stats.GetStatExperience(UnitStatKey.Thieving), 0.0001f,
                "A failed theft is worth a further 0.25 XP.");

            stats.RecordTakedownAttempt(true);
            Assert.AreEqual(2f, stats.GetStatExperience(UnitStatKey.Takedown), 0.0001f,
                "A successful takedown is worth 2.0 XP.");
            stats.RecordTakedownAttempt(false);
            Assert.AreEqual(2.5f, stats.GetStatExperience(UnitStatKey.Takedown), 0.0001f,
                "A failed takedown is worth a further 0.5 XP.");

            Assert.AreEqual(UnitStats.MinSkillLevel, stats.GetStatLevel(UnitStatKey.Thieving));
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.GetStatLevel(UnitStatKey.Takedown));
        }

        [Test]
        public void RecordDrivingExperience_AwardsExactlyTheMeteredXp()
        {
            var stats = NewStats();
            // Shared front-loaded curve at level 1: round(339 * 1.072^0) = 339. The legacy
            // AttributeConfiguration row would give 20, so this pins Driving to the shared curve.
            var xpToNext = stats.GetExperienceRequiredForNextLevel(UnitSkillType.Driving);
            Assert.AreEqual(339f, xpToNext, 0.0001f, "Driving must use the shared front-loaded XP curve.");
            var firstAward = xpToNext / 2f;

            stats.RecordDrivingExperience(firstAward);
            Assert.AreEqual(firstAward, stats.GetStatExperience(UnitStatKey.Driving), 0.0001f,
                "RecordDrivingExperience must add exactly the meter's XP.");
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.Driving);

            stats.RecordDrivingExperience(xpToNext - firstAward);
            Assert.AreEqual(UnitStats.MinSkillLevel + 1, stats.Driving,
                "Driving must level up after exactly the level-1 requirement.");
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Driving), 0.0001f);

            stats.RecordDrivingExperience(0f);
            stats.RecordDrivingExperience(-5f);
            Assert.AreEqual(UnitStats.MinSkillLevel + 1, stats.Driving,
                "Zero or negative XP must not change the Driving level.");
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Driving), 0.0001f,
                "Zero or negative XP must not change the Driving XP total.");
        }

        [Test]
        public void RecordElectricianExperience_AwardsToElectricianOnly()
        {
            var stats = NewStats();
            var drivingLevel = stats.Driving;
            var drivingXp = stats.GetStatExperience(UnitStatKey.Driving);

            stats.RecordElectricianExperience(2f);

            Assert.AreEqual(2f, stats.GetStatExperience(UnitStatKey.Electrician), 0.0001f,
                "A successful hotwire is worth 2.0 XP to Electrician.");
            Assert.AreEqual(drivingLevel, stats.Driving, "Hotwire XP must not train Driving.");
            Assert.AreEqual(drivingXp, stats.GetStatExperience(UnitStatKey.Driving), 0.0001f);
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.Electrician);

            stats.RecordElectricianExperience(0f);
            stats.RecordElectricianExperience(-5f);
            Assert.AreEqual(2f, stats.GetStatExperience(UnitStatKey.Electrician), 0.0001f,
                "Zero or negative XP must not change the Electrician total.");
        }

        private UnitStats NewStats()
        {
            var gameObject = new GameObject("UnitStatsSaveTests");
            _spawned.Add(gameObject);
            return gameObject.AddComponent<UnitStats>();
        }

        /// <summary>Every trainable stat, with a distinct level and a small XP below its requirement.</summary>
        private static (UnitStatKey Key, int Level, float Xp)[] BuildAllStatRows()
        {
            var keys = UnitStatCatalog.NamedTrainableStatKeys;
            var rows = new (UnitStatKey Key, int Level, float Xp)[keys.Length];
            for (var i = 0; i < keys.Length; i++)
                rows[i] = (keys[i], 5 + i, 0.5f + i * 0.25f);

            return rows;
        }

        private static void SetLegacyField(
            UnitStatsSaveDataBeforeThieving dto, UnitStatKey key, int level, float xp)
        {
            var name = key.ToString();
            var fieldName = char.ToLowerInvariant(name[0]) + name.Substring(1);
            var type = typeof(UnitStatsSaveDataBeforeThieving);

            var levelField = type.GetField(fieldName);
            var xpField = type.GetField(fieldName + "Xp");
            Assert.IsNotNull(levelField, $"The old-format copy has no '{fieldName}' field.");
            Assert.IsNotNull(xpField, $"The old-format copy has no '{fieldName}Xp' field.");

            levelField.SetValue(dto, level);
            xpField.SetValue(dto, xp);
        }

        private static UnitStatsSaveData Build(UnitStats stats)
        {
            var method = FindMappingMethod(BuildMethodName);
            return (UnitStatsSaveData)method.Invoke(null, new object[] { stats });
        }

        private static void Apply(UnitStats stats, UnitStatsSaveData data)
        {
            var method = FindMappingMethod(ApplyMethodName);
            method.Invoke(null, new object[] { stats, data });
        }

        private static MethodInfo FindMappingMethod(string name)
        {
            var method = typeof(PlayerSaveProvider).GetMethod(
                name, BindingFlags.NonPublic | BindingFlags.Static);

            Assert.IsNotNull(method,
                $"PlayerSaveProvider.{name} was not found. If the save mapping was renamed, update this test.");

            return method;
        }
    }
}
