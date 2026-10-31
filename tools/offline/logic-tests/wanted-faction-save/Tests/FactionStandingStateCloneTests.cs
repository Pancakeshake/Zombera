// FactionStandingState.Clone is the save/load copy step: capture must hand back an independent row that
// carries every persisted field, and restore must store a copy of the file's row. Flipping any copied
// field (notably `discovered`) silently changes what a save reloads.
using NUnit.Framework;
using Zombera.Factions;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class FactionStandingStateCloneTests
    {
        private static FactionStandingState NewState(bool discovered)
        {
            return new FactionStandingState
            {
                factionId = "faction.bandit_raiders",
                standingValue = -37,
                diplomacyState = FactionDiplomacyState.Suspicious,
                discovered = discovered,
                lastKnownRegionId = "region.north",
                lastInteractionSummary = "shot a scout"
            };
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Clone_CopiesEveryFieldIncludingDiscovered(bool discovered)
        {
            var source = NewState(discovered);

            var copy = source.Clone();

            Assert.AreNotSame(source, copy);
            Assert.AreEqual(source.factionId, copy.factionId);
            Assert.AreEqual(source.standingValue, copy.standingValue);
            Assert.AreEqual(source.diplomacyState, copy.diplomacyState);
            Assert.AreEqual(discovered, copy.discovered);
            Assert.AreEqual(source.lastKnownRegionId, copy.lastKnownRegionId);
            Assert.AreEqual(source.lastInteractionSummary, copy.lastInteractionSummary);
        }

        // Every field above is set away from its default so a Clone that drops a value cannot hide behind
        // the default matching the source. This case pins the direction of the two non-zero numerics.
        [Test]
        public void Clone_KeepsSignsAndNonDefaultValues()
        {
            var source = NewState(false);
            source.standingValue = 64;
            source.diplomacyState = FactionDiplomacyState.Allied;

            var copy = source.Clone();

            Assert.AreEqual(64, copy.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Allied, copy.diplomacyState);
            Assert.IsFalse(copy.discovered);
            Assert.AreEqual("faction.bandit_raiders", copy.factionId);
            Assert.AreEqual("region.north", copy.lastKnownRegionId);
            Assert.AreEqual("shot a scout", copy.lastInteractionSummary);
        }

        // A clone is a snapshot: mutating either row afterwards must not move the other.
        [Test]
        public void Clone_IsIndependentOfTheSource()
        {
            var source = NewState(true);

            var copy = source.Clone();
            copy.discovered = false;
            copy.standingValue = 99;
            copy.diplomacyState = FactionDiplomacyState.AtWar;

            Assert.IsTrue(source.discovered);
            Assert.AreEqual(-37, source.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Suspicious, source.diplomacyState);

            source.discovered = false;

            Assert.IsFalse(copy.discovered);
        }
    }
}
