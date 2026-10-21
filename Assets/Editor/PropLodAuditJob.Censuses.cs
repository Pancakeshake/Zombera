#if UNITY_EDITOR
// PropLodAuditJob.Censuses.cs
// The ROLL-UP half of the prop audit: what a whole building carries, which materials the props drag in, and
// how many props a typical building is actually exposed to.
//
// WHY THESE LIVE APART FROM THE PER-PROP PASS. They answer different questions and they cost different
// things. PropLodAuditJob.cs measures ONE prefab at a time and is bounded by the prefab budget; everything
// here walks the ASSEMBLED buildings, which are 9.5 MB apiece and mostly nested prefab instances, and that is
// the expensive half by an order of magnitude. Keeping them separate keeps the cheap pass cheap.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class PropLodAuditJob
    {
        // ---------------------------------------------------------------- exposure

        /// <summary>Per-building renderer/triangle census over the assembled modular buildings.</summary>
        private static List<string> CensusBuildings()
        {
            var lines = new List<string>();
            var paths = CollectPrefabPaths(BuildingsRoot);
            lines.Add("assembled modular buildings: " + paths.Count);

            var withLod = 0;
            long totalRenderers = 0, totalDistinctTris = 0, totalInstanceTris = 0, totalLodGroups = 0,
                totalNested = 0;
            var worst = new List<(string Name, int Renderers, long InstanceTris)>();

            for (var i = 0; i < paths.Count; i++)
            {
                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(paths[i]);
                    if (root == null) continue;

                    var renderers = root.GetComponentsInChildren<Renderer>(true);
                    var lodGroups = root.GetComponentsInChildren<LODGroup>(true).Length;
                    if (lodGroups > 0) withLod++;
                    totalLodGroups += lodGroups;

                    // TWO TRIANGLE NUMBERS, because they answer different questions and only one of them is
                    // what the GPU is asked for. These prefabs are mostly NESTED PREFAB INSTANCES, so the same
                    // wall or window mesh appears hundreds of times: `distinct` counts each mesh once and is
                    // the memory question, `instance` counts every renderer and is the draw-load question.
                    // Reporting only the distinct sum once read as "2,709 renderers, 5,098 triangles", which is
                    // true and completely misleading.
                    var meshes = new HashSet<int>();
                    long distinctTris = 0, instanceTris = 0;
                    for (var r = 0; r < renderers.Length; r++)
                    {
                        var mesh = MeshOf(renderers[r]);
                        if (mesh == null) continue;

                        var tris = TriangleCount(mesh);
                        instanceTris += tris;
                        if (meshes.Add(mesh.GetInstanceID()))
                            distinctTris += tris;
                    }

                    totalRenderers += renderers.Length;
                    totalDistinctTris += distinctTris;
                    totalInstanceTris += instanceTris;
                    totalNested += CountNestedInstances(root);

                    worst.Add((System.IO.Path.GetFileNameWithoutExtension(paths[i]), renderers.Length, instanceTris));
                }
                catch (Exception exception)
                {
                    lines.Add("  FAILED " + paths[i] + " :: " + exception.Message);
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }

            lines.Insert(1, "with LODGroup: " + withLod + " / " + paths.Count);
            lines.Insert(2, "total LODGroups: " + totalLodGroups.ToString("N0", CultureInfo.InvariantCulture));
            lines.Insert(3, "total renderers: " + totalRenderers.ToString("N0", CultureInfo.InvariantCulture));
            lines.Insert(4, "triangles, DISTINCT meshes (memory): " +
                            totalDistinctTris.ToString("N0", CultureInfo.InvariantCulture));
            lines.Insert(5, "triangles, PER INSTANCE (draw load): " +
                            totalInstanceTris.ToString("N0", CultureInfo.InvariantCulture));
            lines.Insert(6, "nested prefab instances: " +
                            totalNested.ToString("N0", CultureInfo.InvariantCulture));

            worst.Sort((a, b) => b.Renderers.CompareTo(a.Renderers));
            lines.Add("-- heaviest buildings by renderer count --");
            for (var i = 0; i < worst.Count && i < 12; i++)
                lines.Add("  rend=" + worst[i].Renderers.ToString(CultureInfo.InvariantCulture).PadLeft(6) +
                          " tris=" + worst[i].InstanceTris.ToString("N0", CultureInfo.InvariantCulture).PadLeft(10) +
                          "  " + worst[i].Name);

            return lines;
        }

        private static Mesh MeshOf(Renderer renderer)
        {
            if (renderer is MeshRenderer meshRenderer)
            {
                var filter = meshRenderer.GetComponent<MeshFilter>();
                return filter != null ? filter.sharedMesh : null;
            }

            return renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh : null;
        }

        private static int CountNestedInstances(GameObject root)
        {
            var total = 0;
            var all = root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < all.Length; i++)
                if (PrefabUtility.IsAnyPrefabInstanceRoot(all[i].gameObject))
                    total++;

            return total;
        }


        /// <summary>Distinct materials shared by the props, and whether each is set up for GPU instancing.</summary>
        private static List<string> CensusMaterials(List<PropRow> rows)
        {
            var materials = new HashSet<int>();
            for (var i = 0; i < rows.Count; i++)
            {
                var path = rows[i].Path;
                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(path);
                    if (root == null) continue;

                    var renderers = root.GetComponentsInChildren<Renderer>(true);
                    for (var r = 0; r < renderers.Length; r++)
                    {
                        var shared = renderers[r].sharedMaterials;
                        for (var m = 0; m < shared.Length; m++)
                            if (shared[m] != null)
                                materials.Add(shared[m].GetInstanceID());
                    }
                }
                catch (Exception)
                {
                    // Already reported by Measure(); this pass is a roll-up only.
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }

            var distinct = 0;
            var instancingOn = 0;
            var instancingOff = 0;
            var offNames = new List<string>();

            foreach (var id in materials)
            {
                var material = EditorUtility.EntityIdToObject(id) as Material;
                if (material == null) continue;

                distinct++;
                if (material.enableInstancing)
                {
                    instancingOn++;
                    continue;
                }

                instancingOff++;
                if (offNames.Count < 25) offNames.Add(AssetDatabase.GetAssetPath(material));
            }

            var lines = new List<string>
            {
                "distinct materials used by props: " + distinct,
                "  enableInstancing ON : " + instancingOn,
                "  enableInstancing OFF: " + instancingOff
            };

            if (offNames.Count > 0)
            {
                lines.Add("-- sample of instancing-OFF materials --");
                for (var i = 0; i < offNames.Count; i++)
                    lines.Add("  " + offNames[i]);
            }

            return lines;
        }

        /// <summary>
        ///     How many props a TYPICAL assembled building actually carries. This is the number that decides
        ///     whether a prop LOD is worth authoring at all: a LODGroup that saves one renderer on a building
        ///     with 400 of them is noise.
        /// </summary>
        private static List<string> MeasureBuildingExposure()
        {
            var lines = new List<string>();
            var paths = CollectPrefabPaths(BuildingsRoot);
            if (paths.Count == 0)
            {
                lines.Add("no assembled buildings found under " + BuildingsRoot);
                return lines;
            }

            var propNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var propPaths = CollectPrefabPaths(PropsRoot);
            for (var i = 0; i < propPaths.Count; i++)
                propNames.Add(System.IO.Path.GetFileNameWithoutExtension(propPaths[i]));

            long totalPropInstances = 0, totalPropRenderers = 0, totalLit = 0;
            var perBuilding = new List<(string Name, int PropInstances, int PropRenderers)>();

            for (var i = 0; i < paths.Count; i++)
            {
                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(paths[i]);
                    if (root == null) continue;

                    var instances = 0;
                    var renderers = 0;
                    var all = root.GetComponentsInChildren<Transform>(true);
                    for (var t = 0; t < all.Length; t++)
                    {
                        // The prefab INSTANCE ROOT is what identifies a prop; its children carry the
                        // renderers. Counting renderer-carrying objects instead would treat a bed's four
                        // parts as four props.
                        if (!PrefabUtility.IsAnyPrefabInstanceRoot(all[t].gameObject)) continue;
                        if (!propNames.Contains(all[t].gameObject.name)) continue;

                        instances++;
                        renderers += all[t].GetComponentsInChildren<Renderer>(true).Length;
                    }

                    totalPropInstances += instances;
                    totalPropRenderers += renderers;
                    totalLit += root.GetComponentsInChildren<Renderer>(true).Length;

                    perBuilding.Add((System.IO.Path.GetFileNameWithoutExtension(paths[i]), instances, renderers));
                }
                catch (Exception)
                {
                    // Census only; a load failure is already reported by CensusBuildings.
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }

            var n = Mathf.Max(1, perBuilding.Count);
            lines.Add("buildings censused          : " + perBuilding.Count);
            lines.Add("prop instances (total)      : " + totalPropInstances.ToString("N0", CultureInfo.InvariantCulture));
            lines.Add("prop instances (per building): " + (totalPropInstances / n));
            lines.Add("prop renderers (per building): " + (totalPropRenderers / n));
            lines.Add("all renderers  (per building): " + (totalLit / n));

            perBuilding.Sort((a, b) => b.PropRenderers.CompareTo(a.PropRenderers));
            lines.Add("-- buildings with the most prop renderers --");
            for (var i = 0; i < perBuilding.Count && i < 12; i++)
                lines.Add("  props=" + perBuilding[i].PropInstances.ToString(CultureInfo.InvariantCulture).PadLeft(4) +
                          " propRend=" + perBuilding[i].PropRenderers.ToString(CultureInfo.InvariantCulture).PadLeft(5) +
                          "  " + perBuilding[i].Name);

            return lines;
        }

        // ---------------------------------------------------------------- collection

        private static List<string> CollectPrefabPaths(string root)
        {
            var found = new List<string>(700);
            if (!AssetDatabase.IsValidFolder(root))
                return found;

            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { root });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    found.Add(path);
            }

            found.Sort(StringComparer.Ordinal);
            return found;
        }

        // ---------------------------------------------------------------- measurement

        private sealed class PropRow
        {
            public string Path;
            public int LodGroups;
            public int Renderers;
            public int MeshRenderers;
            public int SkinnedMeshes;
            public int Colliders;
            public int MeshColliders;
            public int Materials;
            public int Meshes;
            public int Vertices;
            public int Triangles;
            public int ShadowCasters;
            public int UnreadableMeshes;
            public int SocketCount;
            public string LargestMesh;
            public int LargestMeshTris;
            public string Error;
        }

        private static PropRow Measure(string prefabPath)
        {
            var row = new PropRow { Path = prefabPath };

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(prefabPath);
                if (root == null)
                {
                    row.Error = "LoadPrefabContents returned null";
                    return row;
                }

                FillFromHierarchy(row, root);
            }
            catch (Exception exception)
            {
                row.Error = exception.GetType().Name + ": " + exception.Message;
            }
            finally
            {
                if (root != null)
                    PrefabUtility.UnloadPrefabContents(root);
            }

            return row;
        }

        private static void FillFromHierarchy(PropRow row, GameObject root)
        {
            var materials = new HashSet<int>();
            var meshes = new HashSet<int>();
            var parts = root.GetComponentsInChildren<Transform>(true);

            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (part.name.StartsWith("SnapSocket_", StringComparison.Ordinal))
                    row.SocketCount++;

                CountRenderers(row, part, materials, meshes);
                CountColliders(row, part);
            }

            row.Materials = materials.Count;
            row.Meshes = meshes.Count;
            row.LodGroups = root.GetComponentsInChildren<LODGroup>(true).Length;
        }

        private static void CountRenderers(PropRow row, Transform part,
            HashSet<int> materials, HashSet<int> meshes)
        {
            var renderer = part.GetComponent<Renderer>();
            if (renderer == null)
                return;

            row.Renderers++;
            if (renderer is MeshRenderer) row.MeshRenderers++;
            if (renderer is SkinnedMeshRenderer) row.SkinnedMeshes++;
            if (renderer.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off) row.ShadowCasters++;

            var shared = renderer.sharedMaterials;
            for (var m = 0; m < shared.Length; m++)
                if (shared[m] != null)
                    materials.Add(shared[m].GetInstanceID());

            if (renderer is MeshRenderer meshRenderer)
            {
                var filter = meshRenderer.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null)
                    AccumulateMesh(row, filter.sharedMesh, meshes);
            }

            if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
                AccumulateMesh(row, skinned.sharedMesh, meshes);
        }

        private static void AccumulateMesh(PropRow row, Mesh mesh, HashSet<int> meshes)
        {
            if (!meshes.Add(mesh.GetInstanceID()))
                return;

            var tris = TriangleCount(mesh);
            row.Vertices += mesh.vertexCount;
            row.Triangles += tris;

            if (!mesh.isReadable)
                row.UnreadableMeshes++;

            if (tris > row.LargestMeshTris)
            {
                row.LargestMeshTris = tris;
                row.LargestMesh = mesh.name;
            }
        }

        private static void CountColliders(PropRow row, Transform part)
        {
            var colliders = part.GetComponents<Collider>();
            for (var c = 0; c < colliders.Length; c++)
            {
                row.Colliders++;
                if (colliders[c] is MeshCollider)
                    row.MeshColliders++;
            }
        }

        /// <summary>
        ///     Triangle count that works on a NON-READABLE mesh — which is most imported art. The naive
        ///     <c>mesh.triangles</c> throws on those, so this uses the sub-mesh index counts instead.
        /// </summary>
        private static int TriangleCount(Mesh mesh)
        {
            var total = 0;
            var subMeshes = mesh.subMeshCount;
            for (var s = 0; s < subMeshes; s++)
            {
                try
                {
                    total += (int)(mesh.GetIndexCount(s) / 3);
                }
                catch (Exception)
                {
                    return total;
                }
            }

            return total;
        }
    }
}
#endif
