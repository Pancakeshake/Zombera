// Render every zombie prefab, instance by instance, through Unity itself - one image at a time.
//
// WHY NOT A SCENE VIEW SCREENSHOT. The prefabs are what the game loads, and the only honest check of "the
// retopology is in Unity" is a render produced from the prefab assets by the same renderer the game uses.
// A scene-view grab proves only that some scene contains something.
//
// Each prefab is instantiated on its own, framed by its own bounds, rendered to a texture and written to
// artifacts/. Nothing is saved into any scene and nothing is left behind: the instance is destroyed in a
// finally block, so a failure part-way cannot contaminate the open scene.
//
// Entry point: RenderZombiePrefabs.All
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class RenderZombiePrefabs
    {
        private const int Width = 420;
        private const int Height = 620;

        internal static string All()
        {
            var log = new StringBuilder();
            string projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            string outDir = Path.Combine(projectRoot, "artifacts", "prefab-render");
            Directory.CreateDirectory(outDir);

            var prefabs = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/01_Game/04_Zombies" }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                string n = Path.GetFileNameWithoutExtension(p);
                if (n.StartsWith("Zombie_") && !prefabs.Contains(p)) prefabs.Add(p);
            }
            prefabs.Sort(StringComparer.OrdinalIgnoreCase);

            // A camera and a light of our own. Relying on whatever the open scene happens to contain is how
            // earlier probes rendered the wrong thing: this project's ZombieTest scene carries leftover
            // probe objects, and a scene camera can be anywhere.
            var camGo = new GameObject("__render_cam");
            var camera = camGo.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.16f, 0.17f, 0.19f, 1f);
            camera.fieldOfView = 32f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 200f;
            camGo.transform.rotation = Quaternion.Euler(4f, 180f, 0f);

            var lightGo = new GameObject("__render_light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.color = new Color(1f, 0.97f, 0.92f);
            lightGo.transform.rotation = Quaternion.Euler(38f, 152f, 0f);

            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = rt;

            // HIDE whatever is already in the open scene, and put it back afterwards.
            //
            // MEASURED: the first version of this rendered the prefab correctly but framed it alongside the
            // leftovers in the currently open scene - a civilian and a patient standing in the background of
            // every single image, which makes each render useless as evidence about the prefab. The objects
            // are only deactivated and their prior active state is restored in the finally block; nothing in
            // the scene is modified on disk.
            var sceneRoots = new List<(GameObject Go, bool WasActive)>();
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (activeScene.IsValid())
            {
                foreach (var go in activeScene.GetRootGameObjects())
                {
                    if (go == null) continue;
                    sceneRoots.Add((go, go.activeSelf));
                    go.SetActive(false);
                }
            }

            int rendered = 0;
            try
            {
                foreach (var path in prefabs)
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    GameObject instance = null;
                    try
                    {
                        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                        if (asset == null) { log.AppendLine($"{name}: load failed"); continue; }
                        instance = (GameObject)PrefabUtility.InstantiatePrefab(asset);

                        var renderers = instance.GetComponentsInChildren<Renderer>(true);
                        if (renderers.Length == 0) { log.AppendLine($"{name}: no renderer"); continue; }
                        var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                        int tris = smr != null && smr.sharedMesh != null ? smr.sharedMesh.triangles.Length / 3 : 0;

                        // Frame on the RENDERED bounds, so the camera does not depend on the asset's pivot:
                        // several of these meshes are authored in centimetres with a 0.01 armature scale, so
                        // an origin-based framing puts the camera inside the character.
                        var b = renderers[0].bounds;
                        for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                        float radius = Mathf.Max(b.extents.x, b.extents.y, b.extents.z);
                        float distance = radius / Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.35f;
                        camera.transform.position = b.center + new Vector3(0f, 0f, -distance);
                        camera.transform.LookAt(b.center);
                        camera.nearClipPlane = Mathf.Max(0.01f, distance - radius * 3f);

                        // The light is rotated to follow the camera so every character is lit identically
                        // from the front-left; a fixed world light would light them from different angles as
                        // the camera moves.
                        lightGo.transform.rotation = camera.transform.rotation * Quaternion.Euler(28f, -35f, 0f);

                        camera.Render();
                        RenderTexture.active = rt;
                        var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                        tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                        tex.Apply();
                        RenderTexture.active = null;

                        string file = Path.Combine(outDir, name + ".png");
                        File.WriteAllBytes(file, tex.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(tex);

                        log.AppendLine($"{name}: tris={tris} bounds={b.size:F2} dist={distance:F2} -> {Path.GetFileName(file)}");
                        rendered++;
                    }
                    catch (Exception ex)
                    {
                        log.AppendLine($"{name}: FAILED {ex.GetType().Name}: {ex.Message}");
                    }
                    finally
                    {
                        if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
                    }
                }
            }
            finally
            {
                foreach (var entry in sceneRoots)
                    if (entry.Go != null) entry.Go.SetActive(entry.WasActive);
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(camGo);
                UnityEngine.Object.DestroyImmediate(lightGo);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }

            log.AppendLine($"rendered {rendered}/{prefabs.Count} -> {outDir}");
            return log.ToString();
        }
    }
}
