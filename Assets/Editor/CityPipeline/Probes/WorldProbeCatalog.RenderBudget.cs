#if UNITY_EDITOR
// WorldProbeCatalog.RenderBudget.cs
// WHERE THE DRAW CALLS GO, as counts rather than as an opinion.
//
// WHY. The content census says the built world holds 227k renderers, of which 44,914 (20%) are the 1,648
// parked cars - ~27 renderers per car, no LODGroup, no colliders. That is enough to say cars are a large
// share of the RENDERER count, but not enough to choose a fix: instancing, an LODGroup, static batching
// and cutting the car count attack different things, and URP's SRP Batcher already merges same-material
// draws WITHOUT instancing, so "enable GPU instancing" is not automatically the answer.
//
// WHAT IT ANSWERS.
//   1. How many renderers does each family actually contribute, split by the CONTAINER that holds them -
//      so "the debug fills" (DistrictFill / Lot_*) are separated from real city content.
//   2. How many DISTINCT meshes and materials those renderers share, and whether each of those materials
//      has GPU instancing enabled and which shader it uses - i.e. whether instancing can merge them at all.
//   3. The render counters (draw calls / batches / SetPass / triangles) read through ProfilerRecorder,
//      best-effort and clearly marked when unavailable. The profiler is enabled for the read and its
//      previous state restored, because a probe must not silently leave editor state changed.

