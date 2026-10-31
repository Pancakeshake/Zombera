using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Logic.StatsDamage
{
    /// <summary>
    ///     UnitStatCatalog is the single source of truth for the tier-to-storage-key mapping. The
    ///     numeric values below are the documented persistence contract ("Never reorder, never remove,
    ///     never renumber"), so they are asserted literally rather than through the enum.
    /// </summary>
    public sealed class StatCatalogTests
    {
        [Test]
        public void EnumValues_AreTheStablePersistenceContract()
        {
            Assert.That((int)UnitStatKey.Strength, Is.EqualTo(0));
            Assert.That((int)UnitStatKey.Toughness, Is.EqualTo(5), "the retired slot keeps its number");
            Assert.That((int)UnitStatKey.Constitution, Is.EqualTo(6));
            Assert.That((int)UnitStatKey.Stealth, Is.EqualTo(10));
            Assert.That((int)UnitStatKey.Perception, Is.EqualTo(11));
            Assert.That((int)UnitStatKey.Thieving, Is.EqualTo(18));
            Assert.That((int)UnitStatKey.Takedown, Is.EqualTo(21));
            Assert.That((int)UnitStatKey.Driving, Is.EqualTo(23));

            Assert.That((int)UnitAttributeType.Perception, Is.EqualTo(4));

            Assert.That((int)UnitSkillType.Leadership, Is.EqualTo(11));
            Assert.That((int)UnitSkillType.Takedown, Is.EqualTo(15));
            Assert.That((int)UnitSkillType.Driving, Is.EqualTo(17));
        }

        [Test]
        public void TrainableStatKeys_ContainsEveryTrainableStatAndNoReservedSlot()
        {
            // Extended.cs: NamedTrainableStatKeys (20) plus one key per production table row (6).
            Assert.That(UnitStatCatalog.TrainableStatKeys.Length,
                Is.EqualTo(UnitStatCatalog.NamedTrainableStatKeys.Length +
                           UnitStatCatalog.ExtendedDefinitions.Length));

            foreach (var attribute in UnitStatCatalog.AllAttributeTypes)
                Assert.That(UnitStatCatalog.TrainableStatKeys, Does.Contain(attribute.ToStatKey()));

            foreach (var skill in UnitStatCatalog.AllSkillTypes)
                Assert.That(UnitStatCatalog.TrainableStatKeys, Does.Contain(skill.ToStatKey()));

            Assert.That(UnitStatCatalog.TrainableStatKeys, Does.Not.Contain(UnitStatKey.Toughness));
            Assert.That(UnitStatCatalog.TrainableStatKeys, Does.Not.Contain((UnitStatKey)19));
            Assert.That(UnitStatCatalog.TrainableStatKeys, Does.Not.Contain((UnitStatKey)20));
            Assert.That(UnitStatCatalog.TrainableStatKeys, Does.Not.Contain((UnitStatKey)22));
        }

        [Test]
        public void IterationLists_MatchTheDocumentedMemberCounts()
        {
            Assert.That(UnitStatCatalog.AllAttributeTypes.Length, Is.EqualTo(UnitStatCatalog.AttributeCount));
            Assert.That(UnitStatCatalog.AllAttributeTypes.Length, Is.EqualTo(5));
            // Extended.cs appends one skill per production table row (6) to the named list (15).
            Assert.That(UnitStatCatalog.AllSkillTypes.Length,
                Is.EqualTo(UnitStatCatalog.NamedSkillTypes.Length +
                           UnitStatCatalog.ExtendedDefinitions.Length));
        }

        [Test]
        public void IsTrainable_RejectsTheRetiredSlotAndEveryEnumGap()
        {
            Assert.That(UnitStatCatalog.IsTrainable(UnitStatKey.Strength), Is.True);
            Assert.That(UnitStatCatalog.IsTrainable(UnitStatKey.Shooting), Is.True);
            Assert.That(UnitStatCatalog.IsTrainable(UnitStatKey.Driving), Is.True);

            Assert.That(UnitStatCatalog.IsTrainable(UnitStatKey.Toughness), Is.False);
            Assert.That(UnitStatCatalog.IsTrainable((UnitStatKey)19), Is.False, "reserved for Charm");
            Assert.That(UnitStatCatalog.IsTrainable((UnitStatKey)20), Is.False, "reserved for Intimidation");
            Assert.That(UnitStatCatalog.IsTrainable((UnitStatKey)22), Is.False, "reserved for Landscaping");
        }

        [Test]
        public void IsSkill_RejectsAttributesToughnessAndEnumGaps()
        {
            Assert.That(UnitStatCatalog.IsSkill(UnitStatKey.Shooting), Is.True);
            Assert.That(UnitStatCatalog.IsSkill(UnitStatKey.Driving), Is.True);

            Assert.That(UnitStatCatalog.IsSkill(UnitStatKey.Strength), Is.False);
            Assert.That(UnitStatCatalog.IsSkill(UnitStatKey.Toughness), Is.False);
            Assert.That(UnitStatCatalog.IsSkill((UnitStatKey)19), Is.False);
        }

        [Test]
        public void TryParseStatKey_AcceptsOnlyNamesOfTrainableStats()
        {
            Assert.That(UnitStatCatalog.TryParseStatKey(" Shooting ", out var shooting), Is.True);
            Assert.That(shooting, Is.EqualTo(UnitStatKey.Shooting));
            Assert.That(UnitStatCatalog.TryParseStatKey("medical", out var medical), Is.True);
            Assert.That(medical, Is.EqualTo(UnitStatKey.Medical));

            Assert.That(UnitStatCatalog.TryParseStatKey("Toughness", out _), Is.False,
                "the retired slot is not authorable");
            Assert.That(UnitStatCatalog.TryParseStatKey("Charm", out _), Is.False);
            Assert.That(UnitStatCatalog.TryParseStatKey("999", out _), Is.False);
            Assert.That(UnitStatCatalog.TryParseStatKey("   ", out _), Is.False);
            Assert.That(UnitStatCatalog.TryParseStatKey(null, out _), Is.False);
        }

        [Test]
        public void CategoryAndDisplayName_DescribeWhereTheStatIsShown()
        {
            Assert.That(UnitStatCatalog.GetCategory(UnitStatKey.Strength), Is.EqualTo("Attributes"));
            Assert.That(UnitStatCatalog.GetCategory(UnitStatKey.Shooting), Is.EqualTo("Skills — Combat"));
            Assert.That(UnitStatCatalog.GetCategory(UnitStatKey.Medical), Is.EqualTo("Skills — Support"));
            Assert.That(UnitStatCatalog.GetCategory(UnitStatKey.Engineering), Is.EqualTo("Skills — Production"));
            Assert.That(UnitStatCatalog.GetCategory(UnitStatKey.Scavenging), Is.EqualTo("Skills — Field"));
            Assert.That(UnitStatCatalog.GetCategory(UnitStatKey.Toughness), Is.EqualTo("Derived"));

            Assert.That(UnitStatCatalog.GetDisplayName(UnitStatKey.Toughness), Is.EqualTo("Toughness"));
            Assert.That(UnitStatCatalog.GetBlurb(UnitStatKey.Toughness), Does.Contain("Derived"));
        }

        [Test]
        public void MappingMethods_MapEveryTierMemberToAKeyOfTheSameName()
        {
            foreach (var attribute in UnitStatCatalog.AllAttributeTypes)
                Assert.That(attribute.ToStatKey().ToString(), Is.EqualTo(attribute.ToString()));

            foreach (var skill in UnitStatCatalog.AllSkillTypes)
                Assert.That(UnitStatCatalog.IsSkill(skill.ToStatKey()), Is.True, skill.ToString());

            Assert.That(UnitStatCatalog.TryGetAttribute(UnitStatKey.Endurance, out var endurance), Is.True);
            Assert.That(endurance, Is.EqualTo(UnitAttributeType.Endurance));
            Assert.That(UnitStatCatalog.TryGetAttribute(UnitStatKey.Driving, out _), Is.False);
        }
    }
}
