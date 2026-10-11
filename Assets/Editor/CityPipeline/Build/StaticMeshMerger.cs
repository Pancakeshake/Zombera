#if UNITY_EDITOR
// StaticMeshMerger.cs
// The MUTATING half of the per-cell merge: combines renderers into one mesh per (cell, material).
//
// =====================================================================================================
// STATUS: REFUTED ON THIS WORLD. MEASURED, NOT ASSUMED. READ BEFORE USING.
// =====================================================================================================
// Built and run end to end on 2026-09-30, A-B-A interleaved on the same 15 s window:
//
//     unshaped                          5.0 GB   load 15.51 / 16.21 s
//     merged (73,146 renderers -> 3,946) 9.5 GB   load 22.94 / 22.26 s
//     unshaped, reverted                5.0 GB   load 14.45 / 14.84 s
//
// A ~7.8 s REGRESSION that doubled the build. The cause is in StaticMeshMerger.Analysis.cs and it is the
// reason that file reports vertices: merging duplicates geometry that is shared today. 51,510 renderers of
// this scene are one 0.03 MB fence mesh; a merged batch stores its own copy of every member's vertices, so
// those instances became 51,510 copies, and the player had ~4.5 GB more mesh data to read.
//
// It also removed fewer objects than forecast - 19,926, not ~69,200 - because the safety rule below kept
// 49,274 of the 73,146 sources (they carry colliders, children or other components) and stripped only
// their renderer. Colliders were preserved exactly, which was the point.
//
// THE TOOL IS KEPT BECAUSE THE IDEA IS NOT ALWAYS WRONG. Merging is correct when the duplication ratio is
// near 1 - each mesh used about once - which is a property of the CONTENT, not of this code. Run the
// editor-side `merge-forecast` probe first; it reports the ratio and refuses nothing, but a ratio in the
// tens means the answer is GPU instancing, not merging. Do not rebuild this on a hunch.
// =====================================================================================================
//
// WHAT IT WILL NOT TOUCH, by construction:
//   - an object with a Collider, children, or any component beyond its render plumbing keeps its
//     GameObject and loses only its renderer, so collision and gameplay survive
//   - a renderer under a MULTI-LEVEL LODGroup is skipped entirely, because flattening a LOD tree into one
//     batch pins it to whichever level was merged
//
// Everything here runs inside IProcessSceneWithReport on the copy Unity is about to serialise into the
// player. World.unity is a 1.78 GB BINARY scene and a scene save is the operation this project has
// repeatedly been burned by, so the asset is never opened for write.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Zombera.Editor.Build
{
    internal static partial class StaticMeshMerger
    {
        /// <summary>
        ///     Analyses the roots, then - unless this is a report-only pass - applies the merge and returns an
        ///     account of both. The analysis always runs, because the numbers it produces are the only warning
        ///     that the merge is about to duplicate geometry.
        /// </summary>
        internal static string Merge(GameObject[] roots, Settings settings)
        {
            var analysis = Analyze(roots, settings, out var candidates);
            var report = new StringBuilder(analysis.Describe());

            if (settings.ReportOnly || analysis.RenderersInBatches == 0)
            {
                report.AppendLine(settings.ReportOnly
                    ? "  REPORT ONLY - nothing was changed. Set merge-meshes to actually merge."
                    : "  nothing met the minimum batch size; the scene is unchanged.");
                return report.ToString();
            }

            var tally = BuildBatches(candidates, settings);
            report.Append("  applied: batches=").Append(tally.Batches)
                .Append(" sourceObjectsDestroyed=").Append(tally.ObjectsRemoved)
                .Append(" sourceRenderersStrippedOnly=").Append(tally.RenderersStripped)
                .Append(" combinedVertices=").Append(tally.Vertices).AppendLine();

            if (analysis.DuplicationRatio > 1.5f)
                report.Append("  WARNING: duplicationRatio=").Append(analysis.DuplicationRatio.ToString("0.00"))
                    .AppendLine(" - this build is expected to be LARGER than an unshaped one.");

            return report.ToString();
        }

        private struct MergeTally
        {
            public int Batches;
            public int ObjectsRemoved;
            public int RenderersStripped;
            public long Vertices;
        }

        private static MergeTally BuildBatches(List<Candidate> candidates, Settings settings)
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

            var tally = new MergeTally();
            foreach (var pair in buckets)
            {
                if (pair.Value.Count < settings.MinBatchSize) continue;
                MergeBucket(pair.Key, pair.Value, settings, ref tally);
            }

            return tally;
        }

        private static void MergeBucket(MergeKey key, List<Candidate> bucket, Settings settings, ref MergeTally tally)
        {
            var cellCentre = new Vector3(
                (key.CellX + 0.5f) * settings.CellMetres,
                0f,
                (key.CellZ + 0.5f) * settings.CellMetres);

            var pending = new List<CombineInstance>();
            var members = new List<Candidate>();
            var vertices = 0;

            for (var i = 0; i < bucket.Count; i++)
            {
                var candidate = bucket[i];

                // The "vertices > 0" guard matters: a single mesh larger than the cap must still be able to
                // start a batch, or this flushes forever and never advances.
                if (vertices > 0 && vertices + candidate.Mesh.vertexCount > settings.MaxVerticesPerBatch)
                {
                    CommitBatch(key, cellCentre, bucket[0].Material, pending, members, vertices, ref tally);
                    pending = new List<CombineInstance>();
                    members = new List<Candidate>();
                    vertices = 0;
                }

                pending.Add(new CombineInstance
                {
                    mesh = candidate.Mesh,
                    subMeshIndex = 0,
                    transform = Matrix4x4.Translate(-cellCentre) * candidate.Renderer.localToWorldMatrix
                });
                members.Add(candidate);
                vertices += candidate.Mesh.vertexCount;
            }

            if (pending.Count > 0)
                CommitBatch(key, cellCentre, bucket[0].Material, pending, members, vertices, ref tally);
        }

        private static void CommitBatch(
            MergeKey key,
            Vector3 cellCentre,
            Material material,
            List<CombineInstance> instances,
            List<Candidate> members,
            int vertices,
            ref MergeTally tally)
        {
            var name = "Merged_" + key.CellX + "_" + key.CellZ + "_" + material.name;

            var mesh = new Mesh { name = name };
            if (vertices > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.CombineMeshes(instances.ToArray(), true, true);

            var host = new GameObject(name);
            host.transform.position = cellCentre;
            host.AddComponent<MeshFilter>().sharedMesh = mesh;
            host.AddComponent<MeshRenderer>().sharedMaterial = material;
            GameObjectUtility.SetStaticEditorFlags(host, StaticEditorFlags.BatchingStatic);

            tally.Batches++;
            tally.Vertices += mesh.vertexCount;

            for (var i = 0; i < members.Count; i++)
            {
                if (RemoveSource(members[i])) tally.ObjectsRemoved++;
                else tally.RenderersStripped++;
            }
        }

        /// <summary>
        ///     Removes a now-redundant source renderer. The GameObject is destroyed ONLY when nothing else
        ///     depends on it - no Collider, no children, and no component beyond its transform and render
        ///     plumbing. Everything else keeps its object so collision and gameplay stay intact.
        /// </summary>
        private static bool RemoveSource(Candidate candidate)
        {
            var host = candidate.Renderer.gameObject;
            var transform = host.transform;

            var removable = transform.childCount == 0 &&
                            host.GetComponent<Collider>() == null &&
                            IsRenderPlumbingOnly(host);

            if (!removable)
            {
                Object.DestroyImmediate(candidate.Filter);
                Object.DestroyImmediate(candidate.Renderer);
                return false;
            }

            Object.DestroyImmediate(host);
            return true;
        }

        private static bool IsRenderPlumbingOnly(GameObject host)
        {
            var components = host.GetComponents<Component>();
            for (var i = 0; i < components.Length; i++)
            {
                var component = components[i];
                if (component is Transform || component is MeshFilter || component is MeshRenderer ||
                    component is LODGroup)
                    continue;

                return false;
            }

            return true;
        }
    }
}
#endif
