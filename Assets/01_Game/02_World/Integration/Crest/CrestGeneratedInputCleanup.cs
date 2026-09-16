using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Crest
{
    [DisallowMultipleComponent]
    internal sealed class CrestGeneratedInputCleanup : MonoBehaviour
    {
        private void OnDestroy()
        {
            // Timed because this runs once per destroyed generated root and calls DestroyImmediate on every
            // mesh / material / FlowMap texture it finds. The reset's 19.5 s teardown had to be attributed to
            // something, and releasing GPU-backed resources individually is the standing suspect.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var meshes = new HashSet<Mesh>();
            var materials = new HashSet<Material>();
            var textures = new HashSet<Texture>();
            var filters = GetComponentsInChildren<MeshFilter>(true);
            for (var i = 0; i < filters.Length; i++)
            {
                if (filters[i].sharedMesh != null) meshes.Add(filters[i].sharedMesh);
            }
            var renderers = GetComponentsInChildren<MeshRenderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var material = renderers[i].sharedMaterial;
                if (material == null || (material.hideFlags & HideFlags.HideAndDontSave) == 0) continue;
                materials.Add(material);
                if (material.HasProperty("_FlowMap"))
                {
                    var texture = material.GetTexture("_FlowMap");
                    if (texture != null) textures.Add(texture);
                }
            }

            var scanMs = watch.ElapsedMilliseconds;

            DestroyObjects(meshes);
            var meshMs = watch.ElapsedMilliseconds - scanMs;
            DestroyObjects(materials);
            var matMs = watch.ElapsedMilliseconds - scanMs - meshMs;
            DestroyObjects(textures);
            var texMs = watch.ElapsedMilliseconds - scanMs - meshMs - matMs;

            Debug.Log("[CrestCleanup] " + name + " scan=" + scanMs + "ms meshes=" + meshes.Count + "(" + meshMs +
                      "ms) materials=" + materials.Count + "(" + matMs + "ms) textures=" + textures.Count + "(" +
                      texMs + "ms) total=" + watch.ElapsedMilliseconds + "ms");
        }

        private static void DestroyObjects<T>(IEnumerable<T> objects) where T : Object
        {
            foreach (var target in objects)
            {
                if (target == null) continue;
                if (Application.isPlaying) Destroy(target);
                else DestroyImmediate(target);
            }
        }
    }
}
