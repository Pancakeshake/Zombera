#if UNITY_EDITOR
// StaticMeshMerger.Analysis.cs
// The READ-ONLY half of the per-cell merge: what would merge, and what it would cost in bytes.
//
// WHY THIS IS SPLIT FROM THE MERGE ITSELF. Analysing a scene and mutating one are different jobs with
// different callers. The build mutates; the editor-side merge-forecast probe only ever asks. Both run this
// exact code, so the forecast cannot drift from what a build would do - a forecast computed by a second
// implementation is a forecast that is eventually wrong.
//
// =====================================================================================================
// WHY VERTEX DUPLICATION IS THE NUMBER THAT MATTERS, AND OBJECT COUNT IS NOT
// =====================================================================================================
// The first version counted objects: 73,146 renderers would collapse to 3,946, so ~69,200 removed. That
// number was true and it was the wrong number. Built and measured end to end, the merge made the load
// ~7.8 s SLOWER and grew the build 5.0 GB -> 9.5 GB.
//
// MERGING DUPLICATES GEOMETRY THAT WAS SHARED. 51,510 of this scene's renderers are the SAME 0.03 MB fence
// mesh - one asset, stored once and instanced. A merged per-cell batch stores its own copy of every
// member's vertices, so those instances became 51,510 copies. Object count falls, bytes explode, and the
// player has ~4.5 GB more mesh data to read. Highly-repeated content wants GPU instancing, not merging.
//
// So this reports mergedVertices (what the batches would STORE), distinctSourceVertices (what those same
// renderers share TODAY), and duplicationRatio = merged/distinct. Near 1 means size-neutral; high means
// the batch stores the same geometry over and over - reject it here, before any build.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.Build
{
    internal static partial class StaticMeshMerger
    {
        /// <summary>Tunables for one analysis or merge pass.</summary>
        internal sealed class Settings
        {
            /// <summary>Cell edge in metres. Smaller cells cull better; larger cells batch better.</summary>
            public float CellMetres = 64f;

            /// <summary>Vertex ceiling per combined mesh; a batch is flushed before exceeding it.</summary>
            public int MaxVerticesPerBatch = 60000;

            /// <summary>Count and report only - destroy nothing. Run this before ever running a real merge.</summary>
            public bool ReportOnly = true;

            /// <summary>Skip batches smaller than this; combining two objects is not worth an object.</summary>
            public int MinBatchSize = 4;

            /// <summary>
            ///     Renderer cap, enforced inside <see cref="Collect" />. Zero means unbounded, which is correct
            ///     for a build and wrong for a probe: an editor job reached from an MCP call must declare a
            ///     budget and honour it here, not hope the caller checked.
            /// </summary>
            public int MaxRenderers;
        }

        private struct MergeKey : System.IEquatable<MergeKey>
        {
            public int CellX;
            public int CellZ;
            public int MaterialId;

            public bool Equals(MergeKey other) =>
                CellX == other.CellX && CellZ == other.CellZ && MaterialId == other.MaterialId;

            public override bool Equals(object obj) => obj is MergeKey other && Equals(other);

            public override int GetHashCode() => (CellX * 397 ^ CellZ) * 397 ^ MaterialId;
        }

        private sealed class Candidate
        {
            public MeshRenderer Renderer;
            public MeshFilter Filter;
            public Mesh Mesh;
            public Material Material;
            public MergeKey Key;
        }

        /// <summary>One mesh asset, with how many renderers in the mergeable set use it.</summary>
        internal struct RepeatedMesh
        {
            public string Path;
            public int Renderers;
            public int VerticesPerInstance;
        }

        /// <summary>
        ///     Why renderers were rejected, and - for the unreadable ones - exactly which files carry them.
        /// </summary>
        internal sealed class SkipCounts
        {
            public int NotReadable;
            public int NoMesh;
            public int MultiMaterial;
            public int UnderMultiLevelLod;
            public int Skinned;

            /// <summary>
            ///     Which MODEL FOLDERS the unreadable meshes come from. The count alone says the merge is
            ///     blocked; this says what to re-import to unblock it, and whether the answer is "a handful
            ///     of prop packs" or "the entire project". Re-importing is the expensive part, so the size of
            ///     that set is the decision - not the renderer count.
            /// </summary>
            public readonly Dictionary<string, int> NotReadableByFolder = new();

            public readonly HashSet<string> NotReadableMeshPaths = new();

            /// <summary>
            ///     Per-mesh-asset renderer counts. The folder histogram says where to look; this says exactly
            ///     which files to touch. Measured here, a folder holding 360 models contributed only 9
            ///     referenced unreadable meshes - the rest were never placed in the scene at all.
            /// </summary>
            public readonly Dictionary<string, int> NotReadableByMeshPath = new();

            public int Total => NotReadable + NoMesh + MultiMaterial + UnderMultiLevelLod + Skinned;

            public string Describe() =>
                "skipped: notReadable=" + NotReadable + " noMesh=" + NoMesh + " multiMaterial=" + MultiMaterial +
                " underMultiLevelLod=" + UnderMultiLevelLod + " skinned=" + Skinned;

            public void RecordNotReadable(Mesh mesh)
            {
                NotReadable++;

                var path = AssetDatabase.GetAssetPath(mesh);
                if (string.IsNullOrEmpty(path))
                {
                    Bump("(no asset path - built-in or scene-embedded)");
                    return;
                }

                NotReadableMeshPaths.Add(path);
                NotReadableByMeshPath.TryGetValue(path, out var placed);
                NotReadableByMeshPath[path] = placed + 1;
                Bump(FolderOf(path));
            }

            public void AppendNotReadableBreakdown(StringBuilder builder)
            {
                if (NotReadable == 0) return;

                builder.Append("  notReadable: distinctMeshAssets=").Append(NotReadableMeshPaths.Count)
                    .Append(" across ").Append(NotReadableByFolder.Count).Append(" folder(s)").AppendLine();

                AppendTop(builder, NotReadableByFolder, 14, "more folder(s)");

                builder.Append("  notReadable by mesh asset (this list is the fix):").AppendLine();
                AppendTop(builder, NotReadableByMeshPath, 14, "more mesh asset(s)");
            }

            private void Bump(string folder)
            {
                NotReadableByFolder.TryGetValue(folder, out var current);
                NotReadableByFolder[folder] = current + 1;
            }

            private static string FolderOf(string assetPath)
            {
                var parts = assetPath.Split('/');
                var take = Mathf.Min(3, parts.Length - 1);
                return take <= 0 ? assetPath : string.Join("/", parts, 0, take);
            }
        }

        /// <summary>Everything a read-only pass can say about a proposed merge.</summary>
        internal sealed class MergeAnalysis
        {
            public int CandidateRenderers;
            public int Batches;
            public int RenderersInBatches;
            public bool Truncated;

            /// <summary>Vertices the merged meshes would store.</summary>
            public long MergedVertices;

            /// <summary>Vertices those same renderers share today, counted once per distinct mesh.</summary>
            public long DistinctSourceVertices;

            public int DistinctSourceMeshes;

            public readonly SkipCounts Skipped = new();
            public readonly List<RepeatedMesh> MostRepeatedMeshes = new();

            /// <summary>How many copies of the same geometry the merge would store. 1.0 is size-neutral.</summary>
            public float DuplicationRatio =>
                DistinctSourceVertices > 0 ? (float)MergedVertices / DistinctSourceVertices : 0f;

            public long AddedVertices => MergedVertices - DistinctSourceVertices;

            public string Describe()
            {
                var builder = new StringBuilder();
                builder.Append("merge candidates=").Append(CandidateRenderers)
                    .Append(" totalSkipped=").Append(Skipped.Total).AppendLine();

                builder.Append(Skipped.Describe()).AppendLine();
                Skipped.AppendNotReadableBreakdown(builder);

                builder.Append("forecast: batches=").Append(Batches)
                    .Append(" renderersInThoseBatches=").Append(RenderersInBatches)
                    .Append(" wouldBecomeObjects=").Append(Batches).AppendLine();

                AppendDuplication(builder);
                AppendMostRepeated(builder);

                if (Truncated)
                    builder.AppendLine("TRUNCATED - the renderer budget ran out; these totals are a floor.");

                return builder.ToString();
            }

            private void AppendDuplication(StringBuilder builder)
            {
                builder.Append("geometry: mergedVertices=").Append(MergedVertices)
                    .Append(" distinctSourceVertices=").Append(DistinctSourceVertices)
                    .Append(" across ").Append(DistinctSourceMeshes).Append(" distinct mesh(es)")
                    .Append(" duplicationRatio=").Append(DuplicationRatio.ToString("0.00")).AppendLine();

                builder.Append("  addedVertices=").Append(AddedVertices)
                    .AppendLine("  <- this is the build-size cost, and it is what object count cannot show");

                builder.Append("VERDICT: ").AppendLine(Verdict());
            }

            private string Verdict()
            {
                if (RenderersInBatches == 0) return "nothing to merge at this cell size.";

                if (DuplicationRatio <= 1.5f)
                    return "SIZE-NEUTRAL - each mesh is used about once, so merging adds almost no geometry. " +
                           "Safe to merge for the object-count win.";

                if (DuplicationRatio <= 4f)
                    return "MODEST DUPLICATION (" + DuplicationRatio.ToString("0.0") + "x) - the merged meshes " +
                           "store a few copies of shared geometry. Weigh the object win against the extra bytes.";

                return "REJECT (" + DuplicationRatio.ToString("0") + "x) - merging would store " +
                       DuplicationRatio.ToString("0") + " copies of geometry that is shared today. This is the " +
                       "2026-09-30 fence case: 51,510 instances of one 0.03 MB mesh became 51,510 copies, the " +
                       "build went 5.0 GB -> 9.5 GB and the load got ~7.8 s SLOWER. Use GPU instancing for " +
                       "content like this, not merging.";
            }

            private void AppendMostRepeated(StringBuilder builder)
            {
                if (MostRepeatedMeshes.Count == 0) return;

                builder.AppendLine("most-repeated meshes in the mergeable set (high count => instancing, not merging):");
                for (var i = 0; i < MostRepeatedMeshes.Count; i++)
                {
                    var entry = MostRepeatedMeshes[i];
                    builder.Append("  x").Append(entry.Renderers).Append("  ")
                        .Append(entry.VerticesPerInstance).Append(" verts each  ")
                        .AppendLine(entry.Path);
                }
            }
        }

        /// <summary>
        ///     Read-only: what would merge, what it would cost in vertices, and whether that is a good idea.
        ///     Never mutates the scene, so it is safe to run on the open scene from a probe.
        /// </summary>
        internal static MergeAnalysis Analyze(GameObject[] roots, Settings settings) =>
            Analyze(roots, settings, out _);

        /// <summary>
        ///     PRIVATE, not internal: it hands back <see cref="Candidate" />, a private nested type, and an
        ///     internal method cannot expose a less accessible type (CS0051). Only the mutating half of this
        ///     partial class needs the candidates; outside callers want the analysis alone.
        /// </summary>
        private static MergeAnalysis Analyze(GameObject[] roots, Settings settings, out List<Candidate> candidates)
        {
            var analysis = new MergeAnalysis();
            candidates = new List<Candidate>();

            Collect(roots, settings, candidates, analysis);
            analysis.CandidateRenderers = candidates.Count;
            Fold(candidates, settings, analysis);

            return analysis;
        }

        /// <summary>
        ///     Bulk component reads per root rather than a per-object GetComponent walk: the cost then scales
        ///     with the number of roots, not with the 249,267 objects in this scene.
        /// </summary>
        private static void Collect(
            GameObject[] roots,
            Settings settings,
            List<Candidate> candidates,
            MergeAnalysis analysis)
        {
            for (var r = 0; r < roots.Length; r++)
            {
                var renderers = roots[r].GetComponentsInChildren<MeshRenderer>(true);
                for (var i = 0; i < renderers.Length; i++)
                {
                    if (settings.MaxRenderers > 0 && candidates.Count >= settings.MaxRenderers)
                    {
                        analysis.Truncated = true;
                        return;
                    }

                    var renderer = renderers[i];
                    if (renderer == null) continue;

                    var filter = renderer.GetComponent<MeshFilter>();
                    if (!TryBuildCandidate(renderer, filter, settings, analysis.Skipped, out var candidate))
                        continue;

                    candidates.Add(candidate);
                }
            }
        }

        private static bool TryBuildCandidate(
            MeshRenderer renderer,
            MeshFilter filter,
            Settings settings,
            SkipCounts skipped,
            out Candidate candidate)
        {
            candidate = null;

            var mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
            {
                skipped.NoMesh++;
                return false;
            }

            if (!mesh.isReadable)
            {
                // CombineMeshes reads the vertex buffer, so a non-readable mesh is a hard stop, not a
                // preference. Recorded by model folder, because "86,589 renderers" is not actionable and
                // "these seven files" is.
                skipped.RecordNotReadable(mesh);
                return false;
            }

            var materials = renderer.sharedMaterials;
            if (materials.Length != 1 || materials[0] == null)
            {
                skipped.MultiMaterial++;
                return false;
            }

            if (HasMultiLevelLodAncestor(renderer.transform))
            {
                skipped.UnderMultiLevelLod++;
                return false;
            }

            var position = renderer.transform.position;
            candidate = new Candidate
            {
                Renderer = renderer,
                Filter = filter,
                Mesh = mesh,
                Material = materials[0],
                Key = new MergeKey
                {
                    CellX = Mathf.FloorToInt(position.x / settings.CellMetres),
                    CellZ = Mathf.FloorToInt(position.z / settings.CellMetres),
                    MaterialId = materials[0].GetInstanceID()
                }
            };

            return true;
        }

        /// <summary>
        ///     A LODGroup with more than one level is left entirely alone. Merging its renderers into a flat
        ///     batch would pin them to whichever level was merged and silently defeat the LOD.
        /// </summary>
        private static bool HasMultiLevelLodAncestor(Transform node)
        {
            for (var parent = node.parent; parent != null; parent = parent.parent)
            {
                var group = parent.GetComponent<LODGroup>();
                if (group == null) continue;

                return group.GetLODs().Length > 1;
            }

            return false;
        }

        /// <summary>
        ///     Buckets the candidates, then accounts for the geometry the batches would store against the
        ///     geometry those renderers share today. This is the whole reason the file exists.
        /// </summary>
        private static void Fold(List<Candidate> candidates, Settings settings, MergeAnalysis analysis)
        {
            var buckets = new Dictionary<MergeKey, List<Candidate>>();
            for (var i = 0; i < candidates.Count; i++)
            {
                var key = candidates[i].Key;
                if (!buckets.TryGetValue(key, out var list))
                {
                    list = new List<Candidate>();
                    buckets[key] = list;
                }

                list.Add(candidates[i]);
            }

            var seenMeshes = new HashSet<int>();
            var renderersPerMesh = new Dictionary<int, int>();
            var meshById = new Dictionary<int, Mesh>();

            foreach (var pair in buckets)
            {
                if (pair.Value.Count < settings.MinBatchSize) continue;

                analysis.Batches++;
                analysis.RenderersInBatches += pair.Value.Count;

                for (var i = 0; i < pair.Value.Count; i++)
                {
                    var mesh = pair.Value[i].Mesh;
                    analysis.MergedVertices += mesh.vertexCount;

                    var id = mesh.GetInstanceID();
                    if (seenMeshes.Add(id))
                    {
                        analysis.DistinctSourceVertices += mesh.vertexCount;
                        meshById[id] = mesh;
                    }

                    renderersPerMesh.TryGetValue(id, out var count);
                    renderersPerMesh[id] = count + 1;
                }
            }

            analysis.DistinctSourceMeshes = seenMeshes.Count;
            CollectMostRepeated(renderersPerMesh, meshById, analysis);
        }

        private static void CollectMostRepeated(
            Dictionary<int, int> renderersPerMesh,
            Dictionary<int, Mesh> meshById,
            MergeAnalysis analysis)
        {
            const int TopCount = 8;

            foreach (var pair in renderersPerMesh)
            {
                var entry = new RepeatedMesh
                {
                    Path = DescribeMesh(meshById[pair.Key]),
                    Renderers = pair.Value,
                    VerticesPerInstance = meshById[pair.Key].vertexCount
                };

                analysis.MostRepeatedMeshes.Add(entry);
            }

            analysis.MostRepeatedMeshes.Sort((a, b) => b.Renderers.CompareTo(a.Renderers));

            if (analysis.MostRepeatedMeshes.Count > TopCount)
                analysis.MostRepeatedMeshes.RemoveRange(TopCount,
                    analysis.MostRepeatedMeshes.Count - TopCount);
        }

        private static string DescribeMesh(Mesh mesh)
        {
            var path = AssetDatabase.GetAssetPath(mesh);
            return string.IsNullOrEmpty(path) ? mesh.name : path;
        }

        private static void AppendTop(
            StringBuilder builder,
            Dictionary<string, int> source,
            int limit,
            string remainderLabel)
        {
            var entries = new List<KeyValuePair<string, int>>(source);
            entries.Sort(CompareByCountDescending);

            var rows = Mathf.Min(limit, entries.Count);
            for (var i = 0; i < rows; i++)
                builder.Append("    ").Append(entries[i].Value).Append("  ").Append(entries[i].Key).AppendLine();

            if (entries.Count > rows)
                builder.Append("    ... and ").Append(entries.Count - rows).Append(' ').Append(remainderLabel)
                    .AppendLine();
        }

        private static int CompareByCountDescending(KeyValuePair<string, int> a, KeyValuePair<string, int> b)
        {
            var byCount = b.Value.CompareTo(a.Value);
            return byCount != 0 ? byCount : string.CompareOrdinal(a.Key, b.Key);
        }
    }
}
#endif
