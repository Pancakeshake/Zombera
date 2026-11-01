// AsyncNavMeshDataLifetime.cs
// THE RULE THAT KEEPS AN ASYNC BAKE'S NavMeshData ALIVE.
//
// NavMeshBuilder.UpdateNavMeshDataAsync writes into the NavMeshData it was given for as long as any of
// its operations reports incomplete. Destroying that object before every operation is done is a
// use-after-free, which is why the region path already defers it: RemoveTile skips a data that
// IsDataOwnedByInFlightRegionBake still owns, and the region tick destroys it from
// DestroyOwnedRegionDatas once the operation reports done. This type is that one rule, without Unity,
// so it can be exercised by the offline NUnit host.
//
// Pure: no scene access, no NavMesh call, not even a UnityEngine using.

namespace Zombera.World
{
    /// <summary>What may happen to the NavMeshData of a bake that has been cancelled or completed.</summary>
    public enum AsyncNavMeshDataDisposal
    {
        /// <summary>Every started operation has reported done; destroy the data now.</summary>
        DestroyNow,

        /// <summary>An operation is still writing to the data; destroy it when that operation completes.</summary>
        DestroyWhenOperationsComplete
    }

    public static class AsyncNavMeshDataLifetime
    {
        /// <summary>
        ///     Decides whether data handed to <c>NavMeshBuilder.UpdateNavMeshDataAsync</c> may be destroyed.
        ///     One started-but-unfinished operation is enough to keep it alive.
        /// </summary>
        public static AsyncNavMeshDataDisposal DecideDisposal(int operationsStarted, int operationsFinished)
        {
            return operationsFinished < operationsStarted
                ? AsyncNavMeshDataDisposal.DestroyWhenOperationsComplete
                : AsyncNavMeshDataDisposal.DestroyNow;
        }
    }
}
