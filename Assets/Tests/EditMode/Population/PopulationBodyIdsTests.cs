using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     The civilian prefab id → zombie catalog body id rule: strip only the ordinal "Civilian_" prefix,
    ///     leave every other id alone. Unity-free, so the offline population gate compiles and runs it.
    /// </summary>
    [TestFixture]
    public sealed class PopulationBodyIdsTests
    {
        [Test]
        public void CivilianPrefixIsRemoved()
        {
            Assert.That(PopulationBodyIds.ToZombieBodyId("Civilian_HumanFemale_20262027"),
                Is.EqualTo("HumanFemale_20262027"));
            Assert.That(PopulationBodyIds.ToZombieBodyId("Civilian_HumanMale_0007"),
                Is.EqualTo("HumanMale_0007"));
        }

        [Test]
        public void IdWithoutThePrefixIsUnchanged()
        {
            Assert.That(PopulationBodyIds.ToZombieBodyId("HumanFemale_20262027"),
                Is.EqualTo("HumanFemale_20262027"));
            Assert.That(PopulationBodyIds.ToZombieBodyId("Zombie_HumanMale_7"),
                Is.EqualTo("Zombie_HumanMale_7"));
        }

        [Test]
        public void NullAndEmptyAreReturnedUnchanged()
        {
            Assert.That(PopulationBodyIds.ToZombieBodyId(null), Is.Null);
            Assert.That(PopulationBodyIds.ToZombieBodyId(string.Empty), Is.EqualTo(string.Empty));
        }

        [Test]
        public void PrefixInTheMiddleOfANameIsNotTouched()
        {
            Assert.That(PopulationBodyIds.ToZombieBodyId("HumanMale_Civilian_20262027"),
                Is.EqualTo("HumanMale_Civilian_20262027"));
            Assert.That(PopulationBodyIds.ToZombieBodyId("Zombie_Civilian_HumanFemale_7"),
                Is.EqualTo("Zombie_Civilian_HumanFemale_7"));
        }

        [Test]
        public void MatchingIsOrdinalSoLowercaseCivilianIsUnchanged()
        {
            Assert.That(PopulationBodyIds.ToZombieBodyId("civilian_x"), Is.EqualTo("civilian_x"));
            Assert.That(PopulationBodyIds.ToZombieBodyId("CIVILIAN_HumanMale_7"),
                Is.EqualTo("CIVILIAN_HumanMale_7"));
        }
    }
}
