// Chunk-side half of HousePlanBaker: partition the walk into move units, then write one prefab per occupied storey
// and one roof prefab. Units are matched to transforms by DFS index, never by path lookup, because duplicate sibling
// names make a path ambiguous; the per-path cursor relies on chunk parts following the walk's DFS order.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.City.Interiors;

namespace Zombera.World.City.Editor.Interiors
{
    public static partial class HousePlanBaker
    {
        /// <summary>The saved chunk prefabs plus the per-slot transform weights (index storeyCount = roof).</summary>
        internal sealed class HouseChunkSet
        {
            internal GameObject[] Storeys;
            internal GameObject Roof;
            internal int[] Weights;
        }

        private static bool TrySaveChunks(
            GameObject contents,
            HousePrefabWalk walk,
            HousePlanData plan,
            string prefabPath,
            BakeSummary summary,
            HouseWallEdgePlan wallEdges,
            out HouseChunkSet set,
            out string reason)
        {
            set = null;
            reason = null;

            var chunkParts = new List<HouseChunkPart>();
            HouseStoreyPartitioner.Partition(walk.Parts, plan, chunkParts);
            if (!TryResolvePartIndices(chunkParts, walk.Parts, out var partIndices, out reason)) return false;

            var weights = new int[plan.storeyCount + 1];
            var doors = new int[plan.storeyCount + 1];
            HouseStoreyPartitioner.Totals(chunkParts, plan.storeyCount, weights, doors);

            var folder = ResolveChunkFolder(prefabPath);
            EnsureFolder(folder);
            var baseName = Path.GetFileNameWithoutExtension(prefabPath);
            var result = new HouseChunkSet { Storeys = new GameObject[plan.storeyCount], Weights = weights };

            if (!TrySaveStoreyChunks(contents, chunkParts, partIndices, folder, baseName, plan.storeyHeight, summary,
                    wallEdges, result, ref reason))
                return false;
            if (!TrySaveRoofChunk(contents, chunkParts, partIndices, folder, baseName, summary, wallEdges,
                    result, ref reason))
                return false;

            set = result;
            return true;
        }

        private static bool TrySaveStoreyChunks(
            GameObject contents,
            IReadOnlyList<HouseChunkPart> chunkParts,
            int[] partIndices,
            string folder,
            string baseName,
            float storeyHeight,
            BakeSummary summary,
            HouseWallEdgePlan wallEdges,
            HouseChunkSet result,
            ref string reason)
        {
            for (var storey = 0; storey < result.Storeys.Length; storey++)
            {
                if (!HasStorey(chunkParts, storey)) continue;
                var storeyIndex = storey;
                var chunkPath = folder + "/" + baseName + "_S" + storeyIndex + ".prefab";
                if (!TrySaveChunk(contents, chunkParts, partIndices,
                        part => IsStorey(part, storeyIndex), chunkPath, wallEdges, baseName, storeyIndex, storeyHeight,
                        out var chunk, out reason))
                    return false;

                result.Storeys[storeyIndex] = chunk;
                summary.Chunks++;
            }

            return true;
        }

        private static bool TrySaveRoofChunk(
            GameObject contents,
            IReadOnlyList<HouseChunkPart> chunkParts,
            int[] partIndices,
            string folder,
            string baseName,
            BakeSummary summary,
            HouseWallEdgePlan wallEdges,
            HouseChunkSet result,
            ref string reason)
        {
            if (!HasRoof(chunkParts)) return true;
            var roofPath = folder + "/" + baseName + "_Roof.prefab";
            if (!TrySaveChunk(contents, chunkParts, partIndices, IsRoof, roofPath, wallEdges, baseName, -1, 3f,
                    out var roof, out reason))
                return false;

            result.Roof = roof;
            summary.Chunks++;
            return true;
        }

        private static bool TrySaveChunk(
            GameObject contents,
            IReadOnlyList<HouseChunkPart> chunkParts,
            int[] partIndices,
            Func<HouseChunkPart, bool> belongs,
            string chunkPath,
            HouseWallEdgePlan wallEdges,
            string archetypeKey,
            int storeyIndex,
            float storeyHeight,
            out GameObject chunk,
            out string reason)
        {
            chunk = null;
            reason = null;
            var clone = UnityEngine.Object.Instantiate(contents);
            try
            {
                clone.name = Path.GetFileNameWithoutExtension(chunkPath);
                RemoveHouseIdentity(clone);
                var transforms = HousePrefabWalker.CollectTransforms(clone.transform);
                if (!DeleteUnkeptUnits(chunkParts, partIndices, transforms, belongs))
                {
                    reason = "chunk has no move units";
                    return false;
                }

                TagWallEdges(chunkParts, partIndices, transforms, belongs, wallEdges);
                if (storeyIndex >= 0)
                    InteriorBindingsAssetSync.EnsureDresserOnStoreyChunk(clone, archetypeKey, storeyIndex, storeyHeight);

                chunk = PrefabUtility.SaveAsPrefabAsset(clone, chunkPath, out var saved);
                if (saved) return true;
                reason = "SaveAsPrefabAsset failed for " + chunkPath;
                return false;
            }
            finally
            {
                if (clone != null) UnityEngine.Object.DestroyImmediate(clone);
            }
        }

