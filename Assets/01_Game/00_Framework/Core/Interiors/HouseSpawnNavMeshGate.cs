namespace Zombera.Interiors
{
    /// <summary>
    ///     What a house-spawn attempt may do now. Pure: no Unity calls, so it is tested offline.
    /// </summary>
    public enum HouseSpawnPickDecision
    {
        /// <summary>The attempt must not pick: not spawning in a house, or a save is being loaded.</summary>
        Skip,

        /// <summary>A provisional attempt may not pick before the runtime NavMesh is ready.</summary>
        Refuse,

        /// <summary>The pick may run now.</summary>
        Pick,

        /// <summary>The final attempt must wait for the runtime NavMesh: the scene is streamed, so one is coming.</summary>
        RetryWhenReady,
    }

    /// <summary>
    ///     Decides whether a house-spawn pick may run. Pure: no Unity calls, so it is tested offline.
    /// </summary>
    public static class HouseSpawnNavMeshGate
    {
        /// <summary>
        ///     The order is the contract: a save never picks (it restores its home by key elsewhere); a ready
        ///     NavMesh always allows the pick; a provisional attempt waits; only a final attempt may pick with no
        ///     NavMesh, and only when the scene has no stream to wait for.
        /// </summary>
        public static HouseSpawnPickDecision Decide(
            bool spawnInHouse,
            bool isLoadingSave,
            bool isFinalSpawn,
            bool isStreamedWorld,
            bool runtimeNavMeshReady)
        {
            if (!spawnInHouse || isLoadingSave) return HouseSpawnPickDecision.Skip;
            if (runtimeNavMeshReady) return HouseSpawnPickDecision.Pick;
            if (!isFinalSpawn) return HouseSpawnPickDecision.Refuse;
            if (!isStreamedWorld) return HouseSpawnPickDecision.Pick;
            return HouseSpawnPickDecision.RetryWhenReady;
        }

        /// <summary>
        ///     Keeps the retry polling while the NavMesh is not ready, the player is alive, and the bound has not
        ///     been reached. Ready first: a ready NavMesh stops the wait even if the bound has elapsed.
        /// </summary>
        public static bool ShouldKeepWaiting(
            float elapsedSeconds,
            float boundSeconds,
            bool runtimeNavMeshReady,
            bool playerAlive)
        {
            if (runtimeNavMeshReady) return false;
            if (!playerAlive) return false;
            return elapsedSeconds < boundSeconds;
        }
    }
}
