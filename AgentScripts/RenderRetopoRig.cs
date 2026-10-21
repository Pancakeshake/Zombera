// Render a retopo FBX's own armature, straight from the asset, and optionally overlay the dense source.
//
// WHY. Two very different failures look identical when a character renders collapsed:
//   (a) the mesh is malformed, so it renders collapsed on its OWN rig too, and
//   (b) the mesh is fine but cannot bind to the prefab's skeleton.
// Only (b) is fixed by re-exporting. Separating them costs one render and prevents exactly the mistake this
// session already made once: paying for a re-export before knowing the export was the problem.
//
// So the instance is built from the FBX asset alone - its own armature, its own bindposes, no prefab, no
// scene objects - and rendered. It is also rendered with its animator DISABLED, so what is on screen is the
// bind pose rather than whatever the default clip does to it.
//
// Entry point: RenderRetopoRig.All
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class RenderRetopoRig
    {
        private static readonly (string Label, string Fbx)[] Targets =
        {
            ("retopo_patient", "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx"),
            ("dense_patient", "Assets/01_Game/04_Zombies/Assets/Hospital patient/Hospital_Zombie.fbx"),
            ("retopo_soldier", "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.fbx"),
            ("retopo_stripper", "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.fbx"),
        };

        private const int Width = 420;
        private const int Height = 620;

        internal static string All()
        {
            var log = new StringBuilder();
            string projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            string outDir = Path.Combine(projectRoot, "artifacts", "retopo-rig-render");
            Directory.CreateDirectory(outDir);

            var camGo = new GameObject("__rig_cam");
            var camera = camGo.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.16f, 0.17f, 0.19f, 1f);
            camera.fieldOfView = 32f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 500f;

            var lightGo = new GameObject("__rig_light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(35f, -30f, 0f);

            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = rt;

            // Hide the open scene so only the asset under test can appear.
            var sceneRoots = new List<(GameObject Go, bool WasActive)>();
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (activeScene.IsValid())
                foreach (var go in activeScene.GetRootGameObjects())
                {
                    if (go == null) continue;
                    sceneRoots.Add((go, go.activeSelf));
                    go.SetActive(false);
                }

            var report = new StringBuilder();
            try
            {
                foreach (var t in Targets)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(t.Fbx);
                    if (asset == null) { report.AppendLine($"{t.Label}: asset not found"); continue; }
                    GameObject inst = null;
                    try
                    {
                        inst = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                        // The clip is not under test, and a default animation would show a deformed pose that
                        // says nothing about the bind. Disabled so the render is the bind pose.
                        foreach (var a in inst.GetComponentsInChildren<Animator>(true)) a.enabled = false;

                        var renderers = inst.GetComponentsInChildren<Renderer>(true);
                        if (renderers.Length == 0) { report.AppendLine($"{t.Label}: no renderer"); continue; }

                        // RENDERED bounds, not the transform origin: these rigs are authored at a 0.01 object
                        // scale, so an origin-based framing puts the camera inside the character.
                        var b = renderers[0].bounds;
                        for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                        var smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
                        int tris = smr != null && smr.sharedMesh != null ? smr.sharedMesh.triangles.Length / 3 : 0;
                        var rootBone = smr != null && smr.rootBone != null ? smr.rootBone : null;

                        float radius = Mathf.Max(b.extents.x, b.extents.y, b.extents.z);
                        float distance = radius / Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.35f;
                        camera.transform.position = b.center + new Vector3(0f, 0f, -distance);
                        camera.transform.LookAt(b.center);
                        lightGo.transform.rotation = camera.transform.rotation * Quaternion.Euler(28f, -35f, 0f);

                        camera.Render();
                        RenderTexture.active = rt;
                        var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                        tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                        tex.Apply();
                        RenderTexture.active = null;
                        string file = Path.Combine(outDir, t.Label + ".png");
                        File.WriteAllBytes(file, tex.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(tex);

                        // The renderer's own bounds are the post-skinning world size: on a healthy character
                        // this is about (1.3, 1.7, 0.4). A collapsed bind shows up here as a near-zero extent
                        // long before it is obvious in a small image.
                        report.AppendLine($"{t.Label}: tris={tris} " +
                                          $"mesh.bounds={smr?.sharedMesh?.bounds.size:F4} " +
                                          $"renderer.bounds={b.size:F4} " +
                                          $"rootBone={(rootBone != null ? rootBone.name : "null")} " +
                                          $"rootBoneScale={(rootBone != null ? rootBone.lossyScale.x.ToString("F5") : "-")} " +
                                          $"armatureScale={(rootBone != null && rootBone.root != null ? rootBone.root.lossyScale.x.ToString("F5") : "-")}");
                    }
                    catch (Exception ex)
                    {
                        report.AppendLine($"{t.Label}: FAILED {ex.GetType().Name}: {ex.Message}");
                    }
                    finally
                    {
                        if (inst != null) UnityEngine.Object.DestroyImmediate(inst);
                    }
                }
            }
            finally
            {
                foreach (var e in sceneRoots) if (e.Go != null) e.Go.SetActive(e.WasActive);
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(camGo);
                UnityEngine.Object.DestroyImmediate(lightGo);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }

            log.Append(report);
            log.AppendLine($"renders -> {outDir}");
            return log.ToString();
        }
    }
}
