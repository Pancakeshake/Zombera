using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>Emits a strip mesh either as a GameObject or into a layer accumulator.</summary>
    internal static class ProceduralMeshEmitUtility
    {
        /// <summary>
        ///     Emits into <paramref name="accumulator" /> under <paramref name="siteKey" />'s city, or - when
        ///     there is no accumulator - as a per-strip GameObject directly under <paramref name="parent" />.
        /// </summary>
        /// <remarks>
        ///     THE TWO PATHS NEST DIFFERENTLY ON PURPOSE. Combine mode groups by city so a later trim pass
        ///     can drop one city's meshes; the per-strip path leaves its strips where they always were,
        ///     because there the object IS the strip and adding a city level would change the layout of a
        ///     configuration that was already correct.
        /// </remarks>
        public static bool Emit(
            Transform parent,
            string folderName,
            string objectName,
            Mesh mesh,
            Material material,
            ProceduralLayerMeshAccumulator accumulator,
            ProceduralSiteKey siteKey = default)
        {
            if (mesh == null || material == null)
                return false;

            if (accumulator != null)
            {
                accumulator.AppendMesh(folderName, material, mesh, siteKey);
                return true;
            }

            if (parent == null)
            {
                DestroyMesh(mesh);
                return false;
            }

            var go = new GameObject(objectName);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mf.sharedMesh = mesh;
            mr.sharedMaterial = material;
            return true;
        }

        private static void DestroyMesh(Mesh mesh)
        {
            if (mesh == null)
                return;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                Object.DestroyImmediate(mesh);
                return;
            }
#endif
            Object.Destroy(mesh);
        }
    }
}
