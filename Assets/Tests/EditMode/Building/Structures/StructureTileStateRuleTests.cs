// One pure readiness rule for player-structure tiles (B3): a loaded world stops at TerrainReady.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class StructureTileStateRuleTests
    {
        [TestCase(StructureTileStateRule.TerrainReadyState)]
        [TestCase(StructureTileStateRule.InfrastructureReadyState)]
        [TestCase(StructureTileStateRule.ContentReadyState)]
        [TestCase(StructureTileStateRule.NavigationReadyState)]
        [TestCase(StructureTileStateRule.GameplayReadyState)]
        public void IsReadyForStructures_AcceptsTerrainReadyAndAbove(int state)
        {
            Assert.That(StructureTileStateRule.IsReadyForStructures(state), Is.True);
        }

        [TestCase(0)]
        [TestCase(StructureTileStateRule.AllocatedState)]
        [TestCase(-1)]
        public void IsReadyForStructures_RejectsBeforeTerrain(int state)
        {
            Assert.That(StructureTileStateRule.IsReadyForStructures(state), Is.False);
        }

        [Test]
        public void MirroredStages_MatchTheWorldTileStateValues()
        {
            // The mirror is the point: Zombera.Core cannot reference the World enum, so these numbers must
            // stay equal to WorldTileState.None..GameplayReady. The host passes (int)tile.State.
            Assert.That(StructureTileStateRule.AllocatedState, Is.EqualTo(1));
            Assert.That(StructureTileStateRule.TerrainReadyState, Is.EqualTo(2));
            Assert.That(StructureTileStateRule.InfrastructureReadyState, Is.EqualTo(3));
            Assert.That(StructureTileStateRule.ContentReadyState, Is.EqualTo(4));
            Assert.That(StructureTileStateRule.NavigationReadyState, Is.EqualTo(5));
            Assert.That(StructureTileStateRule.GameplayReadyState, Is.EqualTo(6));
            Assert.That(StructureTileStateRule.MinimumReadyState, Is.EqualTo(StructureTileStateRule.TerrainReadyState));
        }
    }
}
