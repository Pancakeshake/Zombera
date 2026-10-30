// StreamingNavMeshTileService.BlockerRegistry.cs
// Scope: the ACTIVATION-INDEPENDENT per-tile blocker registry, and the union of it with the live physics query.
//
// WHY. BuildNavMeshSources gathered layer-7 blockers from Physics.OverlapBoxNonAlloc only, so a blocker vanished
// from the bake whenever physics stopped seeing it - and three unrelated systems do exactly that while the
// geometry stays in the scene:
//   * WorldTileContentIndex.ApplyKeepRect / WorldTileContentStreamer SetActive(false) on whole content roots
//     (c2 measured 34 of 143 tiles changing source count after a build; contentOff=2418 roots);
//   * FenceProxyManager disables every fence collider in a group beyond 130 m (fence LOD, not streaming);
//   * a streamed-off terrain (the tile pipeline refuses that tile, the region rebake did not - see the guard in
//     RegionRebake.Execute.cs).
// A rebake taken in any of those states bakes the blocker away. c5 researched the options and chose B2: keep a
// registry of the blockers the world builder INDEXED, binned by computed world bounds, and union it with the live
// query on every bake. The registry membership does not depend on activation, so the same source rule holds for
// the pipeline, a stream-in miss, the sync fallback and a region rebake.
//
// WHERE MEMBERSHIP COMES FROM. WorldTileContentIndex is the world builder's own record of which GameObjects belong
// to which tile. Walking its content roots and spanning objects with GetComponentsInChildren<Collider>(true) sees
// colliders on INACTIVE objects, which is the whole point. A collider NOT under an indexed root (a player-placed
// structure) is still collected by the live query, so the union covers both owners.
//
// WHY BOUNDS ARE COMPUTED, NOT collider.bounds. Collider.bounds is empty for a disabled collider and for an
// object that is inactive in the hierarchy - the exact states the registry exists for. So the bounds are computed
// from the same shape TryBuildBlockerSource will emit: the MeshFilter's mesh first, then a BoxCollider's
// centre/size through the transform, then a MeshCollider's sharedMesh. The math itself is in
// NavMeshBlockerRegistryRules, which is pure and unit-tested offline.
//
// WHY THE LIVE QUERY IS STILL RUN. It is the only thing that sees content the index does not own (player
// structures, runtime additions) and it is the pre-c5b behaviour, so a world with no index behaves exactly as it
// did. The registry is unioned in after it and deduped by collider instance, so a collider both sources see is
// emitted once and in the same order as before - which is what keeps c2's fingerprints unchanged on an all-active
// pipeline build (registryOnlySources=0 there).

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>One registered blocker: the object, its instance id for dedupe, and its computed world AABB.</summary>
        private struct BlockerRegistryEntry
        {
            public Collider Collider;
            public int InstanceId;
            public float MinX;
            public float MinY;
            public float MinZ;
            public float MaxX;
            public float MaxY;
            public float MaxZ;
        }

        private const int BlockerRegistryBinCapacity = 64;

        private readonly List<BlockerRegistryEntry> _blockerRegistry = new(16384);
        private readonly Dictionary<WorldTileCoord, List<int>> _blockerRegistryBins = new(256);
        private readonly HashSet<Collider> _blockerRegistrySeen = new();
        private readonly List<GameObject> _blockerRegistryRoots = new(256);
        private readonly List<Collider> _blockerRegistryColliderScratch = new(1024);
        private readonly List<int> _blockerRegistryIncluded = new(1024);
        private readonly HashSet<int> _blockerLiveIds = new();
        private readonly float[] _blockerRegistryMatrix = new float[16];

        private WorldTileContentIndex _blockerRegistryIndex;
        private int _blockerRegistryVersion = -1;
        private bool _blockerRegistryIndexResolved;
        private float _blockerRegistryPadding;
        private float _blockerRegistryTileSize;
        private Vector2 _blockerRegistryOrigin;
        private bool _blockerRegistryBinOverflowLogged;
        private int _lastRegistryOnlySources;
        private int _passRegistryOnlySources;

        /// <summary>Colliders the registry currently holds. Diagnostics for the slot probe and the report.</summary>
        public int BlockerRegistryColliderCount => _blockerRegistry.Count;

        /// <summary>True when the registry holds this collider, i.e. it was indexed as a layer-7 blocker.</summary>
        public bool IsBlockerRegistered(Collider collider) =>
            collider != null && _blockerRegistrySeen.Contains(collider);

        /// <summary>Sources the most recent blocker collection took from the registry but not the live query.</summary>
        public int LastRegistryOnlySourceCount => _lastRegistryOnlySources;

        /// <summary>
        ///     Builds the registry on the first bake that needs it, and rebuilds it when the content index's
        ///     membership changes. No polling: the index's <c>Version</c> is compared, and activation is
        ///     deliberately NOT a version change because the registry is activation-independent.
        /// </summary>
        private void EnsureBlockerRegistryForBake()
        {
            var index = ResolveBlockerContentIndex();
            if (index == null)
            {
                if (_blockerRegistry.Count != 0) ClearBlockerRegistry();
                return;
            }

            var padding = Mathf.Max(0f, ResolveNavMeshBakeProfile().NavMeshTileBoundsPadding);
            if (ReferenceEquals(index, _blockerRegistryIndex)
                && index.Version == _blockerRegistryVersion
                && Mathf.Approximately(padding, _blockerRegistryPadding)
                && Mathf.Approximately(index.TileSizeMeters, _blockerRegistryTileSize))
            {
                return;
            }

            RebuildBlockerRegistry(index, padding, "lazy");
        }

        /// <summary>
        ///     Rebuilds the registry for a world-build pipeline pass. The world was just regenerated, so old
        ///     references are dead; resolving the index again is part of the rebuild.
        /// </summary>
        internal void RebuildBlockerRegistryForPipelinePass()
        {
            _blockerRegistryIndexResolved = false;
            _blockerRegistryIndex = null;
            var index = ResolveBlockerContentIndex();
            var padding = Mathf.Max(0f, ResolveNavMeshBakeProfile().NavMeshTileBoundsPadding);
            RebuildBlockerRegistry(index, padding, "pipeline");
        }

        /// <summary>One log line per build: how long the scan took and how many colliders it found.</summary>
        private void RebuildBlockerRegistry(WorldTileContentIndex index, float padding, string reason)
        {
            var startedAt = Time.realtimeSinceStartup;
            ClearBlockerRegistry();

            _blockerRegistryIndex = index;
            _blockerRegistryVersion = index != null ? index.Version : -1;
            _blockerRegistryPadding = padding;

            if (index != null)
            {
                _blockerRegistryTileSize = index.TileSizeMeters > 0f ? index.TileSizeMeters : 1000f;
                _blockerRegistryOrigin = index.OriginXZ;

                for (var i = 0; i < index.TileEntryCount; i++)
                {
                    index.CopyContent(i, _blockerRegistryRoots);
                    CollectBlockersUnderRoots();
                }

                for (var i = 0; i < index.SpanningEntryCount; i++)
                {
                    CollectBlockersUnder(index.GetSpanning(i, out _));
                }

                BuildBlockerRegistryBins();
            }

            var elapsedMs = (Time.realtimeSinceStartup - startedAt) * 1000f;
            Debug.Log("[NavMeshBake] blocker registry built reason=" + reason +
                      " colliders=" + _blockerRegistry.Count +
                      " bins=" + _blockerRegistryBins.Count +
                      " buildMs=" + elapsedMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                      " index=" + (index != null ? "yes" : "none"), this);
        }

        private void ClearBlockerRegistry()
        {
            _blockerRegistry.Clear();
            _blockerRegistryBins.Clear();
            _blockerRegistrySeen.Clear();
            _blockerRegistryIncluded.Clear();
        }

        private WorldTileContentIndex ResolveBlockerContentIndex()
        {
            if (_blockerRegistryIndexResolved) return _blockerRegistryIndex;

            _blockerRegistryIndex =
                Object.FindFirstObjectByType<WorldTileContentIndex>(FindObjectsInactive.Include);
            _blockerRegistryIndexResolved = true;
            return _blockerRegistryIndex;
        }

        private void CollectBlockersUnderRoots()
        {
            for (var i = 0; i < _blockerRegistryRoots.Count; i++)
            {
                CollectBlockersUnder(_blockerRegistryRoots[i]);
            }
        }

        private void CollectBlockersUnder(GameObject root)
        {
            if (root == null) return;

            // (includeInactive = true) is the whole point: a content root outside the keep rect is inactive and
            // GetComponentsInChildren(false) would return none of its colliders.
            _blockerRegistryColliderScratch.Clear();
            root.GetComponentsInChildren(true, _blockerRegistryColliderScratch);

            for (var i = 0; i < _blockerRegistryColliderScratch.Count; i++)
            {
                TryAddBlockerRegistryEntry(_blockerRegistryColliderScratch[i]);
            }
        }

        private void TryAddBlockerRegistryEntry(Collider collider)
        {
            if (collider == null) return;
            if ((navMeshBlockerLayerMask.value & (1 << collider.gameObject.layer)) == 0) return;
            if (collider.isTrigger) return;

            // Dedupe by object: a spanning object can also sit inside an indexed area, and a collider that cannot
            // become a source is dropped from the seen set so membership stays exactly the registry's contents.
            if (!_blockerRegistrySeen.Add(collider)) return;

            if (!TryComputeBlockerWorldBounds(collider,
                    out var minX, out var minY, out var minZ, out var maxX, out var maxY, out var maxZ))
            {
                _blockerRegistrySeen.Remove(collider);
                return;
            }

            _blockerRegistry.Add(new BlockerRegistryEntry
            {
                Collider = collider,
                InstanceId = collider.GetInstanceID(),
                MinX = minX,
                MinY = minY,
                MinZ = minZ,
                MaxX = maxX,
                MaxY = maxY,
                MaxZ = maxZ
            });
        }

        /// <summary>
        ///     World AABB of the bake shape <c>TryBuildBlockerSource</c> would emit for this collider, computed
        ///     without asking whether the collider or its GameObject is active.
        /// </summary>
        private bool TryComputeBlockerWorldBounds(
            Collider collider,
            out float minX, out float minY, out float minZ,
            out float maxX, out float maxY, out float maxZ)
        {
            minX = minY = minZ = maxX = maxY = maxZ = 0f;
            var target = collider.transform;

            var filter = target.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null)
            {
                return TryTransformLocalBounds(filter.sharedMesh.bounds, target.localToWorldMatrix,
                    out minX, out minY, out minZ, out maxX, out maxY, out maxZ);
            }

            if (collider is BoxCollider box)
            {
                var half = new Vector3(
                    Mathf.Abs(box.size.x) * 0.5f,
                    Mathf.Abs(box.size.y) * 0.5f,
                    Mathf.Abs(box.size.z) * 0.5f);
                FillBlockerRegistryMatrix(target.localToWorldMatrix);
                NavMeshBlockerRegistryRules.TransformLocalBoxAabb(
                    box.center.x, box.center.y, box.center.z,
                    half.x, half.y, half.z,
                    _blockerRegistryMatrix,
                    out minX, out minY, out minZ, out maxX, out maxY, out maxZ);
                return true;
            }

            if (collider is MeshCollider meshCollider && meshCollider.sharedMesh != null)
            {
                return TryTransformLocalBounds(meshCollider.sharedMesh.bounds, target.localToWorldMatrix,
                    out minX, out minY, out minZ, out maxX, out maxY, out maxZ);
            }

            return false;
        }

        private bool TryTransformLocalBounds(
            Bounds localBounds, Matrix4x4 matrix,
            out float minX, out float minY, out float minZ,
            out float maxX, out float maxY, out float maxZ)
        {
            FillBlockerRegistryMatrix(matrix);
            var center = localBounds.center;
            var extents = localBounds.extents;
            NavMeshBlockerRegistryRules.TransformLocalBoxAabb(
                center.x, center.y, center.z,
                extents.x, extents.y, extents.z,
                _blockerRegistryMatrix,
                out minX, out minY, out minZ, out maxX, out maxY, out maxZ);
            return true;
        }

        /// <summary>
        ///     Copies <c>Matrix4x4</c>'s column-major 16 floats into the pure helper's buffer without allocating.
        /// </summary>
        private void FillBlockerRegistryMatrix(Matrix4x4 matrix)
        {
            for (var i = 0; i < 16; i++) _blockerRegistryMatrix[i] = matrix[i];
        }

        /// <summary>
        ///     Puts every registered collider in each tile bin its padded bounds touch. A collider near a seam is
        ///     in both neighbours' bins, because both bakes can see it.
        /// </summary>
        private void BuildBlockerRegistryBins()
        {
            for (var i = 0; i < _blockerRegistry.Count; i++)
            {
                var entry = _blockerRegistry[i];
                NavMeshBlockerRegistryRules.TileSpan(
                    entry.MinX, entry.MaxX, entry.MinZ, entry.MaxZ,
                    _blockerRegistryOrigin.x, _blockerRegistryOrigin.y,
                    _blockerRegistryTileSize, _blockerRegistryPadding,
                    out var minTileX, out var maxTileX, out var minTileZ, out var maxTileZ);

                var binCount = (long)(maxTileX - minTileX + 1) * (maxTileZ - minTileZ + 1);
                if (binCount > NavMeshBlockerRegistryRules.MaxBinsPerCollider)
                {
                    // A broken mesh/bounds can claim a huge span. Bin the collider where its centre is instead of
                    // allocating millions of entries; it is reported once, not swallowed.
                    if (!_blockerRegistryBinOverflowLogged)
                    {
                        _blockerRegistryBinOverflowLogged = true;
                        Debug.LogWarning(
                            "[NavMeshBake] blocker registry: a collider's computed bounds touch " + binCount +
                            " tile bins (cap " + NavMeshBlockerRegistryRules.MaxBinsPerCollider +
                            "); binning it by its centre only: " + DescribeBlockerRegistryEntry(entry), this);
                    }

                    var centerX = (entry.MinX + entry.MaxX) * 0.5f;
                    var centerZ = (entry.MinZ + entry.MaxZ) * 0.5f;
                    NavMeshBlockerRegistryRules.TileSpan(
                        centerX, centerX, centerZ, centerZ,
                        _blockerRegistryOrigin.x, _blockerRegistryOrigin.y,
                        _blockerRegistryTileSize, 0f,
                        out minTileX, out maxTileX, out minTileZ, out maxTileZ);
                }

                for (var x = minTileX; x <= maxTileX; x++)
                {
                    for (var z = minTileZ; z <= maxTileZ; z++)
                    {
                        AddBlockerRegistryBin(new WorldTileCoord(x, z), i);
                    }
                }
            }
        }

        private void AddBlockerRegistryBin(WorldTileCoord coord, int entryIndex)
        {
            if (!_blockerRegistryBins.TryGetValue(coord, out var bin))
            {
                bin = new List<int>(BlockerRegistryBinCapacity);
                _blockerRegistryBins.Add(coord, bin);
            }

            bin.Add(entryIndex);
        }

        /// <summary>
        ///     Appends the registered blockers in this tile's bin that the live query did not already find, as
        ///     bake sources. Runs after the live query, so the emitted order - and therefore every pipeline
        ///     fingerprint - is unchanged when the registry adds nothing.
        /// </summary>
        private int AppendRegistryBlockerSources(
            List<NavMeshBuildSource> sources, Bounds queryBounds, WorldTileCoord coord)
        {
            if (_blockerRegistry.Count == 0) return 0;
            if (!_blockerRegistryBins.TryGetValue(coord, out var bin) || bin.Count == 0) return 0;

            var included = _blockerRegistryIncluded;
            included.Clear();
            var layerMask = navMeshBlockerLayerMask.value;

            for (var i = 0; i < bin.Count; i++)
            {
                if (IsRegistryBlockerIncluded(_blockerRegistry[bin[i]], queryBounds, layerMask))
                    included.Add(bin[i]);
            }

            var added = 0;
            for (var i = 0; i < included.Count; i++)
            {
                var entry = _blockerRegistry[included[i]];
                if (entry.Collider == null) continue;
                if (!TryBuildBlockerSource(entry.Collider, out var source)) continue;

                sources.Add(source);
                added++;
            }

            return added;
        }

        /// <summary>
        ///     The per-bake inclusion decision for one registered collider: alive, not already found by the live
        ///     query, still on the blocker layer, not a trigger, and either enabled or LOD-disabled - then bounds
        ///     must actually intersect this bake's padded volume.
        /// </summary>
        /// <remarks>
        ///     The flags are read from the LIVE object, not from the registry snapshot: a breach disables a collider
        ///     and a reverted piece moves back to layer 0 after the registry was built, and both must take effect on
        ///     the next bake. The one thing the registry contributes is the collider's computed bounds, because
        ///     <c>collider.bounds</c> is empty while it is disabled or inactive.
        /// </remarks>
        private bool IsRegistryBlockerIncluded(
            BlockerRegistryEntry entry, Bounds queryBounds, int layerMask)
        {
            var collider = entry.Collider;
            if (collider == null) return false;
            if (_blockerLiveIds.Contains(entry.InstanceId)) return false;

            var onBlockerLayer = (layerMask & (1 << collider.gameObject.layer)) != 0;
            if (!NavMeshBlockerRegistryRules.IsIncluded(
                    true, onBlockerLayer, collider.isTrigger, collider.enabled,
                    FenceProxyManager.IsLodDisabled(collider)))
            {
                return false;
            }

            return NavMeshBlockerRegistryRules.Intersects(
                entry.MinX, entry.MinY, entry.MinZ, entry.MaxX, entry.MaxY, entry.MaxZ,
                queryBounds.min.x, queryBounds.min.y, queryBounds.min.z,
                queryBounds.max.x, queryBounds.max.y, queryBounds.max.z);
        }

        private static string DescribeBlockerRegistryEntry(BlockerRegistryEntry entry) =>
            entry.Collider != null
                ? entry.Collider.gameObject.name + " (" + entry.Collider.GetType().Name + ")"
                : "destroyed collider";
    }
}
