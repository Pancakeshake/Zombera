using NUnit.Framework;
using Zombera.World;

namespace Zombera.LogicTests.NavMeshBakeLifetime
{
    /// <summary>
    ///     The rule both async NavMesh bake paths use before destroying a NavMeshData. Finding 7 is a
    ///     destruction while NavMeshBuilder.UpdateNavMeshDataAsync is still writing to that object, so a
    ///     running operation must never read as "destroy now".
    /// </summary>
    public class AsyncNavMeshDataLifetimeTests
    {
        [Test]
        public void ARunningOperationKeepsTheDataAlive()
        {
            Assert.AreEqual(
                AsyncNavMeshDataDisposal.DestroyWhenOperationsComplete,
                AsyncNavMeshDataLifetime.DecideDisposal(1, 0));
        }

        [Test]
        public void TheLastCompletedOperationReleasesTheData()
        {
            Assert.AreEqual(
                AsyncNavMeshDataDisposal.DestroyNow,
                AsyncNavMeshDataLifetime.DecideDisposal(1, 1));
        }

        [Test]
        public void OneUnfinishedAgentTypeKeepsTheDataAlive()
        {
            Assert.AreEqual(
                AsyncNavMeshDataDisposal.DestroyWhenOperationsComplete,
                AsyncNavMeshDataLifetime.DecideDisposal(3, 2));
        }

        [Test]
        public void AllAgentTypesDoneReleasesTheData()
        {
            Assert.AreEqual(
                AsyncNavMeshDataDisposal.DestroyNow,
                AsyncNavMeshDataLifetime.DecideDisposal(3, 3));
        }

        [Test]
        public void NoOperationStartedReleasesImmediately()
        {
            Assert.AreEqual(
                AsyncNavMeshDataDisposal.DestroyNow,
                AsyncNavMeshDataLifetime.DecideDisposal(0, 0));
        }

        [Test]
        public void MoreCompletionsThanStartsStillReleases()
        {
            // Defensive: a bake whose op list was trimmed must not be parked forever.
            Assert.AreEqual(
                AsyncNavMeshDataDisposal.DestroyNow,
                AsyncNavMeshDataLifetime.DecideDisposal(2, 3));
        }
    }
}
