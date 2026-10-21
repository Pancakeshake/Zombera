using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.Characters
{
    /// <summary>
    /// Creates hair/clothing colour variants of a Meshy character material and renders them for review.
    /// </summary>
    /// <remarks>
    /// THE VARIANTS ARE MATERIAL ASSETS, NOT TEXTURES. Every variant points at the SAME albedo atlas and
    /// the SAME region mask and differs only in three colours, so a variant costs a few hundred bytes
    /// instead of the ~3.4 MB a re-baked atlas would - which is the entire reason the mask exists.
    ///
    /// EACH VARIANT IS VERIFIED BY RENDER, NOT BY INSPECTION. An unassigned _TintMask samples as black,
    /// which makes the tint maths a no-op and renders the ORIGINAL colours - so a variant with a broken
    /// mask reference looks perfectly plausible and is silently not a variant. The render below is what
    /// distinguishes "tinted correctly" from "did nothing".
    /// </remarks>
    internal static class MakeCivilianVariants
    {
        private const string Folder = "Assets/01_Game/04_Zombies/Assets/Civilian Zombie";
        private const string OutFolder = Folder + "/Variants";
        private const string ShaderName = "Zombera/Characters/TintedCharacter";

        private struct Variant
        {
            public string Name;
            public Color Hair;
            public Color Cloth;
        }

        private static readonly Variant[] Variants =
        {
            // Name is part of the asset path, so these read as what they are in the Project window.
            new() { Name = "Original",        Hair = Color.white,                  Cloth = Color.white },
            new() { Name = "Hair_Blonde",     Hair = new Color(1.35f, 1.10f, 0.62f), Cloth = Color.white },
            new() { Name = "Hair_Black",      Hair = new Color(0.18f, 0.16f, 0.16f), Cloth = Color.white },
            new() { Name = "Hair_Ginger",     Hair = new Color(1.30f, 0.52f, 0.20f), Cloth = Color.white },
            new() { Name = "Cloth_Red",       Hair = Color.white,                  Cloth = new Color(1.45f, 0.28f, 0.24f) },
            new() { Name = "Cloth_Blue",      Hair = Color.white,                  Cloth = new Color(0.30f, 0.48f, 1.40f) },
            new() { Name = "Cloth_Olive",     Hair = Color.white,                  Cloth = new Color(0.72f, 0.80f, 0.42f) },
            new() { Name = "Hair_Ginger_Cloth_Blue",
                                            Hair = new Color(1.30f, 0.52f, 0.20f), Cloth = new Color(0.30f, 0.48f, 1.40f) },
        };

        public static void Apply()
        {
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogError($"[variants] shader {ShaderName} not found");
                return;
            }

            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/Civilian_Male_RegionMask.png");
            var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/Image_0.jpg");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/normal.png");
            var emission = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/Image_3.jpg");

            if (mask == null || baseMap == null || normal == null || emission == null)
            {
                Debug.LogError($"[variants] missing an input - mask={mask != null} base={baseMap != null} " +
                               $"normal={normal != null} emission={emission != null}");
                return;
            }

            Directory.CreateDirectory(Path.Combine(Application.dataPath, "..", OutFolder));
            AssetDatabase.Refresh();

            var created = new List<Material>();
            foreach (var v in Variants)
            {
                var path = $"{OutFolder}/Civilian_{v.Name}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(shader);
                    AssetDatabase.CreateAsset(mat, path);
                }

                mat.shader = shader;
                mat.SetTexture("_BaseMap", baseMap);
                mat.SetTexture("_BumpMap", normal);
                mat.SetTexture("_EmissionMap", emission);
                mat.SetTexture("_TintMask", mask);

                mat.SetColor("_BaseColor", Color.white);
                mat.SetColor("_HairTint", v.Hair);
                mat.SetColor("_SkinTint", Color.white);   // skin is never tinted by these variants
                mat.SetColor("_ClothTint", v.Cloth);
                mat.SetColor("_EmissionColor", Color.white);

                // The corrected values from the earlier material audit: dim smoothness, highlights OFF.
                // Setting them explicitly means a variant cannot inherit a brighter look than the
                // material it replaces.
                mat.SetFloat("_Smoothness", 0.1f);
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_BumpScale", 1f);
                mat.SetFloat("_OcclusionStrength", 1f);
                mat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Back);
                mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");

                EditorUtility.SetDirty(mat);
                created.Add(mat);
                Debug.Log($"[variants] {v.Name,-24} hair={v.Hair} cloth={v.Cloth} -> {path}");
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // ---- prove each material actually resolves its mask -------------------------------------
            foreach (var mat in created)
            {
                var m = mat.GetTexture("_TintMask");
                Debug.Log($"[variants] check {mat.name,-34} mask={(m != null ? m.name : "NULL")} " +
                          $"shader={(mat.shader != null ? mat.shader.name : "NULL")} " +
                          $"hair={mat.GetColor("_HairTint")} cloth={mat.GetColor("_ClothTint")}");
            }

            RenderVariants(created);
            Debug.Log("DONE_VARIANTS");
        }

        private static void RenderVariants(List<Material> materials)
        {
            var prefabPath = $"{Folder}/Zombie_Civilian_Zombie.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                Debug.LogWarning($"[variants] no prefab at {prefabPath}; skipping the render check");
                return;
            }

            const int w = 380, h = 520;
            var outDir = "A:/Zombera/artifacts/variant-verify";
            Directory.CreateDirectory(outDir);

            var camGo = new GameObject("VariantCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.16f, 0.17f, 0.19f);
            cam.fieldOfView = 32f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 30f;

            var keyGo = new GameObject("VariantKey");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.5f;
            keyGo.transform.rotation = Quaternion.Euler(48f, 34f, 0f);

            var fillGo = new GameObject("VariantFill");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.6f;
            fillGo.transform.rotation = Quaternion.Euler(70f, -125f, 0f);

            var shot = new List<string>();
            foreach (var mat in materials)
            {
                // Render the prefab head-and-torso so hair and clothing are both legible.
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.transform.position = Vector3.zero;
                instance.transform.rotation = Quaternion.identity;

                foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = new Material[r.sharedMaterials.Length];
                    for (var i = 0; i < mats.Length; i++) mats[i] = mat;
                    r.sharedMaterials = mats;
                }

                var bounds = new Bounds(instance.transform.position, Vector3.zero);
                var any = false;
                foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
                {
                    if (!any) { bounds = r.bounds; any = true; }
                    else bounds.Encapsulate(r.bounds);
                }

                // Frame the upper body: the interesting regions are the head and the jacket.
                var focus = new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * 0.80f, bounds.center.z);
                camGo.transform.position = focus + new Vector3(0f, 0.06f, -1.15f);
                camGo.transform.LookAt(focus);
                cam.targetTexture = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);

                cam.Render();

                var prev = RenderTexture.active;
                RenderTexture.active = cam.targetTexture;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                var png = $"{outDir}/civilian_{mat.name.Replace("Civilian_", "")}.png";
                File.WriteAllBytes(png, tex.EncodeToPNG());
                shot.Add(png);
                Debug.Log($"[variants] rendered {mat.name} -> {png}");

                Object.DestroyImmediate(tex);
                RenderTexture.ReleaseTemporary(cam.targetTexture);
                cam.targetTexture = null;
                Object.DestroyImmediate(instance);
            }

            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(keyGo);
            Object.DestroyImmediate(fillGo);
            Debug.Log($"[variants] rendered {shot.Count} image(s) into {outDir}");
        }
    }
}
