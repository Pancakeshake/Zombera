using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Output-preserving reachability pre-check for <see cref="TerrainRoadPathfinder" />.
    ///     <para>
    ///     ADMISSIBILITY IS NOT SYMMETRIC. <c>TerrainRoadCostField.GetTraversalCost</c> gates an edge on
    ///     the DESTINATION cell's own slope (<c>cellSlope(to) &gt; maxSlopeRatio</c>), so u→v can be
    ///     admissible while v→u is not. It also drops both slope gates for any edge touching a pinned
    ///     endpoint cell. The pre-check therefore never models the destination-slope gate; it uses the
    ///     symmetric part of the rule and is deliberately WEAKER than the real search:
    ///     <list type="bullet">
    ///         <item>both cells traversable and carrying a height sample;</item>
    ///         <item>the undirected edge slope <c>|Δh| / step</c> within the road class's slope ratio.</item>
    ///     </list>
    ///     That graph is a subgraph of the real one, so "no path here" implies "no path in A*". The
    ///     pinned-endpoint relaxation (which can cross a slope gate) is handled at query time by adding
    ///     the endpoint clusters' touching components to each side's candidate set, and only skipping when
    ///     the two candidate sets are disjoint. If anything is unknown (an endpoint outside the labelled
    ///     graph) the search runs exactly as before.
    ///     </para>
    ///     <para>
    ///     The labels are an incrementally maintained union-find over that symmetric graph. Pinning a
    ///     soft-blocked cell makes it traversable (and gives it a height), which <see cref="TerrainRoadCostField" />
    ///     records; only those newly activated cells and their edges are unioned after the first build.
    ///     Nothing here changes a returned path, a fail reason or a diagnostic.
    ///     </para>
    /// </summary>
    public static partial class TerrainRoadPathfinder
    {
        private static class ComponentPrecheck
        {
            private const int PinScanRadius = 4;

            private static int[] _parent;
            private static byte[] _rank;
            private static bool[] _active;
            private static int _cells;
            private static TerrainRoadCostField _labelledField;
            private static float _labelledSlope = float.NaN;
            private static int _labelledRevision = -1;

            private static readonly List<int> _pending = new(64);
            private static readonly List<int> _rootsStart = new(128);
            private static readonly List<int> _rootsGoal = new(128);

            /// <summary>
            ///     True only when no admissible path can exist. O(1) once labelled, plus a small scan of
            ///     the two endpoint pin clusters.
            /// </summary>
            internal static bool ProvablyUnreachable(
                TerrainRoadCostField field, float maxSlopeRatio, Vector2 startXZ, Vector2 endXZ)
            {
                if (field == null || !field.IsValid)
                    return false;
                if (!field.TryWorldToCell(startXZ, out var startX, out var startZ) ||
                    !field.TryWorldToCell(endXZ, out var endX, out var endZ))
                    return false;
                if (!field.IsTraversable(startX, startZ) || !field.IsTraversable(endX, endZ))
                    return false;

                var cellCount = field.Width * field.Height;
                if (cellCount <= 0)
                    return false;

                EnsureLabels(field, maxSlopeRatio, cellCount);

                var startRoot = Find(field.ToIndex(startX, startZ));
                var goalRoot = Find(field.ToIndex(endX, endZ));
                if (startRoot < 0 || goalRoot < 0)
                    return false; // outside the labelled graph: let A* answer

                CollectRoots(field, startX, startZ, _rootsStart);
                CollectRoots(field, endX, endZ, _rootsGoal);
                if (_rootsStart.Count == 0 || _rootsGoal.Count == 0)
                    return false;

                for (var i = 0; i < _rootsStart.Count; i++)
                    if (_rootsGoal.Contains(_rootsStart[i]))
                        return false;

                return true;
            }

            // ------------------------------------------------------------------ labels

            private static void EnsureLabels(
                TerrainRoadCostField field, float maxSlopeRatio, int cellCount)
            {
                var slopeChanged = float.IsNaN(_labelledSlope) ||
                                   Mathf.Abs(_labelledSlope - maxSlopeRatio) >
                                   1e-6f * Mathf.Max(1f, Mathf.Abs(maxSlopeRatio));
                // Temporary hard blocks (foreign city rings) change traversability without touching the
                // field reference, so the revision is part of the cache key or labels go stale across links.
                var revisionChanged = _labelledRevision != field.TraversalRevision;

                if (!ReferenceEquals(_labelledField, field) || _cells != cellCount || slopeChanged ||
                    revisionChanged)
                {
                    Rebuild(field, maxSlopeRatio, cellCount);
                    return;
                }

                _pending.Clear();
                field.DrainNewlyTraversable(_pending);
                for (var i = 0; i < _pending.Count; i++)
                {
                    var index = _pending[i];
                    if (index < 0 || index >= _cells || _active[index])
                        continue;
                    Activate(field, index);
                }
            }

            private static void Rebuild(
                TerrainRoadCostField field, float maxSlopeRatio, int cellCount)
            {
                if (_parent == null || _parent.Length != cellCount)
                {
                    _parent = new int[cellCount];
                    _rank = new byte[cellCount];
                    _active = new bool[cellCount];
                }
                else
                {
                    System.Array.Clear(_active, 0, cellCount);
                }

                for (var i = 0; i < cellCount; i++)
                    _parent[i] = -1;

                _cells = cellCount;
                _labelledField = field;
                _labelledSlope = maxSlopeRatio;
                _labelledRevision = field.TraversalRevision;
                _pending.Clear();
                field.DrainNewlyTraversable(_pending); // already-traversable cells are picked up below

                var width = field.Width;
                for (var index = 0; index < cellCount; index++)
                {
                    var x = index % width;
                    var z = index / width;
                    if (field.IsTraversable(x, z) && field.TryGetHeight(x, z, out _))
                        Activate(field, index);
                }
            }

            private static void Activate(TerrainRoadCostField field, int index)
            {
                _active[index] = true;
                _parent[index] = index;
                _rank[index] = 0;

                var width = field.Width;
                var x = index % width;
                var z = index / width;
                for (var n = 0; n < Neighbors.Length; n++)
                {
                    var nx = x + Neighbors[n].dx;
                    var nz = z + Neighbors[n].dz;
                    if (nx < 0 || nz < 0 || nx >= field.Width || nz >= field.Height)
                        continue;
                    var neighbour = field.ToIndex(nx, nz);
                    if (!_active[neighbour])
                        continue;
                    if (!Admissible(field, x, z, nx, nz, _labelledSlope))
                        continue;
                    Union(index, neighbour);
                }
            }

            private static bool Admissible(
                TerrainRoadCostField field, int ax, int az, int bx, int bz, float maxSlopeRatio)
            {
                if (!field.IsTraversable(ax, az) || !field.IsTraversable(bx, bz))
                    return false;
                if (!field.TryGetHeight(ax, az, out var ha) || !field.TryGetHeight(bx, bz, out var hb))
                    return false;

                var step = ax != bx && az != bz ? field.CellSize * 1.4142135f : field.CellSize;
                var edgeSlope = Mathf.Abs(hb - ha) / Mathf.Max(0.01f, step);
                return edgeSlope <= maxSlopeRatio;
            }

            private static int Find(int index)
            {
                if (index < 0 || index >= _cells || !_active[index])
                    return -1;

                var root = index;
                while (_parent[root] != root)
                {
                    _parent[root] = _parent[_parent[root]];
                    root = _parent[root];
                }

                return root;
            }

            private static void Union(int a, int b)
            {
                var rootA = Find(a);
                var rootB = Find(b);
                if (rootA < 0 || rootB < 0 || rootA == rootB)
                    return;

                if (_rank[rootA] < _rank[rootB])
                {
                    _parent[rootA] = rootB;
                }
                else if (_rank[rootA] > _rank[rootB])
                {
                    _parent[rootB] = rootA;
                }
                else
                {
                    _parent[rootB] = rootA;
                    _rank[rootA]++;
                }
            }

            // ------------------------------------------------------------------ endpoint closures

            /// <summary>
            ///     Components reachable from an endpoint once the pinned-endpoint relaxation is applied.
            ///     A pinned cell may cross a slope gate, so its own component and every touching
            ///     neighbour's component are candidates; pins are only ever placed within a few cells of
            ///     the two endpoints, so a fixed-radius scan sees each cluster whole.
            /// </summary>
            private static void CollectRoots(
                TerrainRoadCostField field, int cellX, int cellZ, List<int> roots)
            {
                roots.Clear();
                AddRoot(field, cellX, cellZ, roots);
                for (var dz = -PinScanRadius; dz <= PinScanRadius; dz++)
                for (var dx = -PinScanRadius; dx <= PinScanRadius; dx++)
                {
                    var px = cellX + dx;
                    var pz = cellZ + dz;
                    if (px < 0 || pz < 0 || px >= field.Width || pz >= field.Height)
                        continue;
                    if (field.IsPinned(px, pz))
                        AddPinnedRoots(field, px, pz, roots);
                }
            }

            private static void AddPinnedRoots(
                TerrainRoadCostField field, int cellX, int cellZ, List<int> roots)
            {
                AddRoot(field, cellX, cellZ, roots);
                for (var n = 0; n < Neighbors.Length; n++)
                {
                    var qx = cellX + Neighbors[n].dx;
                    var qz = cellZ + Neighbors[n].dz;
                    if (qx < 0 || qz < 0 || qx >= field.Width || qz >= field.Height)
                        continue;
                    if (!field.IsTraversable(qx, qz) || !field.TryGetHeight(qx, qz, out _))
                        continue;
                    AddRoot(field, qx, qz, roots);
                }
            }

            private static void AddRoot(TerrainRoadCostField field, int cellX, int cellZ, List<int> roots)
            {
                var root = Find(field.ToIndex(cellX, cellZ));
                if (root >= 0 && !roots.Contains(root))
                    roots.Add(root);
            }
        }
    }
}
