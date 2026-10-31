using System;
using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Tests.Skills
{
    /// <summary>
    ///     Replaces the compiler's exhaustive-switch warning for table rows: every enum member from 26
    ///     up needs a row, every row needs the matching enum pair, and the claimed ids and bases are
    ///     frozen so a wrong number cannot ship silently.
    /// </summary>
    [TestFixture]
    public sealed class UnitStatDefinitionTests
    {
        private readonly struct ClaimedRow
        {
            public ClaimedRow(int key, string name, int baseKey)
            {
                Key = key;
                Name = name;
                BaseKey = baseKey;
            }

            public int Key { get; }
            public string Name { get; }
            public int BaseKey { get; }
        }

        // PLAN.md §1. BaseKey -1 means no base. 25 is Smithing, which Vehicle owns and which is not
        // in UnitStatKey yet; the row still records the claim so the base cannot be re-pointed later.
        private static readonly ClaimedRow[] _claimed =
        {
            new(26, "Pistols", 1),
            new(27, "Rifles", 1),
            new(28, "Shotguns", 1),
            new(29, "Blades", 2),
            new(30, "Blunt", 2),
            new(31, "Polearms", 2),
            new(32, "Unarmed", -1),
            new(33, "Archery", -1),
            new(34, "Throwing", -1),
            new(35, "ShieldUse", -1),
            new(36, "DualWielding", -1),
            new(37, "Riding", -1),
            new(38, "Explosives", -1),
            new(39, "Carpentry", 4),
            new(40, "Masonry", 4),
            new(41, "Weaponsmithing", 25),
            new(42, "Armoursmithing", 25),
            new(43, "Gunsmithing", -1),
            new(44, "Tailoring", -1),
            new(45, "Leatherworking", -1),
            new(46, "Chemistry", -1),
            new(47, "Farming", -1),
            new(48, "Hunting", -1),
            new(49, "Fishing", -1),
            new(50, "Woodcutting", -1),
            new(51, "Mining", -1),
            new(52, "Taming", -1),
            new(53, "Swimming", -1),
            new(54, "Lockpicking", -1),
            new(55, "Disguise", -1),
            new(56, "Music", -1)
        };

        [Test]
        public void EveryEnumMemberFrom26HasARowAndAMatchingSkill()
        {
            foreach (UnitStatKey key in Enum.GetValues(typeof(UnitStatKey)))
            {
                if ((int)key < UnitStatCatalog.FirstExtendedKey) continue;

                Assert.That(UnitStatCatalog.TryGetDefinition(key, out var definition), Is.True,
                    key + " is in UnitStatKey but has no definition row");
                Assert.That(definition.Name, Is.EqualTo(key.ToString()), key.ToString());

                var skillId = (int)key - 6;
                Assert.That(Enum.IsDefined(typeof(UnitSkillType), skillId), Is.True,
                    key + " has no matching UnitSkillType at key - 6");
                Assert.That(((UnitSkillType)skillId).ToString(), Is.EqualTo(key.ToString()));
            }
        }

        [Test]
        public void EveryProductionRowHasAMatchingEnumAndSkillMember()
        {
            foreach (var definition in UnitStatCatalog.ExtendedDefinitions)
            {
                Assert.That(Enum.IsDefined(typeof(UnitStatKey), (int)definition.Key), Is.True,
                    definition.Key + " has a row but no UnitStatKey member");
                Assert.That(definition.Name, Is.EqualTo(definition.Key.ToString()));

                var skillId = (int)definition.Key - 6;
                Assert.That(Enum.IsDefined(typeof(UnitSkillType), skillId), Is.True,
                    definition.Key + " has no matching UnitSkillType at key - 6");
                Assert.That(((UnitSkillType)skillId).ToString(), Is.EqualTo(definition.Name));
            }
        }

        [Test]
        public void ClaimedIdsAndBasesAreFrozen()
        {
            // The table ships empty, so this checks whatever has landed rather than requiring all
            // 31 ids. When a row or enum member is added, a wrong number or base fails here.
            foreach (var definition in UnitStatCatalog.ExtendedDefinitions)
            {
                var row = FindByKey((int)definition.Key);
                Assert.That(row.HasValue, Is.True,
                    definition.Key + " (" + definition.Name + ") is not in the frozen claimed-id table");
                Assert.That(definition.Name, Is.EqualTo(row.Value.Name), "id " + definition.Key + " has the wrong name");

                if (row.Value.BaseKey < 0)
                {
                    Assert.That(definition.HasBase, Is.False, definition.Name + " should have no base");
                    continue;
                }

                Assert.That(definition.HasBase, Is.True,
                    definition.Name + " should have base id " + row.Value.BaseKey);
                Assert.That((int)definition.BaseKey.Value, Is.EqualTo(row.Value.BaseKey),
                    definition.Name + " has the wrong base");
            }

            foreach (UnitStatKey key in Enum.GetValues(typeof(UnitStatKey)))
            {
                if ((int)key < UnitStatCatalog.FirstExtendedKey) continue;

                var claimed = FindByName(key.ToString());
                Assert.That(claimed.HasValue, Is.True, key + " is not in the frozen claimed-id table");
                Assert.That((int)key, Is.EqualTo(claimed.Value.Key), key + " uses the wrong id");
            }
        }

        [Test]
        public void RowsAreAscendingAndEveryTextFieldIsPresent()
        {
            var previous = UnitStatCatalog.FirstExtendedKey - 1;
            foreach (var definition in UnitStatCatalog.ExtendedDefinitions)
            {
                Assert.That((int)definition.Key, Is.GreaterThan(previous), "rows must be ascending");
                Assert.That(string.IsNullOrWhiteSpace(definition.Name), Is.False, definition.Key + " name");
                Assert.That(string.IsNullOrWhiteSpace(definition.Category), Is.False, definition.Key + " category");
                Assert.That(string.IsNullOrWhiteSpace(definition.Blurb), Is.False, definition.Key + " blurb");
                Assert.That(string.IsNullOrWhiteSpace(definition.HowToLevel), Is.False, definition.Key + " how-to-level");
                previous = (int)definition.Key;
            }
        }

        private static ClaimedRow? FindByKey(int key)
        {
            for (var i = 0; i < _claimed.Length; i++)
            {
                if (_claimed[i].Key == key) return _claimed[i];
            }

            return null;
        }

        private static ClaimedRow? FindByName(string name)
        {
            for (var i = 0; i < _claimed.Length; i++)
            {
                if (_claimed[i].Name == name) return _claimed[i];
            }

            return null;
        }
    }
}
