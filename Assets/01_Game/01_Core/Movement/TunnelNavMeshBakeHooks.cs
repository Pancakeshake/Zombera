namespace Zombera.Systems
{
    /// <summary>
    ///     Cross-assembly hook so City pipeline can request tunnel-floor NavMesh requeues
    ///     without referencing StreamingNavMeshTileService (World → City cycle).
    /// </summary>
    public static class TunnelNavMeshBakeHooks
    {
        public static System.Action RequestEnqueueOverlappingFloors;

        /// <summary>
        ///     Set by <c>StreamingNavMeshTileService</c> (World assembly) on editor load. Bakes the NavMesh
        ///     for every tile intersecting <paramref name="boundsXZ" /> and returns a human-readable report.
        ///     <paramref name="seaLevelWorldY" /> lets the bake skip tiles with no walkable surface; pass
        ///     NaN to bake every tile.
        /// </summary>
        /// <remarks>
        ///     WHY A HOOK AND NOT A DIRECT CALL. <c>QueueNavMeshStage</c> lives in Zombera.World.City, which
        ///     CANNOT reference Zombera.World - that reference already runs World → City, so the reverse is a
        ///     cycle. This is the same indirection <see cref="RequestEnqueueOverlappingFloors" /> exists for.
        ///     <para>
        ///     It is registered EDITOR-ONLY, and that is the point: in the editor nothing else will ever
        ///     promote a tile to NavigationReady, so the pipeline must bake it itself; at runtime the
        ///     streaming service bakes each tile as it streams in and a synchronous bake here would
        ///     double-build the same NavMesh. A null hook therefore means "runtime path - wait, do not bake".
        ///     </para>
        /// </remarks>
        public static System.Func<UnityEngine.Rect, float, string> BakeTilesIntersectingBounds;

        /// <summary>
        ///     Set by <c>StreamingNavMeshTileService</c> (World assembly) on editor load. Clears every NavMesh
        ///     instance, so a reset does not leave the previous build's NavMesh behind.
        /// </summary>
        /// <remarks>
        ///     WHY THE RESET MUST CALL THIS. <c>RemoveAllTiles</c> only ever ran from <c>OnDisable</c>, which
        ///     does NOT fire for a component in a scene being edited, so nothing cleared the NavMesh between
        ///     builds. Worse, the service's <c>_tiles</c> records are non-serialized, so a domain reload wipes
        ///     them while the native instances registered by <c>NavMesh.AddNavMeshData</c> survive - after
        ///     which they can never be removed through the service, and every bake STACKS on top of them.
        ///     Clearing on reset is what stops a failed or abandoned run from leaving stale NavMesh in the
        ///     scene for the next build to stack onto.
        /// </remarks>
        public static System.Action ClearBakedNavMesh;

        public static void EnqueueOverlappingFloorsIfPresent()
        {
            RequestEnqueueOverlappingFloors?.Invoke();
        }
    }
}
