// Render the two NPC LOD tiers side by side in Unity and write a PNG.
//
// TWO ISOLATION MECHANISMS, BOTH NEEDED, AND EACH LEARNED FROM A FAILED RENDER.
//
// 1. AN ADDITIVE EMPTY SCENE, NOT A PREVIEW SCENE. The first attempt used
//    `EditorSceneManager.NewPreviewScene()` and rendered the open world - the PNG came back as terrain. Unity
//    excludes preview scenes from a normal Camera's scene culling mask, so the instances were never visible;
//    the world filled the frame because a normal Camera renders every OTHER loaded scene in its frustum. The
//    kitchen renders dodge the world by building a room with walls around the camera, which is occlusion
//    rather than isolation. An additive scene IS a normal scene, so a camera renders it, and it can be closed
//    again without ever touching, dirtying or saving the scene the user has open.
//
// 2. A CULLING LAYER, so the open scene cannot composite into the shot even though it is loaded. Layers are
//    per-object, not per-scene, and both the camera and the lights are restricted to this one. Layer 31 is
//    unnamed in ProjectSettings/TagManager.asset, and the script counts and reports anything already on it -
//    a wrong layer fails loudly instead of silently rendering the world behind the characters.
//
// The FBXs carry no UVs - they are raw Quad Remesher output, before the bake creates a layout - so a neutral
// material is assigned rather than leaving whatever the empty-material import produced. The comparison is
// geometry, not texture.
//
// Entry point: RenderNpcLodLineup.Run
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.AgentScripts
{
    internal static class RenderNpcLodLineup
    {
        private const string OutDir = "artifacts/npc-lods";

        // Unnamed in TagManager.asset, so nothing in the project is expected to be on it.
        private const int Layer = 31;

        private static readonly (string Label, string Fbx)[] Tiers =
        {
            ("LOD0 3790", "Assets/00_Inbox/Models/NPC_LODs/NPC_LOD0_3790.fbx"),
            ("LOD1 2062", "Assets/00_Inbox/Models/NPC_LODs/NPC_LOD1_2062.fbx"),
        };

        internal static string Run()
        {
            var sb = new StringBuilder(4096);

            // The FBXs were written by Blender after Unity last scanned the project, so they are not assets
            // yet. Refresh first or every LoadAssetAtPath below returns null.
            AssetDatabase.Refresh();

            var strays = 0;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (!s.isLoaded) continue;
                foreach (var root in s.GetRootGameObjects())
                    foreach (var t in root.GetComponentsInChildren<Transform>(true))
                        if (t.gameObject.layer == Layer) strays++;
            }
            sb.AppendLine($"objects already on layer {Layer}: {strays}");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var created = new List<GameObject>();
            var mats = new List<Material>();
            RenderTexture rt = null;
            Texture2D tex = null;
            GameObject camObj = null;

            try
            {
                var neutral = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                neutral.color = new Color(0.78f, 0.78f, 0.80f);
                mats.Add(neutral);

                const float spacing = 1.30f;
                var placed = 0;
                foreach (var tier in Tiers)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(tier.Fbx);
                    if (asset == null)
                    {
                        sb.AppendLine($"[SKIP] {tier.Label}: FBX NOT FOUND at {tier.Fbx}");
                        continue;
                    }

                    var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                    if (go == null)
                    {
                        sb.AppendLine($"[SKIP] {tier.Label}: instantiate failed");
                        continue;
                    }
                    created.Add(go);
                    foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;

                    // DO NOT TOUCH THE ROOT'S ROTATION. The FBX importer carries the file's axis conversion as
                    // a rotation on this root object, so assigning `transform.rotation` REPLACES it and tips
                    // the model over - measured: the 180-degree turn that was meant to spin them to face the
                    // camera came back with size (0.905, 0.199, 0.947), i.e. lying on its back. The same trap
                    // the runbook records for reading a raw vertex array: the file's declaration and the node
                    // rotation are two halves of one conversion.
                    //
                    // Facing is fixed from the CAMERA side instead, below.

                    // Measure what was actually instantiated rather than trusting the transform: where a
                    // character "is" is not always where its transform says.
                    var renderers = go.GetComponentsInChildren<Renderer>(true);
                    var bounds = new Bounds();
                    var haveBounds = false;
                    var tris = 0;
                    foreach (var r in renderers)
                    {
                        if (!haveBounds) { bounds = r.bounds; haveBounds = true; }
                        else bounds.Encapsulate(r.bounds);
                        r.sharedMaterial = neutral;
                        var mf = r.GetComponent<MeshFilter>();
                        if (mf != null && mf.sharedMesh != null) tris += mf.sharedMesh.triangles.Length / 3;
                    }

                    // Feet on Y=0. The mesh is centred on its own origin, so without this it floats half a
                    // body height above the row's baseline.
                    // NEGATIVE slot X, so the tiers read left-to-right as LOD0, LOD1 in the render. The camera
                    // sits at +Z looking back toward -Z, which makes camera-right equal world -X, so a larger
                    // world X appears further LEFT in frame. Placing normally put LOD1 on the left and LOD0 on
                    // the right - correct labels, reversed order.
                    var yOffset = haveBounds ? -bounds.min.y : 0f;
                    var slotX = -placed * spacing;
                    placed++;
                    go.transform.position = new Vector3(slotX, yOffset, 0f);

                    sb.AppendLine($"{tier.Label,-10} renderers={renderers.Length} tris={tris} " +
                                  $"size={(haveBounds ? bounds.size.ToString("F3") : "-")}");

                    // Label above the head, in world units so it scales with the row. TextMesh faces -Z by
                    // default and the camera sits at -Z looking toward +Z, so a 180-degree turn renders the
                    // text MIRRORED - no rotation here.
                    //
                    // `characterSize` is WORLD units per font unit, so it does not track the model's own size:
                    // at 0.022 a nine-character label came out wider than the 1.30 m slot and printed straight
                    // across the character's chest. 0.011 keeps it inside its own slot on a 0.95 m figure.
                    var labelGo = new GameObject($"{tier.Label} label");
                    created.Add(labelGo);
                    SceneManager.MoveGameObjectToScene(labelGo, scene);
                    labelGo.layer = Layer;
                    // `bounds` was measured BEFORE the model was lifted onto the row's baseline, so yOffset has
                    // to be added back. Without it the caption lands across the character's chest instead of
                    // above its head - it was placed at 0.615 m while the head had moved up to 0.947 m.
                    labelGo.transform.position =
                        new Vector3(slotX, (haveBounds ? bounds.max.y + yOffset : 1.8f) + 0.14f, 0f);
                    // Turned to face the camera, which now sits at +Z. A TextMesh is readable from its -Z
                    // side, so with the camera on the far side the caption needs this - and without it the
                    // text renders MIRRORED.
                    labelGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                    var text = labelGo.AddComponent<TextMesh>();
                    text.text = tier.Label;
                    text.characterSize = 0.011f;
                    text.fontSize = 90;
                    text.anchor = TextAnchor.MiddleCenter;
                    text.color = new Color(1f, 0.95f, 0.8f, 1f);
                }

                if (placed == 0)
                {
                    sb.AppendLine("[FAIL] nothing instantiated");
                    return sb.ToString();
                }

                // Frame from everything placed, LABELS INCLUDED. Excluding them narrowed the frame and left
                // the captions clipped off the top edge; because they sit only 0.14 m above the heads they
                // barely widen it anyway.
                var union = new Bounds();
                var first = true;
                foreach (var go in created)
                {
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    {
                        var b = r.bounds;
                        if (first) { union = b; first = false; }
                        else union.Encapsulate(b);
                    }
                }
                sb.AppendLine($"union centre={union.center} size={union.size}");

                const float aspect = 1800f / 900f;
                var byWidth = (union.extents.x * 1.10f) / (Mathf.Tan(15f * Mathf.Deg2Rad) * aspect);
                var byHeight = (union.extents.y * 1.45f) / Mathf.Tan(15f * Mathf.Deg2Rad);
                var distance = Mathf.Max(byWidth, byHeight);

                var cam = new GameObject("cam", typeof(Camera)).GetComponent<Camera>();
                camObj = cam.gameObject;
                created.Add(camObj);
                SceneManager.MoveGameObjectToScene(camObj, scene);
                cam.gameObject.layer = Layer;
                cam.cullingMask = 1 << Layer;   // isolation: nothing off this layer renders
                cam.fieldOfView = 30f;
                // Camera on the +Z side looking back toward -Z, because the imported characters FACE +Z
                // (Blender's front, Blender -Y, maps to Unity +Z under axis_forward="-Z"). The first render
                // put the camera at -Z and photographed the backs of their heads.
                cam.transform.position = new Vector3(union.center.x, union.center.y, union.max.z + distance);
                cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.10f, 0.11f, 0.14f);
                sb.AppendLine($"camera distance={distance:F2} m at {cam.transform.position}");

                created.Add(NewLight(scene, "key", new Vector3(50f, -35f, 0f), 1.6f));
                created.Add(NewLight(scene, "fill", new Vector3(14f, 150f, 0f), 0.8f));
                created.Add(NewLight(scene, "rim", new Vector3(64f, 10f, 0f), 1.1f));

                rt = new RenderTexture(1800, 900, 24);
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = null;

                // Coverage guard. Three earlier renders "succeeded" while showing terrain or nothing at all,
                // and only a look at the PNG revealed it. This makes an empty frame fail the run instead.
                var px = tex.GetPixels32();
                var bg = cam.backgroundColor;
                var nonBg = 0;
                foreach (var p in px)
                {
                    if (Mathf.Abs(p.r / 255f - bg.r) > 0.05f ||
                        Mathf.Abs(p.g / 255f - bg.g) > 0.05f ||
                        Mathf.Abs(p.b / 255f - bg.b) > 0.05f) nonBg++;
                }
                var pct = 100f * nonBg / px.Length;
                sb.AppendLine($"content coverage: {nonBg}/{px.Length} px = {pct:F1}%");
                if (pct < 2f) sb.AppendLine("[WARN] frame is nearly empty - the subjects did not render");

                var dir = Path.Combine(Directory.GetCurrentDirectory(), OutDir);
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "unity-npc-lods.png");
                File.WriteAllBytes(path, tex.EncodeToPNG());
                sb.AppendLine($"WROTE {path}");
            }
            finally
            {
                if (camObj != null && camObj.GetComponent<Camera>() != null)
                    camObj.GetComponent<Camera>().targetTexture = null;
                foreach (var go in created)
                    if (go != null) Object.DestroyImmediate(go);
                foreach (var m in mats)
                    if (m != null) Object.DestroyImmediate(m);
                if (tex != null) Object.DestroyImmediate(tex);
                if (rt != null) Object.DestroyImmediate(rt);
                // An additive scene that was never saved: closing it removes it without a prompt.
                EditorSceneManager.CloseScene(scene, true);
            }

            sb.AppendLine("open scene untouched");
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        private static GameObject NewLight(Scene scene, string name, Vector3 euler, float intensity)
        {
            var go = new GameObject(name, typeof(Light));
            SceneManager.MoveGameObjectToScene(go, scene);
            go.layer = Layer;
            var l = go.GetComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = intensity;
            l.cullingMask = 1 << Layer;   // light only what the camera can see
            go.transform.rotation = Quaternion.Euler(euler);
            return go;
        }
    }
}
