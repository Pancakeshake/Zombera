using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    /// <summary>
    ///     Turns STATIC BLOCKER geometry into NavMesh build sources, so a fence is a hole in the NavMesh rather
    ///     than scenery the bake never saw.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS EXISTS. <see cref="StreamingNavMeshTileService.BuildNavMeshSources" /> fed Recast the
    ///         terrain plus allowlisted tunnel floors and nothing else, while every unit moves by NavMeshAgent
    ///         path. Fences therefore had no effect on navigation at all - measured: 51,510 fence pieces, each
    ///         carrying an enabled non-convex MeshCollider, in a world whose NavMesh is built from terrain alone.
    ///         Walking through a fence was the designed behaviour of that bake, not a collider fault.
    ///     </para>
    ///     <para>
    ///         WHY IT IS A SEPARATE SOURCE AND NOT A Collider. A collider says what PHYSICS does; this says what
    ///         NAVIGATION does, and the two want different shapes. The fence's physics box is 0.29 m thick - thin
    ///         enough that Recast's voxelisation and erosion can fail to leave a solid obstacle behind - so the
    ///         bake can thicken it to <see cref="NavMeshBlockerMinThicknessMeters" /> without touching collision.
    ///         The alternative, making the fence's BoxCollider much thicker, would push the player away from a
    ///         fence they can see and are standing against.
    ///     </para>
    ///     <para>
    ///         MEMBERSHIP IS A LAYER. Only colliders on <see cref="NavMeshBlockerLayer" /> are collected, so a
    ///         world's navigation obstacles are an explicit authored set rather than "whatever colliders happen to
    ///         exist" - which would silently bake buildings, props and every parked car into the NavMesh.
    ///     </para>
    ///     <para>
    ///         THE THICKENING IS ONLY APPLIED ABOVE A FLOOR, AND THAT FLOOR IS IN WORLD METRES. A fence
    ///         (3.0 m x 0.29 m) is lifted to 0.6 m; a prop that is already chunky is left at its authored size,
    ///         because reporting every blocker as thickened would hide the case the thickening exists for. A
    ///         collider's local size is converted to a world extent with its <c>lossyScale</c> before the floor
    ///         is applied, so a scaled house wall is not baked thinner than the floor.
    ///     </para>
    /// </remarks>
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>Layer the world's static NavMesh blockers are authored on.</summary>
        /// <remarks>
        ///     The world-build pipeline puts fence pieces on this layer
        ///     (<c>CityPrefabResidentialLotBuilder.Fences.cs</c>). Kept here, in the assembly both the pipeline
        ///     and this service reference, so there is one definition rather than a literal in two places.
        /// </remarks>
        public const int NavMeshBlockerLayer = 7;

        /// <summary>
        ///     Thinnest a blocker may be in the BAKE, in WORLD metres, along the axis it is thinnest.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         Recast rasterises into voxels of roughly <c>voxelSize</c> (about 0.17 m at this project's agent
        ///         settings) and then erodes by the agent radius, so a 0.29 m fence panel is not reliably solid in
        ///         the heightfield. 0.6 m is comfortably over two voxels and under the ~1 m a person reads as "the
        ///         fence is right there", and it costs nothing in collision because it exists only in the build
        ///         source.
        ///     </para>
        ///     <para>
        ///         WORLD metres, not collider-local metres. The box source carries the collider's
        ///         <c>lossyScale</c> in its transform, so a floor applied to the local size is multiplied by that
        ///         scale when the NavMesh is voxelised. Placed house instances are scaled in x/z to fit their lot
        ///         (<c>CityBuildingPrefabFootprintUtility.TryScaleInstanceToLotRect</c>, anisotropy up to 1.15) and
        ///         a scaled fence behaves the same way, so a local 0.6 m floor could rasterise 0.52 m thin on one
        ///         axis - under the two voxels this constant exists to guarantee.
        ///     </para>
        /// </remarks>
        private const float NavMeshBlockerMinThicknessMeters = NavMeshBlockerThickeningRules.MinThicknessMeters;

        [Header("NavMesh Blockers (walls, fences, static obstacles)")]
        [Tooltip("Bake static blockers on the blocker layer into the NavMesh, so units path around them instead of " +
                 "through them. Terrain remains the walkable surface; blockers only remove walkable area.")]
        [SerializeField]
        private bool includeNavMeshBlockerSources = true;

        [Tooltip("Layers whose colliders count as navigation blockers. Defaults to the NavMeshBlocker layer, which " +
                 "is where the world-build pipeline places fences.")]
        [SerializeField]
        private LayerMask navMeshBlockerLayerMask = 1 << NavMeshBlockerLayer;

        [Tooltip("Area a blocker is baked into. 1 = Not Walkable for the default Unity areas. Every blocker source " +
                 "overrides the area, so the layer's own default does not matter.")]
        [SerializeField]
        private int navMeshBlockerArea = 1;

        /// <summary>Colliders the buffer holds before its first growth.</summary>
        private const int BlockerQueryBufferInitialLength = 8192;

        /// <summary>
        ///     Largest the blocker query buffer may grow to. A <see cref="Collider" /> reference is 8 bytes on a
        ///     64-bit player, so the cap costs 65536 x 8 = 512 KB - and only on a tile that actually needs it.
        /// </summary>
        private const int BlockerQueryBufferMaxLength = 65536;

        /// <summary>
        ///     Reused across tiles; the bake is single-threaded and non-reentrant, so the array needs no locking.
        ///     Sized for the 1 km world tiles this project now builds (bake bounds about 1032 m), not the 256 m
        ///     tile the original 4096 was chosen for: the last full world build measured 8 tiles whose query
        ///     filled that buffer at 4097/4098 colliders, which baked those tiles with an arbitrary subset of
        ///     their fences and walls missing. It starts at 8192 and doubles while a query still fills it, up to
        ///     <see cref="BlockerQueryBufferMaxLength" />, so the cost follows the tile instead of a guess.
        /// </summary>
        private static Collider[] BlockerQueryBuffer = new Collider[BlockerQueryBufferInitialLength];

        /// <summary>Blocker sources the most recent collection added, and whether its buffer overflowed.</summary>
        private int _lastBlockerSourceCount;
        private bool _lastBlockerQueryOverflowed;

        /// <summary>True when a collection had to stop at <see cref="BlockerQueryBuffer" />'s capacity.</summary>
        public bool LastBlockerQueryOverflowed => _lastBlockerQueryOverflowed;

        /// <summary>Blocker sources in the most recent collection.</summary>
        public int LastBlockerSourceCount => _lastBlockerSourceCount;

        /// <summary>
        ///     Appends every blocker intersecting <paramref name="queryBounds" /> to <paramref name="sources" />.
        ///     Returns how many were added.
        /// </summary>
        /// <remarks>
        ///     LIVE-QUERY ONLY, for a caller that is not a tile bake (the edit-mode blocker test drives this
        ///     directly). A real bake goes through <c>BuildNavMeshSources</c>, which calls the tile overload below
        ///     and unions in the activation-independent registry - one source rule for pipeline, stream-in miss,
        ///     sync fallback and region rebake alike.
        /// </remarks>
        public int AppendNavMeshBlockerSources(List<NavMeshBuildSource> sources, Bounds queryBounds) =>
            AppendNavMeshBlockerSources(sources, queryBounds, null);

        /// <summary>
        ///     The bake's blocker collection: the live physics query, then the registry entries for this tile that
        ///     the live query did not already find.
        /// </summary>
        /// <param name="tileCoord">
        ///     The tile being baked, or null for a non-bake caller. Null means the registry is not consulted, which
        ///     is what keeps a caller outside the bake path on the pre-c5b behaviour.
        /// </param>
        private int AppendNavMeshBlockerSources(
            List<NavMeshBuildSource> sources, Bounds queryBounds, WorldTileCoord? tileCoord)
        {
            _lastBlockerSourceCount = 0;
            _lastBlockerQueryOverflowed = false;
            _lastRegistryOnlySources = 0;
            if (!includeNavMeshBlockerSources || sources == null) return 0;
            if (navMeshBlockerLayerMask.value == 0) return 0;

            var found = QueryBlockerColliders(queryBounds);

            if (found >= BlockerQueryBuffer.Length)
            {
                // Reported rather than swallowed: a truncated blocker set leaves holes a unit can walk through,
                // and that failure looks exactly like "the blocker system does not work". Reaching here means
                // the query still filled the buffer at its cap.
                _lastBlockerQueryOverflowed = true;
                Debug.LogWarning(
                    "[StreamingNavMeshTileService] NavMesh blocker query filled its " + BlockerQueryBuffer.Length +
                    "-collider buffer, the " + BlockerQueryBufferMaxLength + "-collider cap, at " +
                    queryBounds.center + "; some blockers were NOT baked into this tile. " +
                    "Split the bake bounds or raise " + nameof(BlockerQueryBufferMaxLength) + ".",
                    this);
            }

            _blockerLiveIds.Clear();
            var added = 0;
            for (var i = 0; i < found; i++)
            {
                var collider = BlockerQueryBuffer[i];
                BlockerQueryBuffer[i] = null;
                if (collider == null) continue;

                // Recorded even when the source build below rejects it: the registry would reject the same
                // collider for the same reason, so counting it as "live" changes nothing but avoids a mismatch.
                if (tileCoord.HasValue) _blockerLiveIds.Add(collider.GetInstanceID());

                if (!TryBuildBlockerSource(collider, out var source)) continue;

                sources.Add(source);
                added++;
            }

            if (tileCoord.HasValue)
            {
                // AFTER the live pass, deliberately: a tile whose blockers are all visible emits exactly the
                // sources, in exactly the order, the pre-c5b bake did - so c2's fingerprints do not move.
                var registryAdded = AppendRegistryBlockerSources(sources, queryBounds, tileCoord.Value);
                _lastRegistryOnlySources = registryAdded;
                _passRegistryOnlySources += registryAdded;
                added += registryAdded;
            }

            _lastBlockerSourceCount = added;
            return added;
        }

        /// <summary>
        ///     Runs the blocker overlap query into <see cref="BlockerQueryBuffer" />, doubling the buffer and
        ///     re-querying while the result still fills it, and returns how many colliders are now in the buffer.
        ///     Growth stops at <see cref="BlockerQueryBufferMaxLength" />, where the caller reports the overflow.
        /// </summary>
        private int QueryBlockerColliders(Bounds queryBounds)
        {
            var mask = navMeshBlockerLayerMask.value;
            var found = Physics.OverlapBoxNonAlloc(
                queryBounds.center,
                queryBounds.extents,
                BlockerQueryBuffer,
                Quaternion.identity,
                mask,
                QueryTriggerInteraction.Ignore);

            while (found >= BlockerQueryBuffer.Length && BlockerQueryBuffer.Length < BlockerQueryBufferMaxLength)
            {
                var current = BlockerQueryBuffer.Length;
                var grown = Mathf.Min(current * 2, BlockerQueryBufferMaxLength);
                BlockerQueryBuffer = new Collider[grown];
                Debug.Log(
                    "[StreamingNavMeshTileService] grew blocker query buffer " + current + " -> " + grown +
                    " at " + queryBounds.center,
                    this);

                found = Physics.OverlapBoxNonAlloc(
                    queryBounds.center,
                    queryBounds.extents,
                    BlockerQueryBuffer,
                    Quaternion.identity,
                    mask,
                    QueryTriggerInteraction.Ignore);
            }

            return found;
        }

        /// <summary>
        ///     The bake shape for one blocker: the visible mesh when there is one, so the fence's own silhouette
        ///     and its bottom gap are what Recast sees.
        /// </summary>
        private bool TryBuildBlockerSource(Collider collider, out NavMeshBuildSource source)
        {
            source = default;
            var target = collider.transform;

            var filter = target.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null)
            {
                source = new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.Mesh,
                    sourceObject = filter.sharedMesh,
                    transform = target.localToWorldMatrix,
                    area = navMeshBlockerArea
                };
                return true;
            }

            if (collider is BoxCollider box)
            {
                source = new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.Box,
                    size = ThickenedBlockerSize(box.size, target.lossyScale),
                    transform = Matrix4x4.TRS(
                        target.TransformPoint(box.center), target.rotation, target.lossyScale),
                    area = navMeshBlockerArea
                };
                return true;
            }

            if (collider is MeshCollider meshCollider && meshCollider.sharedMesh != null)
            {
                source = new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.Mesh,
                    sourceObject = meshCollider.sharedMesh,
                    transform = target.localToWorldMatrix,
                    area = navMeshBlockerArea
                };
                return true;
            }

            return false;
        }

        /// <summary>
        ///     Widens a box along its THINNEST WORLD axis when that world extent is under
        ///     <see cref="NavMeshBlockerMinThicknessMeters" />, so a fence panel survives voxelisation without a
        ///     chunky prop being inflated for no reason.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         The comparison is on <c>|size * scale|</c>, not on the local size, because the source transform
        ///         below carries <paramref name="scale" />: the floor has to describe the metres Recast will see.
        ///         The result is converted back to a local size (<c>floor / |scale|</c>) so the transform scales it
        ///         to exactly the floor. At unit scale this returns the pre-c6 value, byte for byte.
        ///     </para>
        ///     <para>
        ///         The arithmetic lives in <see cref="NavMeshBlockerThickeningRules" /> so the offline host can
        ///         test it without a scene or a Unity reference.
        ///     </para>
        /// </remarks>
        private static Vector3 ThickenedBlockerSize(Vector3 size, Vector3 scale)
        {
            NavMeshBlockerThickeningRules.ThickenedSize(
                size.x, size.y, size.z,
                scale.x, scale.y, scale.z,
                NavMeshBlockerMinThicknessMeters,
                out var x, out var y, out var z);
            return new Vector3(x, y, z);
        }
    }
}
