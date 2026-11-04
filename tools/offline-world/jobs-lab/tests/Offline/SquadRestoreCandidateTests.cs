// Failing-first coverage for the restore candidate order: spawned squad members must be picked before
// population survivors, officers are never candidates, and only the units that receive a saved id are the
// units the restore path enlists.
using System.Linq;
using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.Jobs.Offline
{
    public sealed class SquadRestoreCandidateTests
    {
        [Test]
        public void SpawnedMembersComeBeforePopulationSurvivors()
        {
            var ordered = SquadRestoreCandidatePolicy.Order(new[]
            {
                Survivor("Zulu"),
                Spawned("Alpha"),
                Survivor("Bravo"),
                Spawned("Delta")
            });

            CollectionAssert.AreEqual(
                new[] { "Alpha", "Delta", "Bravo", "Zulu" },
                ordered.Select(candidate => candidate.Name).ToArray());
        }

        [Test]
        public void OfficersAreExcluded()
        {
            var ordered = SquadRestoreCandidatePolicy.Order(new[]
            {
                Spawned("Spawned"),
                Officer("OfficerAlpha"),
                Survivor("SurvivorBravo"),
                Officer("OfficerCharlie")
            });

            CollectionAssert.AreEqual(
                new[] { "Spawned", "SurvivorBravo" },
                ordered.Select(candidate => candidate.Name).ToArray());
        }

        [Test]
        public void PopulationSurvivorIsUsedOnlyWhenNoSpawnedMemberIsLeft()
        {
            var withSpawned = SquadRestoreCandidatePolicy.AssignSavedUnitIds(
                new[] { Survivor("Alpha"), Spawned("Zulu") },
                candidate => candidate,
                new[] { "saved-1" });

            Assert.AreEqual(1, withSpawned.Count);
            Assert.AreEqual("Zulu", withSpawned[0].Item.Name, "a spawned member must win over a survivor");
            Assert.AreEqual("saved-1", withSpawned[0].SavedUnitId);

            var withoutSpawned = SquadRestoreCandidatePolicy.AssignSavedUnitIds(
                new[] { Survivor("Alpha"), Survivor("Zulu") },
                candidate => candidate,
                new[] { "saved-1" });

            Assert.AreEqual(1, withoutSpawned.Count);
            Assert.AreEqual("Alpha", withoutSpawned[0].Item.Name, "with no spawned member the ordered survivor is the fallback");

            var twoSlots = SquadRestoreCandidatePolicy.AssignSavedUnitIds(
                new[] { Survivor("Alpha"), Spawned("Zulu") },
                candidate => candidate,
                new[] { "saved-1", "saved-2" });

            CollectionAssert.AreEqual(
                new[] { "Zulu", "Alpha" },
                twoSlots.Select(assignment => assignment.Item.Name).ToArray(),
                "the survivor is only reached after the spawned member is consumed");
        }

        [Test]
        public void OrderIsDeterministic()
        {
            var forward = new[]
            {
                Spawned("Echo"),
                Survivor("Alpha"),
                Spawned("Bravo"),
                Survivor("Delta"),
                Spawned("Charlie")
            };
            var reverse = forward.Reverse().ToArray();

            var forwardOrder = SquadRestoreCandidatePolicy
                .Order(forward)
                .Select(candidate => candidate.Name + ":" + candidate.Priority)
                .ToArray();
            var reverseOrder = SquadRestoreCandidatePolicy
                .Order(reverse)
                .Select(candidate => candidate.Name + ":" + candidate.Priority)
                .ToArray();

            CollectionAssert.AreEqual(forwardOrder, reverseOrder);
            CollectionAssert.AreEqual(
                new[] { "Bravo:0", "Charlie:0", "Echo:0", "Alpha:1", "Delta:1" },
                forwardOrder);
        }

        [Test]
        public void EnlistedSetIsExactlyTheUnitsGivenASavedId()
        {
            var units = new[]
            {
                Spawned("Alpha"),
                Survivor("Bravo"),
                Survivor("Charlie"),
                Officer("Delta")
            };

            var assignments = SquadRestoreCandidatePolicy.AssignSavedUnitIds(
                units,
                candidate => candidate,
                new[] { "saved-alpha", "saved-bravo" });

            CollectionAssert.AreEquivalent(
                new[] { "Alpha", "Bravo" },
                assignments.Select(assignment => assignment.Item.Name).ToArray(),
                "only the units paired with a saved id may be enlisted");

            CollectionAssert.AreEqual(
                new[] { "saved-alpha", "saved-bravo" },
                assignments.Select(assignment => assignment.SavedUnitId).ToArray());

            var withBlankId = SquadRestoreCandidatePolicy.AssignSavedUnitIds(
                units,
                candidate => candidate,
                new[] { string.Empty, "saved-next" });

            Assert.AreEqual(1, withBlankId.Count, "a blank id must not consume a candidate");
            Assert.AreEqual("Alpha", withBlankId[0].Item.Name);
            Assert.AreEqual("saved-next", withBlankId[0].SavedUnitId);
        }

        private static SquadRestoreCandidate Spawned(string name)
        {
            return new SquadRestoreCandidate(name, SquadEnlistmentRole.SquadMember, true, false, false);
        }

        private static SquadRestoreCandidate Survivor(string name)
        {
            return new SquadRestoreCandidate(name, SquadEnlistmentRole.Survivor, false, true, false);
        }

        private static SquadRestoreCandidate Officer(string name)
        {
            return new SquadRestoreCandidate(name, SquadEnlistmentRole.Survivor, false, true, true);
        }
    }
}