        /// <summary>Deletes every move unit that is not in this chunk; returns whether any unit was kept.</summary>
        private static bool DeleteUnkeptUnits(
            IReadOnlyList<HouseChunkPart> chunkParts,
            int[] partIndices,
            IReadOnlyList<Transform> transforms,
            Func<HouseChunkPart, bool> belongs)
        {
            var kept = false;
            for (var i = chunkParts.Count - 1; i >= 0; i--)
            {
                if (belongs(chunkParts[i]))
                {
                    kept = true;
                    continue;
                }

                var index = partIndices[i];
                if (index < 0 || index >= transforms.Count) continue;
                var unit = transforms[index];
                if (unit != null) UnityEngine.Object.DestroyImmediate(unit.gameObject);
            }

            return kept;
        }

        /// <summary>Adds the edge tag to every kept wall unit the extractor mapped to exactly one blocking edge.</summary>
        private static void TagWallEdges(
            IReadOnlyList<HouseChunkPart> chunkParts,
            int[] partIndices,
            IReadOnlyList<Transform> transforms,
            Func<HouseChunkPart, bool> belongs,
            HouseWallEdgePlan wallEdges)
        {
            if (wallEdges == null) return;

            for (var i = 0; i < chunkParts.Count; i++)
            {
                if (!belongs(chunkParts[i])) continue;

                var partIndex = partIndices[i];
                if (!wallEdges.TryGetEdge(partIndex, out var edgeIndex)) continue;
                if (partIndex < 0 || partIndex >= transforms.Count) continue;

                var unit = transforms[partIndex];
                if (unit == null) continue;

                var tag = unit.GetComponent<HouseWallEdge>();
                if (tag == null) tag = unit.gameObject.AddComponent<HouseWallEdge>();
                tag.SetEdgeIndex(edgeIndex);
                wallEdges.MarkTagged();
            }
        }

        private static void RemoveHouseIdentity(GameObject clone)
        {
            var identity = clone.GetComponent<HouseIdentity>();
            if (identity != null) UnityEngine.Object.DestroyImmediate(identity);
        }

        private static bool TryResolvePartIndices(
            IReadOnlyList<HouseChunkPart> chunkParts,
            IReadOnlyList<HousePartRecord> parts,
            out int[] indices,
            out string reason)
        {
            indices = new int[chunkParts.Count];
            reason = null;
            var cursors = new Dictionary<string, int>(StringComparer.Ordinal);

            for (var i = 0; i < chunkParts.Count; i++)
            {
                var path = chunkParts[i].path;
                cursors.TryGetValue(path, out var start);
                var index = FindNextPart(parts, path, start);
                if (index < 0)
                {
                    reason = "could not resolve chunk unit '" + path + "'";
                    return false;
                }

                indices[i] = index;
                cursors[path] = index + 1;
            }

            return true;
        }

        private static int FindNextPart(IReadOnlyList<HousePartRecord> parts, string path, int start)
        {
            for (var i = start; i < parts.Count; i++)
            {
                if (string.Equals(parts[i].path, path, StringComparison.Ordinal)) return i;
            }

            return -1;
        }

        private static bool HasStorey(IReadOnlyList<HouseChunkPart> chunkParts, int storey)
        {
            for (var i = 0; i < chunkParts.Count; i++)
                if (IsStorey(chunkParts[i], storey)) return true;
            return false;
        }

        private static bool HasRoof(IReadOnlyList<HouseChunkPart> chunkParts)
        {
            for (var i = 0; i < chunkParts.Count; i++)
                if (IsRoof(chunkParts[i])) return true;
            return false;
        }

        private static bool IsStorey(HouseChunkPart part, int storey) =>
            part.kind == HouseChunkKind.Storey && part.storey == storey;

        private static bool IsRoof(HouseChunkPart part) => part.kind == HouseChunkKind.Roof;
    }
}
#endif
