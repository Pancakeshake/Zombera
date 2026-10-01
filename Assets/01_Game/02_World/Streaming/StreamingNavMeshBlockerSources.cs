using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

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
    ///         THE THICKENING IS ONLY APPLIED ABOVE A FLOOR. A fence (3.0 m x 0.29 m) is lifted to 0.6 m; a prop
    ///         that is already chunky is left at its authored size, because reporting every blocker as thickened
    ///         would hide the case the thickening exists for.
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
        ///     Thinnest a blocker may be in the BAKE, in metres, along the axis it is thinnest.
        /// </summary>
        /// <remarks>
        ///     Recast rasterises into voxels of roughly <c>voxelSize</c> (about 0.17 m at this project's agent
        ///     settings) and then erodes by the agent radius, so a 0.29 m fence panel is not reliably solid in the
        ///     heightfield. 0.6 m is comfortably over two voxels and under the ~1 m a person reads as "the fence
        ///     is right there", and it costs nothing in collision because it exists only in the build source.
        /// </remarks>
        private const float NavMeshBlockerMinThicknessMeters = 0.6f;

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

        /// <summary>Reused across tiles; the bake is single-threaded and non-reentrant. 4096 covers a 256 m tile
        /// holding several hundred fence runs with room to spare, and a query that exceeds it says so.</summary>
        private static readonly Collider[] BlockerQueryBuffer = new Collider[4096];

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
        public int AppendNavMeshBlockerSources(List<NavMeshBuildSource> sources, Bounds queryBounds)
        {
            _lastBlockerSourceCount = 0;
            _lastBlockerQueryOverflowed = false;
            if (!includeNavMeshBlockerSources || sources == null) return 0;
            if (navMeshBlockerLayerMask.value == 0) return 0;

            var found = Physics.OverlapBoxNonAlloc(
                queryBounds.center,
                queryBounds.extents,
                BlockerQueryBuffer,
                Quaternion.identity,
                navMeshBlockerLayerMask.value,
                QueryTriggerInteraction.Ignore);

            if (found >= BlockerQueryBuffer.Length)
            {
                // Reported rather than swallowed: a truncated blocker set leaves holes a unit can walk through,
                // and that failure looks exactly like "the blocker system does not work".
                _lastBlockerQueryOverflowed = true;
                Debug.LogWarning(
                    "[StreamingNavMeshTileService] NavMesh blocker query filled its " + BlockerQueryBuffer.Length +
                    "-collider buffer at " + queryBounds.center + "; some blockers were NOT baked into this tile. " +
                    "Raise BlockerQueryBuffer or split the tile.",
                    this);
            }

            var added = 0;
            for (var i = 0; i < found; i++)
            {
                var collider = BlockerQueryBuffer[i];
                BlockerQueryBuffer[i] = null;
                if (collider == null) continue;

                if (!TryBuildBlockerSource(collider, out var source)) continue;

                sources.Add(source);
                added++;
            }

            _lastBlockerSourceCount = added;
            return added;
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
                    size = ThickenedBlockerSize(box.size),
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
        ///     Widens a box along its THINNEST axis when it is under
        ///     <see cref="NavMeshBlockerMinThicknessMeters" />, so a fence panel survives voxelisation without a
        ///     chunky prop being inflated for no reason.
        /// </summary>
        private static Vector3 ThickenedBlockerSize(Vector3 size)
        {
            var x = Mathf.Abs(size.x);
            var y = Mathf.Abs(size.y);
            var z = Mathf.Abs(size.z);
            if (x <= y && x <= z) return new Vector3(Mathf.Max(x, NavMeshBlockerMinThicknessMeters), y, z);
            if (z <= y) return new Vector3(x, y, Mathf.Max(z, NavMeshBlockerMinThicknessMeters));
            return new Vector3(x, Mathf.Max(y, NavMeshBlockerMinThicknessMeters), z);
        }
    }
}
