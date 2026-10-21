using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.Characters
{
    /// <summary>
    /// Renders one character material under identical conditions and reports per-image luminance.
    /// </summary>
    /// <remarks>
    /// WRITTEN BECAUSE A VISUAL CHECK WAS NOT ENOUGH. Every colour variant rendered plausibly, but the
    /// ALL-WHITE reference came out almost black - which is the one variant that must equal the original
    /// look. A mean-luminance number per image distinguishes "this variant is dim" from "the reference is
    /// broken", and neither is visible by eyeballing a single frame.
    /// </remarks>
    internal static class MeasureVariantRender
    {
        private const string Folder = "Assets/01_Game/04_Zombies/Assets/Civilian Zombie";
        private const int W = 380, H = 520;

        public static void Apply()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                $"{Folder}/Zombie_Civilian_Zombie.prefab");
            if (prefab == null) { Debug.LogError("[measure] prefab missing"); return; }

            var matDir = $"{Folder}/Variants";
            var guids = AssetDatabase.FindAssets("t:Material", new[] { matDir });
            var paths = new List<string>();
            foreach (var g in guids) paths.Add(AssetDatabase.GUIDToAssetPath(g));
            paths.Sort();

            var camGo = new GameObject("MeasureCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.16f, 0.17f, 0.19f);
            cam.fieldOfView = 32f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 30f;

            var keyGo = new GameObject("MeasureKey");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.5f;
            keyGo.transform.rotation = Quaternion.Euler(48f, 34f, 0f);

            var fillGo = new GameObject("MeasureFill");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.6f;
            fillGo.transform.rotation = Quaternion.Euler(70f, -125f, 0f);

            var rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32);

            Debug.Log("[measure] material                              meanLum  p05    p50    p95   black%");
            foreach (var path in paths)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) continue;

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.transform.position = Vector3.zero;
                instance.transform.rotation = Quaternion.identity;
                foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = new Material[r.sharedMaterials.Length];
                    for (var i = 0; i < mats.Length; i++) mats[i] = mat;
                    r.sharedMaterials = mats;
                }

                var bounds = new Bounds(Vector3.zero, Vector3.zero);
                var any = false;
                foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
                {
                    if (!any) { bounds = r.bounds; any = true; } else bounds.Encapsulate(r.bounds);
                }
                var focus = new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * 0.80f, bounds.center.z);
                camGo.transform.position = focus + new Vector3(0f, 0.06f, -1.15f);
                camGo.transform.LookAt(focus);

                cam.targetTexture = rt;
                cam.Render();

                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                var px = tex.GetPixels();
                var lums = new List<float>(px.Length);
                var black = 0;
                foreach (var c in px)
                {
                    var l = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                    lums.Add(l);
                    // The background is ~0.17 luminance; "black" means the SURFACE went dark, so only
                    // count pixels well below the background.
                    if (l < 0.05f) black++;
                }
                lums.Sort();
                var mean = 0f;
                foreach (var l in lums) mean += l;
                mean /= lums.Count;

                var p05 = lums[(int)(lums.Count * 0.05f)];
                var p50 = lums[lums.Count / 2];
                var p95 = lums[(int)(lums.Count * 0.95f)];
                Debug.Log($"[measure] {mat.name,-36} {mean:F4}  {p05:F4} {p50:F4} {p95:F4}  " +
                          $"{100f * black / lums.Count:F1}%");

                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(instance);
            }

            RenderTexture.ReleaseTemporary(rt);
            cam.targetTexture = null;
            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(keyGo);
            Object.DestroyImmediate(fillGo);

            // ---- compare against the SHIPPING material, which is the real reference -----------------
            var ship = AssetDatabase.LoadAssetAtPath<Material>(
                $"{Folder}/Civilian_Male_Retopo.mat");
            if (ship != null)
            {
                Debug.Log($"[measure] shipping material shader = {ship.shader.name}, " +
                          $"baseMap={(ship.GetTexture("_BaseMap") != null ? ship.GetTexture("_BaseMap").name : "NULL")}, " +
                          $"smooth={ship.GetFloat("_Smoothness")}, " +
                          $"specOff={ship.IsKeywordEnabled("_SPECULARHIGHLIGHTS_OFF")}");
            }

            Debug.Log("DONE_MEASURE");
        }
    }
}
