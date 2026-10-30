// Pure fingerprint fold for the world-build NavMesh tile cache.
//
// WHY THIS EXISTS. The cache file name carries only a SETTINGS hash (StreamingNavMeshTileService.NavMeshCache ->
// ResolveNavMeshCacheSettingsHash), and Physics.OverlapBoxNonAlloc decides a tile's blocker set, so the only complete
// way to know whether a tile's bake inputs changed is to fingerprint the exact source list the bake will consume.
// c1 solved the stale-tile half by bypassing every cache read, which re-baked all 143 scoped tiles at 881.7 s. This is
// the other half: identical inputs reuse the existing asset, changed inputs rebuild it.
//
// WHY THE SOURCE LIST, NOT "THE SCENE". BuildTileDetailed builds `sources` from the tile's terrain, allowlisted tunnel
// floors and the layer-7 blocker query, then hands exactly that list to NavMeshBuilder.BuildNavMeshData. Fingerprinting
// that list is complete by construction: a geometry change the bake cannot see cannot re-bake a tile, and anything the
// bake CAN see has a per-source hash here. Nothing is hand-picked.
//
// WHY ORDER-INDEPENDENT. Physics.OverlapBoxNonAlloc does not guarantee result order. An order-sensitive fold would
// produce a different fingerprint for the same tile on consecutive builds, i.e. a random re-bake. So the per-source
// hashes are SORTED before they are folded. Duplicates are kept, so two identical sources hash differently from one -
// a plain XOR would cancel them.
//
// WHY IT IS PURE. No UnityEngine, no UnityEditor, no UnityEngine.AI. The fold and the manifest HIT rule run in an
// offline NUnitLite host (artifacts/navmesh-fix/stage-c2/tests/NavMeshTileFingerprintTests), which is the only way to
// exercise "every single input changes the result" without a running editor and a 881 s bake.

namespace Zombera.World
{
    /// <summary>
    ///     The whole per-tile bake fingerprint: one FNV-1a 64 fold over settings, agent type, bake bounds and the
    ///     sorted per-source hashes, plus the cache-manifest HIT rule.
    /// </summary>
    /// <remarks>
    ///     Every method takes primitives only. The editor layer in
    ///     <c>StreamingNavMeshTileService.TileFingerprint.cs</c> reads TerrainData and Mesh and feeds the results here,
    ///     so the risky part (deciding what a source contributes) is testable and the Unity part stays thin.
    /// </remarks>
    public static class NavMeshTileFingerprintRules
    {
        /// <summary>FNV-1a 64 offset basis. The single seed of every hash here.</summary>
        public const ulong Seed = 14695981039346656037UL;

        /// <summary>How many floats a <c>Matrix4x4</c> contributes: all 16, not just the 12 TRS entries.</summary>
        public const int SourceTransformFloatCount = 16;

        /// <summary>FNV-1a 64 prime. Kept private so there is one definition of the algorithm.</summary>
        private const ulong Prime = 1099511628211UL;

        /// <summary>One FNV-1a step over all eight bytes of <paramref name="value" />.</summary>
        public static ulong Fold(ulong hash, ulong value)
        {
            unchecked
            {
                for (var byteIndex = 0; byteIndex < 8; byteIndex++)
                {
                    hash ^= (byte)(value >> (byteIndex * 8));
                    hash *= Prime;
                }

                return hash;
            }
        }

        /// <summary>Folds an int by its 32-bit pattern, zero-extended, so a sign change changes the hash.</summary>
        public static ulong FoldInt(ulong hash, int value) => Fold(hash, unchecked((uint)value));

        /// <summary>Folds a bool as 0/1 rather than leaving a branch at every call site.</summary>
        public static ulong FoldBool(ulong hash, bool value) => Fold(hash, value ? 1UL : 0UL);

        /// <summary>Folds a float by its exact bit pattern, so 0.0 and -0.0 differ, as do two nearby values.</summary>
        public static ulong FoldFloat(ulong hash, float value) =>
            Fold(hash, unchecked((uint)System.BitConverter.SingleToInt32Bits(value)));

