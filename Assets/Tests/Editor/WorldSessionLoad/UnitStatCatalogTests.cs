#region

using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Core;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     Guards the seams that the attribute/skill split made load-bearing, and which fail *silently*
    ///     if they are broken.
    /// </summary>
    /// <remarks>
    ///     WHY THESE ARE WORTH TESTS AT ALL. Splitting the flat stat list was verified to compile
    ///     cleanly while failing quietly in several places, because the stat system is surrounded by
    ///     hand-written lists rather than loops. The two worst were:
    ///     <list type="bullet">
    ///         <item>
    ///             <c>ClampSkillsToBounds</c> and <c>ResetAllSkillsToLevelOne</c> both looped to
    ///             <c>(int)UnitSkillType.Stealth</c> — the last enum member used as a numeric upper
    ///             bound, so anything appended after it was never clamped and never reset. That is now
    ///             <c>UnitStatCatalog.TrainableStatKeys</c>, and
    ///             <see cref="TrainableStatKeys_CoverEveryTierMemberExactlyOnce" /> is what keeps the
    ///             catalog honest.
    ///         </item>
    ///         <item>
    ///             <c>UnitStatsSaveData</c> mirrors the stat list by hand across ~34 fields. A stat
    ///             missing from it is never saved or loaded, with no error — old saves just load it at
    ///             <c>MinSkillLevel</c> because <c>SetStatProgress</c> clamps.
    ///             <see cref="EveryTrainableStat_HasLevelAndXpFieldsInTheSaveDto" /> is the alarm.
    ///         </item>
    ///     </list>
    ///     <para>
    ///         The pinned-value test is the one to be most careful about deleting. It looks like a
    ///         restatement of the enum, but it is the only thing standing between a future reorder and
    ///         every already-authored <c>AttributeConfiguration</c> row, armour bonus and save file
    ///         silently re-pointing at a different stat. There is no <c>[FormerlySerializedAs]</c> for
    ///         an enum value.
    ///     </para>
    /// </remarks>
    public sealed class UnitStatCatalogTests
    {
        /// <summary>
        ///     Members 0-10 are the original flat stat list in its original order and are persisted as
        ///     bare integers. If this ever fails, authored data has been silently re-pointed.
        /// </summary>
        [Test]
        public void OriginalStatKeyValues_ArePinnedToTheirOriginalIntegers()
        {
            Assert.AreEqual(0, (int)UnitStatKey.Strength, "Strength was 0 in the original flat list.");
            Assert.AreEqual(1, (int)UnitStatKey.Shooting, "Shooting was 1 in the original flat list.");
            Assert.AreEqual(2, (int)UnitStatKey.Melee, "Melee was 2 in the original flat list.");
            Assert.AreEqual(3, (int)UnitStatKey.Medical, "Medical was 3 in the original flat list.");
            Assert.AreEqual(4, (int)UnitStatKey.Engineering, "Engineering was 4 in the original flat list.");

            Assert.AreEqual(5, (int)UnitStatKey.Toughness,
                "Toughness is a RESERVED slot. It is retired as a trainable stat but must keep value 5, " +
                "or Constitution through Stealth all shift down and re-point authored data.");

            Assert.AreEqual(6, (int)UnitStatKey.Constitution, "Constitution was 6 in the original flat list.");
            Assert.AreEqual(7, (int)UnitStatKey.Agility, "Agility was 7 in the original flat list.");
            Assert.AreEqual(8, (int)UnitStatKey.Endurance, "Endurance was 8 in the original flat list.");
            Assert.AreEqual(9, (int)UnitStatKey.Scavenging, "Scavenging was 9 in the original flat list.");
            Assert.AreEqual(10, (int)UnitStatKey.Stealth, "Stealth was 10 in the original flat list.");
        }

        /// <summary>
        ///     Toughness is derived from Constitution and must not appear as a trainable stat — it holds
        ///     no level the clamp and reset loops could meaningfully touch.
        /// </summary>
        [Test]
        public void Toughness_IsReservedAndExcludedFromTrainableStats()
        {
            Assert.IsFalse(UnitStatCatalog.IsTrainable(UnitStatKey.Toughness));
            CollectionAssert.DoesNotContain(UnitStatCatalog.TrainableStatKeys, UnitStatKey.Toughness);
            Assert.IsFalse(UnitStatCatalog.IsAttribute(UnitStatKey.Toughness));
            Assert.IsFalse(UnitStatCatalog.IsSkill(UnitStatKey.Toughness));
        }

        /// <summary>
        ///     Every trainable key resolves to exactly one tier — not zero (a stat added to the key enum
        ///     but missed by both tier enums) and not two (a key claimed by both).
        /// </summary>
        [Test]
        public void EveryTrainableKey_ResolvesToExactlyOneTier()
        {
            foreach (var key in UnitStatCatalog.TrainableStatKeys)
            {
                var isAttribute = UnitStatCatalog.TryGetAttribute(key, out _);
                var isSkill = UnitStatCatalog.TryGetSkill(key, out _);

                Assert.IsTrue(isAttribute ^ isSkill,
                    $"{key} resolved to attribute={isAttribute}, skill={isSkill}. It must be exactly one tier.");
            }
        }

        /// <summary>
        ///     The catalog is the only enumeration primitive the clamp/reset loops and the save provider
        ///     use, so it must contain every member of both tiers and no duplicates.
        /// </summary>
        [Test]
        public void TrainableStatKeys_CoverEveryTierMemberExactlyOnce()
        {
            Assert.AreEqual(UnitStatCatalog.AttributeCount, UnitStatCatalog.AllAttributeTypes.Length);
            Assert.AreEqual(UnitStatCatalog.SkillCount, UnitStatCatalog.NamedSkillTypes.Length);
            Assert.AreEqual(UnitStatCatalog.SkillCount + UnitStatCatalog.ExtendedDefinitions.Length,
                UnitStatCatalog.AllSkillTypes.Length);

            var seen = new HashSet<UnitStatKey>();
            foreach (var attribute in UnitStatCatalog.AllAttributeTypes)
                Assert.IsTrue(seen.Add(attribute.ToStatKey()), $"{attribute} appears twice in the catalog.");

            foreach (var skill in UnitStatCatalog.AllSkillTypes)
                Assert.IsTrue(seen.Add(skill.ToStatKey()), $"{skill} appears twice in the catalog.");

            Assert.AreEqual(UnitStatCatalog.AttributeCount + UnitStatCatalog.SkillCount +
                            UnitStatCatalog.ExtendedDefinitions.Length,
                UnitStatCatalog.TrainableStatKeys.Length,
                "TrainableStatKeys must be the two named tiers plus one key per table row.");

            foreach (var key in UnitStatCatalog.TrainableStatKeys)
                Assert.IsTrue(seen.Contains(key), $"{key} is in TrainableStatKeys but in neither tier.");
        }

        /// <summary>
        ///     Driving was appended after Takedown with two reserved slots kept free for Landscaping, so
        ///     its ids and its display metadata are pinned here rather than inferred from the loops.
        /// </summary>
        [Test]
        public void Driving_UsesTheClaimedAppendOnlyIdsAndFieldCategory()
        {
            Assert.AreEqual(23, (int)UnitStatKey.Driving,
                "Driving claims UnitStatKey 23; 22 stays reserved for Landscaping.");
            Assert.AreEqual(17, (int)UnitSkillType.Driving,
                "Driving claims UnitSkillType 17; 16 stays reserved for Landscaping.");

            Assert.IsTrue(UnitStatCatalog.TryGetSkill(UnitStatKey.Driving, out var skill));
            Assert.AreEqual(UnitSkillType.Driving, skill);
            Assert.AreEqual("Driving", UnitStatCatalog.GetDisplayName(UnitStatKey.Driving));
            Assert.AreEqual(UnitStatCatalog.GetCategory(UnitStatKey.Thieving),
                UnitStatCatalog.GetCategory(UnitStatKey.Driving),
                "Driving belongs in the same category as Thieving.");
            Assert.AreEqual("Handling, top speed and crash damage behind the wheel.",
                UnitStatCatalog.GetBlurb(UnitStatKey.Driving));
        }

        /// <summary>
        ///     Electrician and Smithing are appended after Driving with the next free ids; their scope is
        ///     deliberately narrow, so the text is pinned rather than inferred.
        /// </summary>
        [Test]
        public void ElectricianAndSmithing_UseTheAppendedIdsAndNarrowScope()
        {
            Assert.AreEqual(24, (int)UnitStatKey.Electrician);
            Assert.AreEqual(18, (int)UnitSkillType.Electrician);
            Assert.AreEqual(25, (int)UnitStatKey.Smithing);
            Assert.AreEqual(19, (int)UnitSkillType.Smithing);

            Assert.IsTrue(UnitStatCatalog.TryGetSkill(UnitStatKey.Electrician, out var electrician));
            Assert.AreEqual(UnitSkillType.Electrician, electrician);
            Assert.IsTrue(UnitStatCatalog.TryGetSkill(UnitStatKey.Smithing, out var smithing));
            Assert.AreEqual(UnitSkillType.Smithing, smithing);

            Assert.AreEqual(UnitStatCatalog.GetCategory(UnitStatKey.Driving),
                UnitStatCatalog.GetCategory(UnitStatKey.Electrician),
                "Electrician belongs with Driving.");
            Assert.AreEqual(UnitStatCatalog.GetCategory(UnitStatKey.Smithing),
                UnitStatCatalog.GetCategory(UnitStatKey.Mechanics),
                "Smithing belongs with Mechanics.");
            StringAssert.Contains("Hotwiring only", UnitStatCatalog.GetBlurb(UnitStatKey.Electrician));
            StringAssert.Contains("Car armour only", UnitStatCatalog.GetBlurb(UnitStatKey.Smithing));
        }

        /// <summary>Each tier member maps to a key and back to itself.</summary>
        [Test]
        public void TierMembers_RoundTripThroughTheirStatKey()
        {
            foreach (var attribute in UnitStatCatalog.AllAttributeTypes)
            {
                Assert.IsTrue(UnitStatCatalog.TryGetAttribute(attribute.ToStatKey(), out var roundTripped));
                Assert.AreEqual(attribute, roundTripped);
            }

            foreach (var skill in UnitStatCatalog.AllSkillTypes)
            {
                Assert.IsTrue(UnitStatCatalog.TryGetSkill(skill.ToStatKey(), out var roundTripped));
                Assert.AreEqual(skill, roundTripped);
            }
        }

        /// <summary>
        ///     Every stat has display metadata for the stats panels. A missing category would have put a
        ///     stat under a blank header rather than failing.
        /// </summary>
        [Test]
        public void EveryStat_HasDisplayNameAndCategory()
        {
            foreach (var key in UnitStatCatalog.TrainableStatKeys)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(UnitStatCatalog.GetDisplayName(key)),
                    $"{key} has no display name.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(UnitStatCatalog.GetCategory(key)),
                    $"{key} has no category, so it would render under a blank group header.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(UnitStatCatalog.GetBlurb(key)),
                    $"{key} has no blurb.");
            }
        }

        /// <summary>
        ///     The save DTO mirrors the stat list by hand, so a stat added to the catalog without a
        ///     matching field pair is silently never persisted. This is that alarm.
        /// </summary>
        /// <remarks>
        ///     Field naming convention: stat <c>X</c> is stored as an <c>int</c> named <c>x</c> and a
        ///     <c>float</c> named <c>xXp</c>. If the convention is ever changed deliberately, change it
        ///     here in the same commit — the point of this test is that the two lists cannot drift
        ///     without someone being told.
        /// </remarks>
        [Test]
        public void EveryNamedStat_HasLevelAndXpFieldsInTheSaveDto()
        {
            var dtoType = typeof(UnitStatsSaveData);
            var missing = new List<string>();

            foreach (var key in UnitStatCatalog.NamedTrainableStatKeys)
            {
                var pascalName = key.ToString();
                var levelFieldName = char.ToLowerInvariant(pascalName[0]) + pascalName.Substring(1);
                var xpFieldName = levelFieldName + "Xp";

                var levelField = dtoType.GetField(levelFieldName);
                if (levelField == null)
                    missing.Add($"{levelFieldName} (missing entirely)");
                else if (levelField.FieldType != typeof(int))
                    missing.Add($"{levelFieldName} (expected int, found {levelField.FieldType.Name})");

                var xpField = dtoType.GetField(xpFieldName);
                if (xpField == null)
                    missing.Add($"{xpFieldName} (missing entirely)");
                else if (xpField.FieldType != typeof(float))
                    missing.Add($"{xpFieldName} (expected float, found {xpField.FieldType.Name})");
            }

            Assert.IsEmpty(missing,
                "UnitStatsSaveData is out of step with UnitStatCatalog.NamedTrainableStatKeys. Every named " +
                "stat needs an int level field and a float xp field, or it is silently never saved or loaded:\n  " +
                string.Join("\n  ", missing));
        }

        /// <summary>
        ///     The retired Toughness save keys must not come back. Restoring them would imply Toughness
        ///     holds a level again, which is exactly the confusion the derived split removed.
        /// </summary>
        [Test]
        public void SaveDto_HasNoToughnessFields()
        {
            var dtoType = typeof(UnitStatsSaveData);

            Assert.IsNull(dtoType.GetField("toughness"),
                "UnitStatsSaveData.toughness should be gone — Toughness is derived from Constitution.");
            Assert.IsNull(dtoType.GetField("toughnessXp"),
                "UnitStatsSaveData.toughnessXp should be gone — Toughness accrues no experience.");
        }
    }
}
