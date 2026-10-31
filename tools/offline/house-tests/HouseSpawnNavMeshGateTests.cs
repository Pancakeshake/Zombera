// Pure offline tests for the house-spawn pick gate. The gate is linked from the delivered overlay, so this
// exercises exactly the file in manifest-30.txt; no UnityEngine types are involved.

using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Interiors;
using static Zombera.Interiors.HouseSpawnPickDecision;

namespace Zombera.HouseTests
{
    [TestFixture]
    public sealed class HouseSpawnNavMeshGateTests
    {
        // Indexed by spawnInHouse, isLoadingSave, isFinalSpawn, isStreamedWorld, runtimeNavMeshReady, in that
        // nesting order (each a 0/1 loop). This table is the contract, written independently of Decide's body.
        private static readonly HouseSpawnPickDecision[] ExpectedByCombination =
        {
            // spawnInHouse=false: Skip for every other input.
            Skip, Skip, Skip, Skip, Skip, Skip, Skip, Skip,
            Skip, Skip, Skip, Skip, Skip, Skip, Skip, Skip,
            // spawnInHouse=true, isLoadingSave=false, isFinalSpawn=false.
            Refuse, Pick, Refuse, Pick,
            // spawnInHouse=true, isLoadingSave=false, isFinalSpawn=true.
            Pick, Pick, RetryWhenReady, Pick,
            // spawnInHouse=true, isLoadingSave=true: Skip for every other input.
            Skip, Skip, Skip, Skip, Skip, Skip, Skip, Skip,
        };

        [Test]
        public void Decide_CoversAllThirtyTwoInputCombinations()
        {
            var failures = new List<string>();
            var index = 0;

            for (var spawnInHouse = 0; spawnInHouse < 2; spawnInHouse++)
            for (var isLoadingSave = 0; isLoadingSave < 2; isLoadingSave++)
            for (var isFinalSpawn = 0; isFinalSpawn < 2; isFinalSpawn++)
            for (var isStreamedWorld = 0; isStreamedWorld < 2; isStreamedWorld++)
            for (var runtimeNavMeshReady = 0; runtimeNavMeshReady < 2; runtimeNavMeshReady++)
            {
                var actual = HouseSpawnNavMeshGate.Decide(
                    spawnInHouse != 0,
                    isLoadingSave != 0,
                    isFinalSpawn != 0,
                    isStreamedWorld != 0,
                    runtimeNavMeshReady != 0);

                if (actual != ExpectedByCombination[index])
                {
                    failures.Add(
                        "spawnInHouse=" + spawnInHouse + " isLoadingSave=" + isLoadingSave +
                        " isFinalSpawn=" + isFinalSpawn + " isStreamedWorld=" + isStreamedWorld +
                        " runtimeNavMeshReady=" + runtimeNavMeshReady + ": expected " +
                        ExpectedByCombination[index] + ", got " + actual);
                }

                index++;
            }

            Assert.That(index, Is.EqualTo(32));
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [Test]
        public void Decide_EarlyNavMeshOnProvisionalAttempt_RefusesWhateverTheStreamFlag()
        {
            // The 13:20 run: provisional, not ready, streamed flag either way, must give Refuse.
            Assert.That(HouseSpawnNavMeshGate.Decide(true, false, false, false, false), Is.EqualTo(Refuse));
            Assert.That(HouseSpawnNavMeshGate.Decide(true, false, false, true, false), Is.EqualTo(Refuse));
        }

        [Test]
        public void Decide_NoNavMeshNormalRoute_RefusesProvisionalThenPicksWhenFinalAndReady()
        {
            Assert.That(HouseSpawnNavMeshGate.Decide(true, false, false, false, false), Is.EqualTo(Refuse));
            Assert.That(HouseSpawnNavMeshGate.Decide(true, false, true, false, true), Is.EqualTo(Pick));
        }

        [Test]
        public void Decide_FinalBeforeStream_RetriesWhenReady()
        {
            Assert.That(HouseSpawnNavMeshGate.Decide(true, false, true, true, false), Is.EqualTo(RetryWhenReady));
        }

        [Test]
        public void Decide_NoStreamEver_PicksOnFinalAttempt()
        {
            Assert.That(HouseSpawnNavMeshGate.Decide(true, false, true, false, false), Is.EqualTo(Pick));
        }

        [Test]
        public void Decide_LoadedSave_SkipsForEveryOtherInput()
        {
            for (var spawnInHouse = 0; spawnInHouse < 2; spawnInHouse++)
            for (var isFinalSpawn = 0; isFinalSpawn < 2; isFinalSpawn++)
            for (var isStreamedWorld = 0; isStreamedWorld < 2; isStreamedWorld++)
            for (var runtimeNavMeshReady = 0; runtimeNavMeshReady < 2; runtimeNavMeshReady++)
            {
                var actual = HouseSpawnNavMeshGate.Decide(
                    spawnInHouse != 0,
                    true,
                    isFinalSpawn != 0,
                    isStreamedWorld != 0,
                    runtimeNavMeshReady != 0);

                Assert.That(actual, Is.EqualTo(Skip),
                    "a loaded save must never pick: spawnInHouse=" + spawnInHouse +
                    " isFinalSpawn=" + isFinalSpawn + " isStreamedWorld=" + isStreamedWorld +
                    " runtimeNavMeshReady=" + runtimeNavMeshReady);
            }
        }

        [Test]
        public void ShouldKeepWaiting_Ready_Stops()
        {
            Assert.That(HouseSpawnNavMeshGate.ShouldKeepWaiting(0f, 30f, true, true), Is.False);
            Assert.That(HouseSpawnNavMeshGate.ShouldKeepWaiting(30f, 30f, true, true), Is.False);
        }

        [Test]
        public void ShouldKeepWaiting_BoundReached_Stops()
        {
            Assert.That(HouseSpawnNavMeshGate.ShouldKeepWaiting(30f, 30f, false, true), Is.False);
            Assert.That(HouseSpawnNavMeshGate.ShouldKeepWaiting(30.25f, 30f, false, true), Is.False);
            Assert.That(HouseSpawnNavMeshGate.ShouldKeepWaiting(0f, 0f, false, true), Is.False);
        }

        [Test]
        public void ShouldKeepWaiting_PlayerGone_Stops()
        {
            Assert.That(HouseSpawnNavMeshGate.ShouldKeepWaiting(0f, 30f, false, false), Is.False);
            Assert.That(HouseSpawnNavMeshGate.ShouldKeepWaiting(0.25f, 30f, false, false), Is.False);
        }

        [Test]
        public void ShouldKeepWaiting_StillWaiting_KeepsPolling()
        {
            Assert.That(HouseSpawnNavMeshGate.ShouldKeepWaiting(0f, 30f, false, true), Is.True);
            Assert.That(HouseSpawnNavMeshGate.ShouldKeepWaiting(0.25f, 30f, false, true), Is.True);
            Assert.That(HouseSpawnNavMeshGate.ShouldKeepWaiting(29.99f, 30f, false, true), Is.True);
        }
    }
}
