using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    /// <summary>
    ///     Persisted per-tile NavMesh: the world-build pipeline's bake is written to disk and merely LOADED by a
    ///     playing session, instead of being thrown away and rebuilt.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. <c>QueueNavMeshStage</c> bakes the scoped tiles during the world build, through this very
    ///     class, and the bake is then dropped: <c>NavMesh.AddNavMeshData</c> registers a RAM-only native instance
    ///     and <c>_tiles</c> is a non-serialized field, so the work dies with the build session and never reaches
    ///     the shipped scene. A playing session therefore rebuilds every tile from scratch - measured on the shipped
    ///     world at 2.0-2.7 s per tile with an 80-tile queue, which is what made the "Nav Mesh" loading stage burn
    ///     its entire 45 s timeout.
    ///     </para>
    ///     <para>
    ///     WHY IT IS SAFE. The editor bake and the runtime bake are deliberately the same construction - both route
    ///     through <c>BakeTileDetailed</c> with the same sources, the same agent settings and the same
    ///     <c>NavMeshBuilder</c> call - so a cached tile is not an approximation of the runtime result, it IS the
    ///     runtime result. A NavMesh is valid at load time as long as the geometry it was built from has not moved,
    ///     and this world's terrain is authored once by the editor pipeline and only loaded at runtime.
    ///     </para>
    ///     <para>
    ///     WHY THE FILE NAME CARRIES A HASH. The cache must never be able to serve a NavMesh built from different
    ///     geometry or different build settings. Rather than trust a manifest to stay in step, every input that
    ///     changes the result is folded into the file name, so a build-settings or voxel-size change simply produces
    ///     a name that does not exist, and the caller falls back to baking. The cache can go stale in the only safe
    ///     direction: it stops being used.
    ///     </para>
    /// </remarks>
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>
        ///     Folder under a Resources root where baked tiles live. <c>Resources.Load</c> is used because it is the
        ///     same mechanism <c>MovementGroundingSettings.Active</c> already relies on, and it works identically in
        ///     the editor and in a player - the editor bake can therefore be exercised without entering play mode.
        /// </summary>
        private const string NavMeshCacheResourcesFolder = "NavMeshTiles";

        /// <summary>
        ///     Bump when the bake itself changes shape - a different source set, bounds rule or builder call. The
        ///     version is part of every file name, so a bump orphans the old files and forces a fresh bake rather
        ///     than serving geometry that no longer matches how the game builds it.
        /// </summary>
        /// <remarks>
        ///     2 (2026-09-30): static blockers on the blocker layer (fences) became NavMesh build sources. Version 1
        ///     caches were baked from TERRAIN ALONE, so serving one would hand a session a fence-free NavMesh and
        ///     the symptom - units walking through fences - would be indistinguishable from the fix not working.
        ///     <para>
        ///         3 (2026-10-01): BUILDINGS joined them. The 26 proxy prefabs gained a layer-7 shell `MeshCollider`
        ///         and lost their layer-0 footprint box, so a v2 tile is a building-free NavMesh - units still walk
        ///         through walls - and, worse, it is a building-free NavMesh the service SERVES instead of baking,
        ///         because <c>useBakedNavMeshCache</c> is on and the v2 file is right there under the name the
        ///         runtime computes. Measured: 286 cached tiles carrying two hashes, and the kept-slice tiles
        ///         (`tile_0_0`, `tile_1_1`, `tile_2_2`) present under BOTH - so the collider fix had no observable
        ///         effect in play at all. **A geometry change that the bake reads is not live until this number
        ///         moves.** The old files are orphaned, never overwritten; re-run the world-build NavMesh stage to
        ///         produce v3.
        ///     </para>
        ///     <para>
        ///         4 (2026-10-08): the FENCE CONTENT changed. Residential lots moved from a 4.00 x 3.01 m panel to
        ///         district styles - timber paling at 3.00 m pitch and Colorbond sheet at 4.00 m, both 1.85 m tall -
        ///         and industrial lots to 1.85 m chain-link. A v3 tile carries the OLD 3.01 m fence silhouette in its
        ///         static blockers, and because those blockers are what carve the walkable area, a 1.85 m fence baked
        ///         from a 3.01 m source is not merely stale-looking: the carve depth and the gap under the panel are
        ///         both wrong, so agents path around a fence shape that is no longer there. Same rule as v3 - the
        ///         geometry is not live until this moves.
        ///     </para>
        ///     <para>
        ///         5 (2026-10-28): the PLAN BLOCKER grew interior wall boxes and door-side wall boxes, and the 48
        ///         proxies in the saved World scene were re-emitted from the baked plan. A v4 tile was built from a
        ///         shell-only blocker: exterior walls block but interior walls carry no hole, and NavMesh.Raycast
        ///         across an interior wall reports blocked=False while the same raycast across an exterior wall
        ///         reports True. The plan mesh was already in the scene; only the cached NavMesh was old, so no
        ///         amount of proxy re-patching could change the served tile. Same rule as v3/v4: geometry that the
        ///         bake reads is not live until this number moves.
        ///     </para>
        ///     <para>
        ///         6 (2026-11-01): PARKED CARS gained a layer-7 NavMesh blocker box at placement. A v5 tile is a
        ///         car-free NavMesh - units walk through every parked car - and it is served by name at runtime,
        ///         where no fingerprint pass runs to notice the source list changed. Same rule as v3/v4/v5: the
        ///         holes are not live until this number moves.
        ///     </para>
        /// </remarks>
        private const int NavMeshCacheVersion = 6;

        /// <summary>
        ///     Registers cached bakes for EVERY requested agent type, or registers nothing at all.
        /// </summary>
        /// <remarks>
        ///     All-or-nothing on purpose. A partial hit would leave the tile registered from two different code
        ///     paths - cached instances already live while the async build is still in flight - and the async fallback
        ///     (<c>NoInstances</c> leads to a synchronous rebuild of the whole tile) would register them a second
        ///     time. With <c>usePrimaryAgentTypeOnly</c> this is the normal one-agent-type case anyway, so the
        ///     stricter rule costs nothing and removes a double-registration hazard.
        /// </remarks>
        private bool TryRegisterAllCachedAgentTypes(WorldTileCoord coord, HashSet<int> agentTypeIds, Bounds expectedBounds)
        {
            if (!useBakedNavMeshCache || agentTypeIds.Count == 0) return false;

            _cachedTileScratch.Clear();
            _cachedTileAgentTypeScratch.Clear();
            foreach (var agentTypeId in agentTypeIds)
            {
                var cached = TryLoadCachedTileNavMesh(coord, agentTypeId, expectedBounds);
                if (cached == null)
                {
                    // Undo the partial lookup so the caller's counters describe one decision, not a half-hit.
                    _cachedTileScratch.Clear();
                    _cachedTileAgentTypeScratch.Clear();
                    return false;
                }

                _cachedTileScratch.Add(cached);
                _cachedTileAgentTypeScratch.Add(agentTypeId);
            }

            var entry = new TileNavInstances();
            for (var i = 0; i < _cachedTileScratch.Count; i++)
            {
                var instance = NavMesh.AddNavMeshData(_cachedTileScratch[i]);
                if (!instance.valid) continue;

                entry.Datas.Add(_cachedTileScratch[i]);
                entry.Instances.Add(instance);
                entry.LoadedFromCache.Add(true);
                entry.AgentTypeIds.Add(_cachedTileAgentTypeScratch[i]);
            }

            _cachedTileScratch.Clear();
            _cachedTileAgentTypeScratch.Clear();
            if (entry.Instances.Count == 0) return false;

            _tiles[coord] = entry;
            OnTileNavMeshRegistered(coord);
            return true;
        }

        private readonly List<NavMeshData> _cachedTileScratch = new(4);
        private readonly List<int> _cachedTileAgentTypeScratch = new(4);

        /// <summary>
        ///     Whether THIS tile/agent cache read must be refused.
        /// </summary>
        /// <remarks>
        ///     A c2 fingerprint pass answers per agent type: a HIT allows the ordinary read (which still checks the
        ///     cached bounds), a MISS refuses it so the tile is rebuilt and its entry rewritten. Outside such a pass -
        ///     which is every runtime bake - the pass-wide c1 flag applies, and at runtime that flag is false, so this
        ///     is exactly the pre-c2 cache path.
        /// </remarks>
        private bool ShouldBypassCacheForAgent(int agentTypeId)
        {
#if UNITY_EDITOR
            var pass = _tileFingerprintPass;
            if (pass != null && pass.TryGetDecision(agentTypeId, out var hit)) return !hit;
#endif
            return _bypassNavMeshCacheReads;
        }

        /// <summary>
        ///     Loads the cached bake for one tile and agent type, or null when there is none for the current
        ///     geometry and settings.
        /// </summary>
        /// <remarks>
        ///     Read-only and allocation-light: the name is derived, never searched for. <c>Resources.Load</c>
        ///     returns null for a name that does not exist, which is the intended path on a cache miss, so a miss
        ///     costs one failed lookup and nothing else.
        /// </remarks>
        private NavMeshData TryLoadCachedTileNavMesh(WorldTileCoord coord, int agentTypeId, Bounds expectedBounds) =>
            TryLoadCachedTileNavMesh(coord, agentTypeId, expectedBounds, _bypassNavMeshCacheReads);

        /// <summary>The same read, with the bypass decided by the caller (a fingerprint pass answers per agent).</summary>
        private NavMeshData TryLoadCachedTileNavMesh(
            WorldTileCoord coord, int agentTypeId, Bounds expectedBounds, bool bypassed)
        {
            // CHECKED BEFORE THE MISS COUNTER, ON PURPOSE. A pipeline bake refusing the cache is not a miss: the
            // cache may hold a perfectly good entry, it is simply older than the world being built. Counting it as a
            // miss would make the pipeline's own diagnostics report the cache as broken rather than bypassed.
            if (bypassed)
            {
                _cachedTileReadsBypassed++;
                return null;
            }

            if (!useBakedNavMeshCache) return null;

            if (Application.isPlaying && _worldGenerationBackend is WorldBuilderService world &&
                world.HasRailWalkSurface(expectedBounds))
                return null;

            var path = BuildNavMeshCacheResourcePath(coord, agentTypeId);
            var cached = Resources.Load<NavMeshData>(path);
            if (cached == null)
            {
                cachedTileMisses++;
                return null;
            }

            // A NAVMESH IS ONLY VALID FOR THE GEOMETRY IT WAS BUILT FROM. The name already proves the tile, agent
            // type and build settings match; what it cannot prove is that the terrain has not been resized or moved
            // since the bake. sourceBounds is the baked geometry's extent, so comparing it against the bounds this
            // session would have baked catches exactly that, and a genuine mismatch falls back to baking instead of
            // serving a NavMesh that does not line up with the ground.
            if (!CachedBoundsMatch(cached.sourceBounds, expectedBounds))
            {
                cachedTileRejected++;
                return null;
            }

            cachedTileHits++;
            return cached;
        }

        /// <summary>
        ///     True when a cached bake lies inside the current tile's bake bounds.
        /// </summary>
        /// <remarks>
        ///     Compared with a tolerance rather than exactly: the extent is float data that has round-tripped through
        ///     serialisation, so bit-equality would reject sound caches. A real geometry change - a resized terrain,
        ///     a different tile size - moves these figures by metres, so the tolerance cannot hide one.
        /// </remarks>
        // Containment, not equality: bakes since 11-27 store sourceBounds clipped to the baked geometry (extent
        // 508 x 108 x 502 for a 516 x 804 x 516 request), so equality rejected every new bake on the next run
        // (104 of 133 tiles rebuilt each pipeline pass). A moved or resized tile still falls outside.
        private static bool CachedBoundsMatch(Bounds cached, Bounds expected)
        {
            const float toleranceMeters = 1f;
            expected.Expand(toleranceMeters * 2f);
            return expected.Contains(cached.min) && expected.Contains(cached.max);
        }

        /// <summary>Resource path (no extension) of the cached bake for one tile and agent type.</summary>
        private string BuildNavMeshCacheResourcePath(WorldTileCoord coord, int agentTypeId)
        {
            return NavMeshCacheResourcesFolder + "/tile_" + coord.X + "_" + coord.Z
                   + "_a" + agentTypeId
                   + "_" + ResolveNavMeshCacheSettingsHash().ToString("x8");
        }

        /// <summary>
        ///     Folds every input that changes the baked triangulation into one stable hash.
        /// </summary>
        /// <remarks>
        ///     Deliberately derived from the RESOLVED <see cref="NavMeshBuildSettings"/> rather than from the raw
        ///     profile fields: the settings are what the builder actually consumes, so this cannot drift when the
        ///     profile's internals or its override rules change. The service's own geometry-affecting fields are
        ///     included because they change the source set or the bake bounds without touching the profile at all.
        /// </remarks>
        private int ResolveNavMeshCacheSettingsHash()
        {
            var settings = NavMesh.GetSettingsByID(ResolvePrimaryAgentTypeId());
            ApplyActiveNavMeshBuildSettings(ref settings);

            // Accumulated in uint and folded through ONE entry point. An int accumulator with a family of
            // overloads made every fold an overload-resolution decision, and Unity's fields are a mix of int, uint
            // and float - so the table below states each conversion explicitly instead of relying on an implicit
            // one being picked.
            unchecked
            {
                var hash = 2166136261u;
                hash = FoldHash(hash, (int)NavMeshCacheVersion);
                hash = FoldHash(hash, settings.agentTypeID);
                hash = FoldHash(hash, FloatBits(settings.agentRadius));
                hash = FoldHash(hash, FloatBits(settings.agentHeight));
                hash = FoldHash(hash, FloatBits(settings.agentSlope));
                hash = FoldHash(hash, FloatBits(settings.agentClimb));
                hash = FoldHash(hash, settings.overrideVoxelSize ? 1 : 0);
                hash = FoldHash(hash, FloatBits(settings.voxelSize));
                hash = FoldHash(hash, settings.overrideTileSize ? 1 : 0);
                hash = FoldHash(hash, settings.tileSize);
                hash = FoldHash(hash, FloatBits(settings.minRegionArea));

                // Geometry-affecting service fields: changing any of these changes the built triangles, so they must
                // change the name even though they never touch the profile.
                hash = FoldHash(hash, useTileLocalTerrainSourcesOnly ? 1 : 0);
                hash = FoldHash(hash, includeAllowlistedTunnelFloorSources ? 1 : 0);
                hash = FoldHash(hash, usePrimaryAgentTypeOnly ? 1 : 0);
                hash = FoldHash(hash, includeNavMeshBlockerSources ? 1 : 0);
                hash = FoldHash(hash, navMeshBlockerLayerMask.value);
                hash = FoldHash(hash, navMeshBlockerArea);

                return (int)hash;
            }
        }

        /// <summary>The agent type a cached tile is keyed by, matching <c>CollectAgentTypeIds</c>' primary path.</summary>
        private int ResolvePrimaryAgentTypeId() => primaryAgentTypeId;

        /// <summary>One FNV-1a step. The only hash primitive, so no call site is an overload decision.</summary>
        private static uint FoldHash(uint hash, int value) => unchecked((hash ^ (uint)value) * 16777619u);

        /// <summary>Folds a float by its exact bit pattern, so any change to the value changes the name.</summary>
        private static int FloatBits(float value) => System.BitConverter.SingleToInt32Bits(value);

        /// <summary>
        ///     Files the cache has served, missed and rejected, for the bake report and diagnostics.
        /// </summary>
        /// <remarks>
        ///     Reported rather than merely counted because the whole point of the cache is to remove work, and a
        ///     silent regression to "always misses" would look exactly like a fast, correct world.
        /// </remarks>
        public int CachedTileHits => cachedTileHits;

        public int CachedTileMisses => cachedTileMisses;

        public int CachedTileRejections => cachedTileRejected;

        /// <summary>Cache reads the world-build pipeline refused, because it must bake fresh rather than reuse.</summary>
        /// <remarks>
        ///     Separate from <see cref="CachedTileMisses" /> so a pipeline bake cannot be read as "the cache is
        ///     empty". A bypassing pass should report a bypass count equal to the number of agent-type lookups it
        ///     attempted and a miss count of zero.
        /// </remarks>
        public int CachedTileReadsBypassed => _cachedTileReadsBypassed;

        /// <summary>Clears the hit/miss counters so one measurement is not contaminated by an earlier pass.</summary>
        public void ResetNavMeshCacheCounters()
        {
            cachedTileHits = 0;
            cachedTileMisses = 0;
            cachedTileRejected = 0;
            _cachedTileReadsBypassed = 0;
        }

        /// <summary>
        ///     When true <see cref="TryLoadCachedTileNavMesh" /> refuses every read, so the caller builds with Recast.
        /// </summary>
        /// <remarks>
        ///     NON-SERIALIZED and set only by the world-build pipeline's synchronous bake, which clears it in a
        ///     finally. A serialized flag would be a second source of truth for a decision that is true for exactly
        ///     one method call; keeping it a transient field means it cannot be left on in a saved scene.
        /// </remarks>
        private bool _bypassNavMeshCacheReads;

        private int cachedTileHits;
        private int cachedTileMisses;
        private int cachedTileRejected;
        private int _cachedTileReadsBypassed;
    }
}
