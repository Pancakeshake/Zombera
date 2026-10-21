// Render the three NPC LOD tiers side by side in Unity from ONE atlas, and write a PNG.
//
// WHY THE TIERS ARE DRAWN AS STATIC BAKED MESHES RATHER THAN SKINNED ONES. Three attempts to draw three
// instantiations of the skinned asset produced one visible character every time, and the reason is not
// culling in any form I could defeat:
//
//   * the instances were verified correct - right renderer enabled, activeInHierarchy, baked bounds at
//     x = 0 / -1.30 / -2.60, size (1.62, 1.70, 0.36) each;
//   * `updateWhenOffscreen = true` corrected the world `bounds` and changed NOTHING in the output;
//   * the imported skin's `localBounds` is degenerate - size (0.02, 0.01, 0.01) for a 1.70 m character -
//     but assigning a 10-unit localBounds changed nothing either, because Unity recomputes it for a skinned
//     mesh. Coverage came back byte-identical at 77012 px both times.
//
// A LOD comparison does not need skinning anyway: the tiers are the same character at rest, and the bind is
// already verified numerically (rest deviation 0.000000 on all three, every test bone moving vertices on both
// sides). So each tier is BakeMesh'd once into a static mesh, placed at its slot, and drawn with the material
// the FBX imported - which is the thing under test here. The atlas is NOT overridden: if the .fbm textures
// resolved, all three come out textured from one 2048 set, and the per-tier texture slots are printed rather
// than assumed.
//
// ISOLATION: an additive empty scene plus a culling layer on every object. A preview scene is excluded from a
// normal Camera's scene culling mask - it renders the open world and none of its own contents - and a camera
// with no culling restriction renders the world behind the subjects. Both were measured the hard way.
//
// Entry point: RenderNpcLodChain.Run
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.AgentScripts
{
    internal static class RenderNpcLodChain
    {
        private const string Fbx = "Assets/00_Inbox/Models/NPC_LODChain/NPC_LODs.fbx";
        private const string OutDir = "artifacts/npc-lodchain";

        // Unnamed in TagManager.asset, so nothing in the project is expected to be on it.
        private const int Layer = 31;

        internal static string Run()
        {
            var sb = new StringBuilder(4096);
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

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
            if (asset == null)
            {
                sb.AppendLine($"[FAIL] FBX not found: {Fbx}");
                return sb.ToString();
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var created = new List<GameObject>();
            var meshes = new List<Mesh>();
            var extraMats = new List<Material>();
            var boundsList = new List<Bounds>();
            RenderTexture rt = null;
            Texture2D tex = null;
            GameObject camObj = null;

            try
            {
                // One instance, purely as a source of meshes and materials.
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                created.Add(inst);

                var renderers = new List<SkinnedMeshRenderer>();
                foreach (var r in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true)) renderers.Add(r);
                renderers.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                sb.AppendLine($"tiers in the asset: {string.Join(", ", renderers.ConvertAll(r => r.name))}");
                if (renderers.Count == 0)
                {
                    sb.AppendLine("[FAIL] no SkinnedMeshRenderer in the asset");
                    return sb.ToString();
                }

                const float spacing = 1.30f;
                Texture baseTex = null;
                Material tierMat = null;
                for (var i = 0; i < renderers.Count; i++)
                {
                    var smr = renderers[i];
                    var baked = new Mesh();
                    smr.BakeMesh(baked, true);
                    meshes.Add(baked);

                    // BakeMesh works in the renderer's LOCAL space; push it to world so the static object can
                    // sit at identity and be positioned by its transform alone. Normals need the inverse
                    // transpose, not the plain matrix, or a mirrored axis flips them.
                    var M = smr.localToWorldMatrix;
                    var verts = baked.vertices;
                    for (var k = 0; k < verts.Length; k++) verts[k] = M.MultiplyPoint3x4(verts[k]);
                    var norms = baked.normals;
                    var NM = M.inverse.transpose;
                    for (var k = 0; k < norms.Length; k++) norms[k] = NM.MultiplyVector(norms[k]).normalized;
                    baked.vertices = verts;
                    baked.normals = norms;
                    baked.RecalculateBounds();

                    var go = new GameObject(smr.name);
                    created.Add(go);
                    SceneManager.MoveGameObjectToScene(go, scene);
                    go.layer = Layer;
                    go.AddComponent<MeshFilter>().sharedMesh = baked;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = smr.sharedMaterial;
                    if (tierMat == null)
                    {
                        tierMat = smr.sharedMaterial;
                        if (tierMat != null) baseTex = tierMat.GetTexture("_BaseMap");
                    }

                    // NEGATIVE slot X: the camera sits at +Z looking back, so camera-right equals world -X and a
                    // larger world X renders further LEFT. Positive spacing would put LOD2 leftmost.
                    var slotX = -i * spacing;
                    var b = baked.bounds;
                    go.transform.position = new Vector3(slotX - b.center.x, -b.min.y, -b.center.z);
                    var placed = new Bounds(go.transform.position + b.center, b.size);
                    boundsList.Add(placed);

                    var tris = baked.triangles.Length / 3;
                    var texReport = $"uv0={baked.uv.Length} verts={baked.vertexCount}";
                    if (mr.sharedMaterial != null)
                    {
                        var mat = mr.sharedMaterial;
                        var slots = new List<string>();
                        foreach (var prop in mat.GetTexturePropertyNames())
                        {
                            var t = mat.GetTexture(prop);
                            if (t != null) slots.Add($"{prop}={t.name}");
                        }
                        texReport += $" mat='{mat.name}' textures={slots.Count} [{string.Join(", ", slots)}]";
                    }
                    sb.AppendLine($"{smr.name,-12} tris={tris,-6} size={b.size.ToString("F3")} {texReport}");

                    var labelGo = new GameObject($"{smr.name} label");
                    created.Add(labelGo);
                    SceneManager.MoveGameObjectToScene(labelGo, scene);
                    labelGo.layer = Layer;
                    labelGo.transform.position = new Vector3(slotX, placed.max.y + 0.14f, 0f);
                    labelGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);   // readable from the +Z camera
                    var text = labelGo.AddComponent<TextMesh>();
                    text.text = $"{smr.name}  {tris} tris";
                    text.characterSize = 0.011f;
                    text.fontSize = 90;
                    text.anchor = TextAnchor.MiddleCenter;
                    text.color = new Color(1f, 0.95f, 0.8f, 1f);
                }

                var union = new Bounds();
                var first = true;
                foreach (var b in boundsList)
                {
                    if (first) { union = b; first = false; }
                    else union.Encapsulate(b);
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
                cam.cullingMask = 1 << Layer;
                cam.fieldOfView = 30f;
                // Characters face +Z as imported, so the camera sits on the +Z side looking back.
                cam.transform.position = new Vector3(union.center.x, union.center.y, union.max.z + distance);
                cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.10f, 0.11f, 0.14f);
                sb.AppendLine($"camera distance={distance:F2} m");

                created.Add(NewLight(scene, "key", new Vector3(50f, -35f, 0f), 1.6f));
                created.Add(NewLight(scene, "fill", new Vector3(14f, 150f, 0f), 0.8f));
                created.Add(NewLight(scene, "rim", new Vector3(64f, 10f, 0f), 1.1f));

                var dir = Path.Combine(Directory.GetCurrentDirectory(), OutDir);
                Directory.CreateDirectory(dir);

                // TWO VIEWS. The full row shows the silhouette and is where a tier difference would show as
                // popping; the head band at a narrow field of view is where the TEXTURE is legible. At
                // full-body framing a white t-shirt and pale skin read as clay, which is exactly the
                // impression the first textured pass gave.
                var views = new (string Name, int Rx, int Ry, float Fov, Vector3 Pos)[]
                {
                    ("row", 2400, 1200, 30f,
                        new Vector3(union.center.x, union.center.y, union.max.z + distance)),
                    // Narrow FOV rather than a closer camera: the horizontal extent still has to cover the whole
                    // 4.2 m row, and at FOV 14 with this aspect it does while the vertical band drops to about
                    // a metre - head and shoulders only.
                    ("heads", 2400, 640, 14f,
                        new Vector3(union.center.x, union.max.y - 0.40f, union.max.z + distance)),
                    // ONE character, tight on the neck. A black patch shows there on all three tiers and a
                    // row-wide band cannot resolve it - each head is only ~200 px tall at that framing. LOD0
                    // sits at x = 0 (its mesh centre is placed on the slot), neck at about y = 1.5.
                    ("neck", 1400, 1400, 30f,
                        new Vector3(0f, 1.50f, union.max.z + 1.03f)),
                };

                foreach (var v in views)
                {
                    if (rt != null) { Object.DestroyImmediate(rt); rt = null; }
                    if (tex != null) { Object.DestroyImmediate(tex); tex = null; }

                    rt = new RenderTexture(v.Rx, v.Ry, 24);
                    cam.fieldOfView = v.Fov;
                    cam.transform.position = v.Pos;
                    cam.targetTexture = rt;
                    cam.Render();

                    RenderTexture.active = rt;
                    tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;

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
                    sb.AppendLine($"{v.Name}: coverage {pct:F1}%");
                    if (pct < 2f) sb.AppendLine("[WARN] frame is nearly empty");

                    var path = Path.Combine(dir, $"unity-npc-lodchain-{v.Name}.png");
                    File.WriteAllBytes(path, tex.EncodeToPNG());
                    sb.AppendLine($"WROTE {path}");
                }

                // UNLIT PASS, same framing. This separates a TEXTURE defect from a SHADING one, which need
                // opposite fixes: with no lighting at all a dark TEXEL still reads dark, while a patch caused
                // by an occluded, inverted or mis-oriented NORMAL disappears entirely.
                var unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
                if (unlitShader != null && baseTex != null)
                {
                    var unlit = new Material(unlitShader);
                    unlit.SetTexture("_BaseMap", baseTex);
                    extraMats.Add(unlit);
                    foreach (var o in created)
                    {
                        // TIER MESHES ONLY. A TextMesh label also carries a MeshRenderer, so swapping every
                        // renderer's material made the captions render the atlas - visible in an earlier pass
                        // as texture content along the top of the frame. A MeshFilter is what distinguishes a
                        // real mesh from a text label here.
                        if (o.GetComponent<MeshFilter>() == null) continue;
                        var mr2 = o.GetComponent<MeshRenderer>();
                        if (mr2 != null) mr2.sharedMaterial = unlit;
                    }

                    if (rt != null) { Object.DestroyImmediate(rt); rt = null; }
                    if (tex != null) { Object.DestroyImmediate(tex); tex = null; }
                    rt = new RenderTexture(1400, 1400, 24);
                    cam.fieldOfView = 30f;
                    cam.transform.position = new Vector3(0f, 1.50f, union.max.z + 1.03f);
                    // MAGENTA BACKGROUND, deliberately - kept as a permanent HOLE DETECTOR. The neckline once
                    // showed a hard-edged black chevron that the lit pass, the unlit pass and a per-face atlas
                    // sample all failed to explain; it turned out to be a hole showing the camera's clear
                    // colour, which is dark navy and reads as black. No surface can plausibly be magenta, so a
                    // background no material could produce makes any hole in this asset immediately visible.
                    cam.backgroundColor = new Color(1f, 0f, 1f);
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;

                    var unlitPath = Path.Combine(dir, "unity-npc-lodchain-neck-unlit.png");
                    File.WriteAllBytes(unlitPath, tex.EncodeToPNG());
                    sb.AppendLine($"WROTE {unlitPath}");
                }
                else
                {
                    sb.AppendLine("[WARN] unlit pass skipped - URP/Unlit shader or _BaseMap not found");
                }
            }
            finally
            {
                if (camObj != null && camObj.GetComponent<Camera>() != null)
                    camObj.GetComponent<Camera>().targetTexture = null;
                foreach (var go in created)
                    if (go != null) Object.DestroyImmediate(go);
                foreach (var m in meshes)
                    if (m != null) Object.DestroyImmediate(m);
                foreach (var m in extraMats)
                    if (m != null) Object.DestroyImmediate(m);
                if (tex != null) Object.DestroyImmediate(tex);
                if (rt != null) Object.DestroyImmediate(rt);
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
            l.cullingMask = 1 << Layer;
            go.transform.rotation = Quaternion.Euler(euler);
            return go;
        }
    }
}
