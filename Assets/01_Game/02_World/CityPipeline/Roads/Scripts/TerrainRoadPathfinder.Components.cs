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
    ///     <para>
    ///     Labels are cached per cost field. Rail alternates its dry and bridge grids for every search,
    ///     so a single global label set rebuilt both grids on every switch. The cache is bounded to the
    ///     two fields that can be live together; the key is the field's identity, cell count, exact slope
    ///     limit, traversal revision (hard blocks) and pin revision (soft-cell activation), never a
    ///     guessed hash of its arrays. A field that falls out of the cache is rebuilt from its current
    ///     traversal data, and the two-entry bound releases retired grids as the next plan starts.
    ///     </para>
    /// </summary>
    public static partial class TerrainRoadPathfinder
    {
        private static class ComponentPrecheck
        {
            private const int PinScanRadius = 4;

            // Dry and bridge rail grids are the only fields that alternate within one route plan. Two
            // entries also cover every single-field caller; keeping more would retain large grids for
            // no observed reuse.
            private const int MaxCachedFields = 2;

            /// <summary>
            ///     One union-find per field. <c>Parent</c> encodes activation and component size in a
            ///     single array: -1 is inactive, a non-negative value is a parent index, and a root
            ///     stores -(componentSize + 1). The two cached rail grids therefore cost 4 bytes per
            ///     cell instead of the previous parent + rank + active arrays.
            /// </summary>
            private sealed class LabelSet
            {
                public TerrainRoadCostField Field;
                public int[] Parent;
                public int Cells;
                public float Slope = float.NaN;
                public int Revision = -1;
                public int PinRevision = -1;
                public long LastUsed;
            }

            private static readonly List<LabelSet> _sets = new(MaxCachedFields);
            private static long _useTick;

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

                var labels = EnsureLabels(field, maxSlopeRatio, cellCount);

                var startRoot = Find(labels, field.ToIndex(startX, startZ));
                var goalRoot = Find(labels, field.ToIndex(endX, endZ));
                if (startRoot < 0 || goalRoot < 0)
                    return false; // outside the labelled graph: let A* answer

                CollectRoots(labels, field, startX, startZ, _rootsStart);
                CollectRoots(labels, field, endX, endZ, _rootsGoal);
                if (_rootsStart.Count == 0 || _rootsGoal.Count == 0)
                    return false;

                for (var i = 0; i < _rootsStart.Count; i++)
                    if (_rootsGoal.Contains(_rootsStart[i]))
                        return false;

                return true;
            }

            // ------------------------------------------------------------------ labels

            private static LabelSet EnsureLabels(
                TerrainRoadCostField field, float maxSlopeRatio, int cellCount)
            {
                var labels = FindSet(field);
                if (labels == null)
                {
                    labels = AcquireSet();
                    Rebuild(labels, field, maxSlopeRatio, cellCount);
                }
                else if (labels.Cells != cellCount || labels.Slope != maxSlopeRatio ||
                         labels.Revision != field.TraversalRevision)
                {
                    // Hard blocks (foreign city rings) change traversability in place, and a different
                    // slope limit changes which edges are labelled, so either invalidates the build.
                    // The slope key is exact: it is derived deterministically from the road class, and
                    // a near-equal limit is not a safe reason to reuse an admissibility partition.
                    Rebuild(labels, field, maxSlopeRatio, cellCount);
                }
                else
                {
                    // Pins can only add traversable cells. The field appends those activations and
                    // bumps PinRevision; a clear only removes the query-time endpoint relaxation, so
                    // the labels themselves stay valid (and remain a conservative superset).
                    ApplyNewlyTraversable(labels, field);
                }

                labels.LastUsed = ++_useTick;
                return labels;
            }

            private static LabelSet FindSet(TerrainRoadCostField field)
            {
                for (var i = 0; i < _sets.Count; i++)
                    if (ReferenceEquals(_sets[i].Field, field))
                        return _sets[i];
                return null;
            }

            private static LabelSet AcquireSet()
            {
                if (_sets.Count < MaxCachedFields)
                {
                    var added = new LabelSet();
                    _sets.Add(added);
                    return added;
                }

                var oldest = _sets[0];
                for (var i = 1; i < _sets.Count; i++)
                    if (_sets[i].LastUsed < oldest.LastUsed)
                        oldest = _sets[i];
                return oldest;
            }

            private static void Rebuild(
                LabelSet labels, TerrainRoadCostField field, float maxSlopeRatio, int cellCount)
            {
                if (labels.Parent == null || labels.Parent.Length != cellCount)
                    labels.Parent = new int[cellCount];
                for (var i = 0; i < cellCount; i++)
                    labels.Parent[i] = -1;

                labels.Field = field;
                labels.Cells = cellCount;
                labels.Slope = maxSlopeRatio;
                labels.Revision = field.TraversalRevision;
                labels.PinRevision = field.PinRevision;
                _pending.Clear();
                field.DrainNewlyTraversable(_pending); // already-traversable cells are picked up below

                var width = field.Width;
                for (var index = 0; index < cellCount; index++)
                {
                    var x = index % width;
                    var z = index / width;
                    if (field.IsTraversable(x, z) && field.TryGetHeight(x, z, out _))
                        Activate(labels, field, index);
                }
            }

            private static void ApplyNewlyTraversable(LabelSet labels, TerrainRoadCostField field)
            {
                if (labels.PinRevision == field.PinRevision)
                    return;

                labels.PinRevision = field.PinRevision;
                _pending.Clear();
                field.DrainNewlyTraversable(_pending);
                for (var i = 0; i < _pending.Count; i++)
                {
                    var index = _pending[i];
                    if (index < 0 || index >= labels.Cells || labels.Parent[index] != -1)
                        continue;
                    Activate(labels, field, index);
                }
            }

            private static void Activate(LabelSet labels, TerrainRoadCostField field, int index)
            {
                labels.Parent[index] = -2; // singleton root: -(1 + 1)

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
                    if (labels.Parent[neighbour] == -1)
                        continue;
                    if (!Admissible(field, x, z, nx, nz, labels.Slope))
                        continue;
                    Union(labels, index, neighbour);
                }
            }

            private static bool Admissible(
                TerrainRoadCostField field, int ax, int az, int bx, int bz, float maxSlopeRatio)
            {
                if (!field.IsTraversable(ax, az) || !field.IsTraversable(bx, bz))
                    return false;
                if (!field.TryGetHeight(ax, az, out var ha) || !field.TryGetHeight(bx, bz, out var hb))
                    return false;
                if (field.IsBridgeCell(ax, az) || field.IsBridgeCell(bx, bz))
                    return true;

                var step = ax != bx && az != bz ? field.CellSize * 1.4142135f : field.CellSize;
                var edgeSlope = Mathf.Abs(hb - ha) / Mathf.Max(0.01f, step);
                return edgeSlope <= maxSlopeRatio;
            }

            private static int Find(LabelSet labels, int index)
            {
                if (index < 0 || index >= labels.Cells || labels.Parent[index] == -1)
                    return -1;

                var root = index;
                while (labels.Parent[root] >= 0)
                    root = labels.Parent[root];

                while (index != root)
                {
                    var parent = labels.Parent[index];
                    labels.Parent[index] = root;
                    index = parent;
                }

                return root;
            }

            private static void Union(LabelSet labels, int a, int b)
            {
                var rootA = Find(labels, a);
                var rootB = Find(labels, b);
                if (rootA < 0 || rootB < 0 || rootA == rootB)
                    return;

                // Root values are negative sizes; attach the smaller component to the larger one.
                if (labels.Parent[rootA] > labels.Parent[rootB])
                {
                    var swap = rootA;
                    rootA = rootB;
                    rootB = swap;
                }

                labels.Parent[rootA] += labels.Parent[rootB];
                labels.Parent[rootB] = rootA;
            }

            // ------------------------------------------------------------------ endpoint closures

            /// <summary>
            ///     Components reachable from an endpoint once the pinned-endpoint relaxation is applied.
            ///     A pinned cell may cross a slope gate, so its own component and every touching
            ///     neighbour's component are candidates; pins are only ever placed within a few cells of
            ///     the two endpoints, so a fixed-radius scan sees each cluster whole.
            /// </summary>
            private static void CollectRoots(
                LabelSet labels, TerrainRoadCostField field, int cellX, int cellZ, List<int> roots)
            {
                roots.Clear();
                AddRoot(labels, field, cellX, cellZ, roots);
                for (var dz = -PinScanRadius; dz <= PinScanRadius; dz++)
                for (var dx = -PinScanRadius; dx <= PinScanRadius; dx++)
                {
                    var px = cellX + dx;
                    var pz = cellZ + dz;
                    if (px < 0 || pz < 0 || px >= field.Width || pz >= field.Height)
                        continue;
                    if (field.IsPinned(px, pz))
                        AddPinnedRoots(labels, field, px, pz, roots);
                }
            }

            private static void AddPinnedRoots(
                LabelSet labels, TerrainRoadCostField field, int cellX, int cellZ, List<int> roots)
            {
                AddRoot(labels, field, cellX, cellZ, roots);
                for (var n = 0; n < Neighbors.Length; n++)
                {
                    var qx = cellX + Neighbors[n].dx;
                    var qz = cellZ + Neighbors[n].dz;
                    if (qx < 0 || qz < 0 || qx >= field.Width || qz >= field.Height)
                        continue;
                    if (!field.IsTraversable(qx, qz) || !field.TryGetHeight(qx, qz, out _))
                        continue;
                    AddRoot(labels, field, qx, qz, roots);
                }
            }

            private static void AddRoot(
                LabelSet labels, TerrainRoadCostField field, int cellX, int cellZ, List<int> roots)
            {
                var root = Find(labels, field.ToIndex(cellX, cellZ));
                if (root >= 0 && !roots.Contains(root))
                    roots.Add(root);
            }
        }
    }
}
