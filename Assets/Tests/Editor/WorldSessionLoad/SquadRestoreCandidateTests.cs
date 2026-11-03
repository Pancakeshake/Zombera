// EditMode mirror of tools/offline-world/jobs-lab/tests/Offline/SquadRestoreCandidateTests.cs.
// The policy is Unity-free, so these cases run identically here and in the offline project; keeping the
// mirror means the file cannot drift out of the Unity compile while the offline suite stays green.
using System.Linq;
using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    public sealed class SquadRestoreCandidatePolicyTests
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

            var withoutSpawned = SquadRestoreCandidatePolicy.AssignSavedUnitIds(
                new[] { Survivor("Alpha"), Survivor("Zulu") },
                candidate => candidate,
                new[] { "saved-1" });

            Assert.AreEqual(1, withoutSpawned.Count);
            Assert.AreEqual("Alpha", withoutSpawned[0].Item.Name, "with no spawned member the ordered survivor is the fallback");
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
