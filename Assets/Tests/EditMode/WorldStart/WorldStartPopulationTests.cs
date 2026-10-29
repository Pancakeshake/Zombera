// WorldStartPopulationTests.cs
// Pure rules behind the one-main-character world start. No scene, no GameObject, no play mode:
// the decision itself lives in WorldStartPopulation so the spawner and the survivor graph agree.

using NUnit.Framework;
using Zombera.Core;

namespace Zombera.Tests.EditMode.WorldStart
{
    public sealed class WorldStartPopulationTests
    {
        [TearDown]
        public void TearDown()
        {
            WorldStartPopulation.OnlyMainCharacter = false;
        }

        [Test]
        public void FreshSession_HonoursTheSwitch()
        {
            Assert.IsTrue(WorldStartPopulation.ShouldSpawnOnlyMainCharacter(true, false));
            Assert.IsFalse(WorldStartPopulation.ShouldSpawnOnlyMainCharacter(false, false));
        }

        [Test]
        public void SaveLoad_AlwaysRestoresItsPopulation()
        {
            Assert.IsFalse(WorldStartPopulation.ShouldSpawnOnlyMainCharacter(true, true),
                "a save load must restore the squad and survivors even when the switch is on");
            Assert.IsFalse(WorldStartPopulation.ShouldSpawnOnlyMainCharacter(false, true));
        }

        [Test]
        public void PreserveAbstract_OnlyWhenNothingWasMaterialised()
        {
            Assert.IsTrue(WorldStartPopulation.ShouldPreserveAbstractSurvivors(true, 0));
            Assert.IsTrue(WorldStartPopulation.ShouldPreserveAbstractSurvivors(true, -1),
                "a negative count is still nothing materialised");

            Assert.IsFalse(WorldStartPopulation.ShouldPreserveAbstractSurvivors(true, 3),
                "materialised survivors must be written back");
            Assert.IsFalse(WorldStartPopulation.ShouldPreserveAbstractSurvivors(false, 0),
                "a normal world start still converts empty regions to empty data");
            Assert.IsFalse(WorldStartPopulation.ShouldPreserveAbstractSurvivors(false, 3));
        }

        [Test]
        public void PublishedDecision_IsReadBack()
        {
            WorldStartPopulation.OnlyMainCharacter = true;
            Assert.IsTrue(WorldStartPopulation.OnlyMainCharacter);

            WorldStartPopulation.OnlyMainCharacter = false;
            Assert.IsFalse(WorldStartPopulation.OnlyMainCharacter);
        }
    }
}
