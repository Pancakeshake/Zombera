using UnityEngine;
using UnityEngine.Rendering;

namespace Zombera.Combat
{
    /// <summary>
    ///     One-time construction of the shared mesh and materials the procedural VFX defaults reuse.
    /// </summary>
    /// <remarks>
    ///     Nothing here runs per shot. The quad mesh and the per-kind materials are created once when the
    ///     pool is built; every pooled item then shares them, so a shot never news a material or a mesh.
    ///     The quad template is a child of the pool root and is destroyed with it when play mode exits;
    ///     the mesh it exposes is Unity's built-in shared Quad mesh, so it is never ours to destroy.
    /// </remarks>
    internal static class WeaponVfxMaterials
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColorId = Shader.PropertyToID("_Color");

        internal static Mesh CreateQuadMesh(Transform parent)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "~WeaponVfxQuad";

            // No DontSave anywhere in the pool hierarchy: the root is the only DDOL object, so removing
            // the root's DontSave lets play-mode exit destroy the whole tree, template included.
            quad.hideFlags = HideFlags.None;
            quad.transform.SetParent(parent, false);
            quad.transform.localPosition = Vector3.zero;
            quad.transform.localRotation = Quaternion.identity;
            quad.SetActive(false);

            var collider = quad.GetComponent<Collider>();
            if (collider != null)
            {
                if (Application.isPlaying) Object.Destroy(collider);
                else Object.DestroyImmediate(collider);
            }

            var filter = quad.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }

        /// <summary>
        ///     Creates one runtime material owned by the pool. The pool destroys these in its teardown
        ///     (a <c>new Material</c> is not part of any scene, so destroying the root alone leaks it).
        /// </summary>
        internal static Material Create(Color color, bool additive, string name)
        {
            var shader = FindVfxShader();
            if (shader == null) return null;

            var material = new Material(shader) { name = name };
            material.hideFlags = HideFlags.None;
            material.SetColor(BaseColorId, color);
            material.SetColor(LegacyColorId, color);

            // URP/Particles/Unlit is transparent by material state, not by a keyword alone.
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", additive ? 2f : 0f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
            return material;
        }

        private static Shader FindVfxShader()
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader != null) return shader;

            shader = Shader.Find("Sprites/Default");
            if (shader != null) return shader;

            return Shader.Find("Unlit/Color");
        }
    }
}