        /// <summary>
        ///     Hashes ONE <c>NavMeshBuildSource</c>: shape, area, all 16 transform floats, size and the source object's
        ///     content.
        /// </summary>
        /// <param name="transform16">
        ///     The source's <c>Matrix4x4</c> as 16 floats, in any fixed order. Null or short is folded as a distinct
        ///     sentinel rather than silently skipping the transform.
        /// </param>
        /// <param name="contentHash">
        ///     Hash of the source OBJECT's content (TerrainData heightmap/holes, or Mesh vertices/indices), computed by
        ///     the editor layer - or a weak asset-dependency/bounds hash when the content cannot be read.
        /// </param>
        public static ulong HashSource(
            int shape,
            int area,
            float[] transform16,
            float sizeX,
            float sizeY,
            float sizeZ,
            ulong contentHash)
        {
            var hash = Seed;
            hash = FoldInt(hash, shape);
            hash = FoldInt(hash, area);

            // ALL 16, not the 12 a TRS decomposition would expose: a Matrix4x4 built by TRS or localToWorldMatrix is
            // what the builder reads, so the fingerprint must see exactly those values.
            if (transform16 != null && transform16.Length >= SourceTransformFloatCount)
            {
                for (var i = 0; i < SourceTransformFloatCount; i++)
                    hash = FoldFloat(hash, transform16[i]);
            }
            else
            {
                hash = Fold(hash, 0x9E3779B97F4A7C15UL);
            }

            hash = FoldFloat(hash, sizeX);
            hash = FoldFloat(hash, sizeY);
            hash = FoldFloat(hash, sizeZ);
            return Fold(hash, contentHash);
        }

        /// <summary>
        ///     Combines per-source hashes ORDER-INDEPENDENTLY: sorts <paramref name="perSource" /> in place, then folds
        ///     the count and every hash.
        /// </summary>
        /// <remarks>
        ///     Sorting in place is deliberate - the caller passes the scratch buffer it just filled, so this allocates
        ///     nothing per tile. The count is folded FIRST so adding or removing a source changes the result even if
        ///     the remaining hashes were unchanged; duplicates are preserved, so two identical sources are not one.
        /// </remarks>
        public static ulong CombineSourceHashes(ulong[] perSource, int count)
        {
            if (perSource == null || count <= 0) return FoldInt(Seed, 0);
            if (count > perSource.Length) count = perSource.Length;

            System.Array.Sort(perSource, 0, count);

            var hash = FoldInt(Seed, count);
            for (var i = 0; i < count; i++)
                hash = Fold(hash, perSource[i]);

            return hash;
        }

        /// <summary>
        ///     The fingerprint one tile and one agent type is cached under.
        /// </summary>
        /// <param name="settingsHash">
        ///     <c>ResolveNavMeshCacheSettingsHash()</c>: the resolved NavMeshBuildSettings plus NavMeshCacheVersion and
        ///     the service's source-set fields. Folding it means a settings change or a version bump changes EVERY
        ///     fingerprint as well as the manifest file name.
        /// </param>
        public static ulong ComputeFingerprint(
            int settingsHash,
            int agentTypeId,
            float centerX,
            float centerY,
            float centerZ,
            float sizeX,
            float sizeY,
            float sizeZ,
            ulong[] perSource,
            int sourceCount)
        {
            var hash = FoldInt(Seed, settingsHash);
            hash = FoldInt(hash, agentTypeId);

            // The bake bounds are an input to BuildNavMeshData, and the profile's padding / vertical half extent reach
            // it only through these six floats. Folding the RESULT keeps the profile fields out of the fingerprint.
            hash = FoldFloat(hash, centerX);
            hash = FoldFloat(hash, centerY);
            hash = FoldFloat(hash, centerZ);
            hash = FoldFloat(hash, sizeX);
            hash = FoldFloat(hash, sizeY);
            hash = FoldFloat(hash, sizeZ);

            return Fold(hash, CombineSourceHashes(perSource, sourceCount));
        }

        /// <summary>
        ///     True when a manifest entry may serve this tile: same fingerprint, asset still present, and identical
        ///     byte length and last-write UTC ticks to what was recorded at write time.
        /// </summary>
        /// <remarks>
        ///     The length and ticks are what catch an asset overwritten by a different bake generation without the
        ///     manifest being updated (a clone, a tool, a failed pass). They are compared exactly, not with a
        ///     tolerance: this is metadata, not geometry, so an equality check is both correct and cheap.
        /// </remarks>
        public static bool IsManifestHit(
            ulong fingerprint,
            ulong entryFingerprint,
            bool assetExists,
            long entryLengthBytes,
            long fileLengthBytes,
            long entryLastWriteUtcTicks,
            long fileLastWriteUtcTicks) =>
            assetExists
            && fingerprint == entryFingerprint
            && entryLengthBytes == fileLengthBytes
            && entryLastWriteUtcTicks == fileLastWriteUtcTicks;
    }
}
