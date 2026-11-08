// LargeKitImporter.Materials.cs
//
// The thirteen shared surfaces for the large kit. Each FBX slot is mapped BY NAME
// to one M_LargeKit_<X>.mat; there is no positional fallback, because parts_tier*.py
// assigns slots per part and a positional map would paint a lift door's steel as
// interior without complaining.
//
// VALUES come from kit_conventions.py MATERIALS plus the tier 2/3 EXTRA_MATERIALS
// (Rubber; Slate, Timber, Rebar, FasciaRed, Hoarding). Blender authors roughness;
// URP Lit wants smoothness, so smoothness = 1 - roughness. Glass is the only
// transparent surface, at the 0.35 alpha the convention declares.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Zombera.Editor
{
    public static partial class LargeKitImporter
    {
        private static Dictionary<string, Material> BuildMaterials()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("URP/Lit shader not found");

            var result = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (var slot in Slots)
                result[slot.Name] = LoadOrCreate(shader,
                    MatDir + "/" + slot.Name + ".mat", slot);
            return result;
        }

        /// <summary>
        ///     Load first, create only if absent. Creating unconditionally would hand the
        ///     re-imported prefabs a brand new material GUID and silently orphan every
        ///     reference the previous run had already written.
        /// </summary>
        private static Material LoadOrCreate(Shader shader, string path, Slot slot)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.shader = shader;
            mat.SetColor("_BaseColor", slot.Colour);
            mat.SetFloat("_Metallic", slot.Metallic);
            mat.SetFloat("_Smoothness", slot.Smoothness);
            mat.SetFloat("_AlphaClip", 0f);
            mat.DisableKeyword("_ALPHATEST_ON");

            if (slot.Transparent) MakeTransparent(mat);
            else MakeOpaque(mat);

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void MakeOpaque(Material mat)
        {
            mat.SetFloat("_Surface", 0f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.One);
            mat.SetFloat("_DstBlend", (float)BlendMode.Zero);
            mat.SetFloat("_ZWrite", 1f);
            mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = -1;
            mat.SetOverrideTag("RenderType", "Opaque");
        }

        private static void MakeTransparent(Material mat)
        {
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetOverrideTag("RenderType", "Transparent");
        }
    }
}
#endif