using System.Collections.Generic;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string RenderBudgetProbe = "render-budget";

        /// <summary>Render counters worth reading. Names match Unity's Render profiler category.</summary>
        private static readonly string[] RenderCounters =
        {
            "Draw Calls Count",
            "Batches Count",
            "SetPass Calls Count",
            "Triangles Count",
            "Vertices Count"
        };

        private static EditorJobResult RunRenderBudget(int sampleBudget)
        {
            var budget = Mathf.Max(1000, sampleBudget);
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
            {
                return EditorJobResult.Failure(
                    "no CityPrefabRoadNetworkBuilder in the open scene(s) - build the world first.");
            }

            var report = new StringBuilder();
            report.AppendLine("scanRoot=" + builder.transform.name + " rendererBudget=" + budget);
            var remaining = budget;

            var cars = builder.transform.Find("ParkedCars")
                       ?? FindFirstNamed(builder.transform, "ParkedCars");
            AppendCarBreakdown(report, cars, ref remaining);
            AppendContainerBreakdown(report, builder.transform.Find("CityNamedAreas"), ref remaining);
            AppendRenderCounters(report);

            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>
        ///     Groups one container's renderers by mesh and by material, so the SHARING is visible. A family
        ///     of 44,914 renderers over 8 meshes can be a handful of instanced draws; the same count over
        ///     44,914 unique meshes cannot be batched at all, and the two need opposite fixes.
        /// </summary>
        private static void AppendCarBreakdown(StringBuilder report, Transform cars, ref int remaining)
        {
            report.AppendLine();
            report.AppendLine("=== parked cars ===");
            if (cars == null)
            {
                report.AppendLine("(no ParkedCars container)");
                return;
            }

            var renderers = cars.GetComponentsInChildren<Renderer>(true);
            report.AppendLine("cars=" + cars.childCount + " renderers=" + renderers.Length);

            var byMesh = new Dictionary<int, int>();
            var byMaterial = new Dictionary<EntityId, int>();
            var meshNames = new Dictionary<int, string>();
            var lods = 0;
            var skinnedRenderers = 0;
            var meshRenderers = 0;
            var fold = Mathf.Min(renderers.Length, Mathf.Max(0, remaining));

            for (var i = 0; i < fold; i++)
            {
                var renderer = renderers[i];
                if (renderer == null)
                    continue;

                // A SkinnedMeshRenderer cannot be static-batched and pays a skinning cost per instance, so
                // the mesh/skinned split is not bookkeeping - it decides whether static batching is even an
                // option for this family.
                Mesh mesh = null;
                if (renderer is MeshRenderer && renderer.TryGetComponent(out MeshFilter filter))
                {
                    mesh = filter.sharedMesh;
                    meshRenderers++;
                }
                else if (renderer is SkinnedMeshRenderer skinned)
                {
                    mesh = skinned.sharedMesh;
                    skinnedRenderers++;
                }

                if (mesh != null)
                {
                    var id = mesh.GetHashCode();
                    byMesh[id] = byMesh.TryGetValue(id, out var c) ? c + 1 : 1;
                    meshNames[id] = mesh.name;
                }

                var materials = renderer.sharedMaterials;
                if (materials == null)
                    continue;

                for (var m = 0; m < materials.Length; m++)
                {
                    if (materials[m] == null)
                        continue;
                    var id = materials[m].GetEntityId();
                    byMaterial[id] = byMaterial.TryGetValue(id, out var c) ? c + 1 : 1;
                }
            }

            remaining = Mathf.Max(0, remaining - fold);
            var colliders = cars.GetComponentsInChildren<Collider>(true).Length;
            // LODGroups are counted on the CONTAINER, not per renderer: a LODGroup sits on the object root
            // and references its renderers as LOD levels, so `renderer.GetComponent<LODGroup>()` is null for
            // every child of a correctly LOD'd prefab and would report 0 groups for a fully LOD'd family.
            lods = cars.GetComponentsInChildren<LODGroup>(true).Length;
            report.AppendLine("meshRenderers=" + meshRenderers + " skinnedMeshRenderers=" + skinnedRenderers +
                              " LODGroups=" + lods + " colliders=" + colliders);
            report.AppendLine("distinctMeshes=" + byMesh.Count + " distinctMaterialSlots=" + byMaterial.Count +
                              " LODGroups=" + lods + " colliders=" + colliders +
                              " samplePoints=" + fold + "/" + renderers.Length);

            report.AppendLine("-- top meshes by renderer count (meshName xN) --");
            foreach (var line in TopByValue(byMesh, 12))
                report.AppendLine("   " + meshNames[line.Key] + " x" + line.Value);

            report.AppendLine("-- materials (rendererSlots | instancing | shader | name) --");
            foreach (var line in TopByValue(byMaterial, 12))
            {
                var material = ResolveMaterial(line.Key);
                if (material == null)
                {
                    report.AppendLine("   " + line.Key + " x" + line.Value + " | (unresolved)");
                    continue;
                }

                report.AppendLine("   x" + line.Value +
                                  " | instancing=" + (material.enableInstancing ? "ON" : "off") +
                                  " | " + (material.shader != null ? material.shader.name : "?shader") +
                                  " | " + material.name);
            }
        }

        /// <summary>
        ///     The CITY NAMED AREAS subtree split by its direct children, because that subtree is 163,772
        ///     renderers and the whole question is how much of it is the editor fill overlay rather than the
        ///     city. A single total for the subtree cannot answer that.
        /// </summary>
        private static void AppendContainerBreakdown(StringBuilder report, Transform areas, ref int remaining)
        {
            report.AppendLine();
            report.AppendLine("=== CityNamedAreas by child name ===");
            if (areas == null)
            {
                report.AppendLine("(no CityNamedAreas container)");
                return;
            }

            report.AppendLine("areas=" + areas.childCount + " areaBudget=" + remaining);
            var byName = new Dictionary<string, int>(System.StringComparer.Ordinal);
            var areasWalked = 0;
            var truncated = false;

            // The budget counts AREAS, not children: one area's subtree is an unbounded amount of content,
            // so charging per child let the first area spend the whole budget and every later area report
            // nothing - which is exactly how this probe first reported 515 renderers for a 163,772 subtree.
            for (var a = 0; a < areas.childCount; a++)
            {
                if (areasWalked >= remaining)
                {
                    truncated = true;
                    break;
                }

                areasWalked++;
                var area = areas.GetChild(a);
                for (var c = 0; c < area.childCount; c++)
                {
                    var child = area.GetChild(c);
                    var key = NormaliseName(child.name);
                    var count = child.GetComponentsInChildren<Renderer>(true).Length;
                    byName[key] = byName.TryGetValue(key, out var n) ? n + count : count;
                }
            }

            remaining = Mathf.Max(0, remaining - areasWalked);
            var summed = 0;
            foreach (var pair in byName)
                summed += pair.Value;

            foreach (var line in TopByValue(byName, 20))
                report.AppendLine("   " + line.Key + " | renderers=" + line.Value);
            report.AppendLine("   areasWalked=" + areasWalked + "/" + areas.childCount +
                              (truncated ? " (TRUNCATED - raise the budget)" : string.Empty));
            report.AppendLine("   directChildRenderersSummed=" + summed +
                              "  (nested deeper than the area's children is NOT counted here; see the content census for the subtree total)");
        }

        /// <summary>Collapses the per-instance numeric suffix so Lot_00..Lot_99 aggregate.</summary>
        private static string NormaliseName(string name)
        {
            var trimmed = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', ' ');
            trimmed = trimmed.TrimEnd('_', ' ');
            return string.IsNullOrEmpty(trimmed) ? name : trimmed + "_*";
        }

        /// <summary>
        ///     Render counters, best-effort. In edit mode these only advance when a view renders, so a zero
        ///     reading means "no frame was drawn", not "no draw calls" - reported explicitly so a zero is
        ///     never read as a measurement.
        /// </summary>
        private static void AppendRenderCounters(StringBuilder report)
        {
            report.AppendLine();
            report.AppendLine("=== render counters (ProfilerRecorder; edit mode needs a rendered frame) ===");
            var wasEnabled = UnityEngine.Profiling.Profiler.enabled;
            var recorders = new List<ProfilerRecorder>(RenderCounters.Length);
            try
            {
                UnityEngine.Profiling.Profiler.enabled = true;
                for (var i = 0; i < RenderCounters.Length; i++)
                {
                    var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, RenderCounters[i]);
                    recorders.Add(recorder);
                    var valid = recorder.Valid;
                    report.AppendLine("   " + RenderCounters[i] + " = " +
                                      (valid ? recorder.LastValue.ToString() : "unavailable") +
                                      (valid && recorder.LastValue == 0 ? "  (0 - no frame rendered since enabling)" : string.Empty));
                }
            }
            finally
            {
                for (var i = 0; i < recorders.Count; i++)
                    recorders[i].Dispose();
                UnityEngine.Profiling.Profiler.enabled = wasEnabled;
                report.AppendLine("   profilerEnabledRestored=" + wasEnabled);
            }
        }

        private static List<KeyValuePair<TKey, int>> TopByValue<TKey>(
            Dictionary<TKey, int> source, int take)
        {
            var list = new List<KeyValuePair<TKey, int>>(source);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            if (list.Count > take)
                list.RemoveRange(take, list.Count - take);
            return list;
        }

        private static Material ResolveMaterial(EntityId entityId) =>
            UnityEditor.EditorUtility.EntityIdToObject(entityId) as Material;

        /// <summary>Shallow, bounded search for a named container.</summary>
        private static Transform FindFirstNamed(Transform root, string name)
        {
            var queue = new Queue<Transform>();
            queue.Enqueue(root);
            var visited = 0;
            while (queue.Count > 0 && visited < 5000)
            {
                var current = queue.Dequeue();
                visited++;
                for (var i = 0; i < current.childCount; i++)
                {
                    var child = current.GetChild(i);
                    if (string.Equals(child.name, name, System.StringComparison.Ordinal))
                        return child;
                    queue.Enqueue(child);
                }
            }

            return null;
        }
    }
}
#endif
