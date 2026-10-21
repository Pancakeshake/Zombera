// Render + verify the baked UMA civilian prefab.
//
// TWO INDEPENDENT PROOFS, because a render alone cannot distinguish "the rig works" from "the mesh
// happens to look right at rest":
//   1. GEOMETRIC. BakeMesh() the skinned mesh at rest and again after driving the Humanoid avatar
//      through HumanPoseHandler, and compare the vertex bounds. If the avatar did not bind, the two
//      are byte-identical. This is the check that cannot be fooled by a nice-looking screenshot.
//   2. VISUAL. Lit and UNLIT passes. Unlit separates a TEXTURE defect from a SHADING one - and here it
//      also answers a live question: the baked materials kept UMA's own shaders (UMA/Diffuse_Normal_
//      Metallic). If those are built-in-pipeline shaders they render as error magenta under URP, and
//      only an unlit pass proves the atlas itself is intact.
//
// ISOLATION: an additive empty scene plus a culling layer on every object. A preview scene is excluded
// from a normal Camera's scene culling mask - it renders the open world and none of its own contents.
//
// Entry point: RenderBakedCivilian.Run
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.AgentScripts
{
    internal static class RenderBakedCivilian
    {
        private const string PrefabPath = "Assets/00_Inbox/Characters/UmaCivilians/Civilian_Baked_20260119.prefab";
        private const string OutDir = "artifacts/uma-civilian";

        // Unnamed in TagManager.asset, so nothing in the project is expected to be on it.
        private const int Layer = 31;

        internal static string Run()
        {
            var sb = new StringBuilder(4096);
            AssetDatabase.Refresh();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (asset == null)
            {
                sb.AppendLine("[FAIL] prefab not found: " + PrefabPath);
                return sb.ToString();
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var created = new List<GameObject>();
            var temps = new List<Object>();
            RenderTexture rt = null;
            Texture2D tex = null;

            try
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                created.Add(inst);

                // Everything on the culling layer, or the camera renders the open world behind it.
                foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                    t.gameObject.layer = Layer;

                var smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var animator = inst.GetComponentInChildren<Animator>(true);
                if (smr == null)
                {
                    sb.AppendLine("[FAIL] no SkinnedMeshRenderer on the prefab");
                    return sb.ToString();
                }

                DescribeRig(smr, animator, sb);

                var restBounds = MeasureSkinned(smr, temps);
                sb.AppendLine(string.Format("rest  bounds centre={0} size={1}",
                    restBounds.center.ToString("F4"), restBounds.size.ToString("F4")));

                // ---------------------------------------------------------------- camera + lights
                var union = restBounds;
                const float aspect = 1800f / 900f;
                var byWidth = union.extents.x * 1.10f / (Mathf.Tan(15f * Mathf.Deg2Rad) * aspect);
                var byHeight = union.extents.y * 1.45f / Mathf.Tan(15f * Mathf.Deg2Rad);
                var distance = Mathf.Max(byWidth, byHeight);

                var cam = new GameObject("cam", typeof(Camera)).GetComponent<Camera>();
                created.Add(cam.gameObject);
                SceneManager.MoveGameObjectToScene(cam.gameObject, scene);
                cam.gameObject.layer = Layer;
                cam.cullingMask = 1 << Layer;
                cam.fieldOfView = 30f;
                // Characters face +Z as imported, so the camera sits on the +Z side looking back.
                cam.transform.position = new Vector3(union.center.x, union.center.y, union.max.z + distance);
                cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.10f, 0.11f, 0.14f);
                sb.AppendLine(string.Format("camera distance={0:F2} m", distance));

                created.Add(NewLight(scene, "key", new Vector3(50f, -35f, 0f), 1.6f));
                created.Add(NewLight(scene, "fill", new Vector3(14f, 150f, 0f), 0.8f));
                created.Add(NewLight(scene, "rim", new Vector3(64f, 10f, 0f), 1.1f));

                var dir = Path.Combine(Directory.GetCurrentDirectory(), OutDir);
                Directory.CreateDirectory(dir);

                // LIT, full body and head band.
                Render(cam, ref rt, ref tex, sb, dir, "prefab-civilian",
                    1800, 900, 30f, cam.transform.position);
                Render(cam, ref rt, ref tex, sb, dir, "prefab-civilian-head",
                    1800, 500, 14f, new Vector3(union.center.x, union.max.y - 0.30f, union.max.z + distance));

                // ---------------------------------------------------------------- pose proof
                var posed = ApplyTestPose(animator, sb);
                if (posed)
                {
                    var posedBounds = MeasureSkinned(smr, temps);
                    sb.AppendLine(string.Format("posed bounds centre={0} size={1}",
                        posedBounds.center.ToString("F4"), posedBounds.size.ToString("F4")));

                    var centreDelta = Vector3.Distance(restBounds.center, posedBounds.center);
                    var sizeDelta = (posedBounds.size - restBounds.size).magnitude;
                    sb.AppendLine(string.Format(
                        "DEFORMATION centreDelta={0:F4} m sizeDelta={1:F4} m", centreDelta, sizeDelta));

                    // A rig that did not bind produces IDENTICAL geometry, so this threshold is the whole
                    // difference between "the prefab has a skeleton" and "the prefab has a working one".
                    sb.AppendLine(centreDelta > 0.01f || sizeDelta > 0.01f
                        ? "RIG_VERDICT=DEFORMS"
                        : "RIG_VERDICT=STATIC (avatar did not bind - skinning is not reaching the bones)");

                    Render(cam, ref rt, ref tex, sb, dir, "prefab-civilian-posed",
                        1800, 900, 30f, cam.transform.position);
                }
                else
                {
                    sb.AppendLine("RIG_VERDICT=UNKNOWN (could not drive a human pose)");
                }

                // ---------------------------------------------------------------- unlit
                var unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
                var baseTex = FindBaseMap(smr);
                if (unlitShader != null && baseTex != null)
                {
                    var unlit = new Material(unlitShader);
                    temps.Add(unlit);
                    unlit.SetTexture("_BaseMap", baseTex);

                    // MESH RENDERERS ONLY. Swapping every renderer's material also hits any TextMesh or
                    // helper object and renders the atlas across it. A MeshFilter distinguishes them.
                    foreach (var r in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        r.sharedMaterial = unlit;

                    Render(cam, ref rt, ref tex, sb, dir, "prefab-civilian-unlit",
                        1800, 900, 30f, cam.transform.position);

                    foreach (var m in smr.sharedMaterials)
                    {
                        if (m == null) continue;
                        sb.AppendLine("material shader=" + m.shader.name +
                                      " supported=" + m.shader.isSupported +
                                      " baseMap=" + (m.GetTexture("_BaseMap") != null));
                    }
                }
                else
                {
                    sb.AppendLine("unlit pass SKIPPED shader=" + (unlitShader != null) + " baseTex=" + (baseTex != null));
                }
            }
            finally
            {
                if (rt != null) Object.DestroyImmediate(rt);
                if (tex != null) Object.DestroyImmediate(tex);
                for (var i = 0; i < temps.Count; i++)
                    if (temps[i] != null) Object.DestroyImmediate(temps[i]);
                for (var i = 0; i < created.Count; i++)
                    if (created[i] != null) Object.DestroyImmediate(created[i]);

                EditorSceneManager.CloseScene(scene, true);
            }

            return sb.ToString();
        }

        private static void DescribeRig(SkinnedMeshRenderer smr, Animator animator, StringBuilder sb)
        {
            var mesh = smr.sharedMesh;
            var tris = 0;
            for (var s = 0; s < mesh.subMeshCount; s++) tris += (int)(mesh.GetIndexCount(s) / 3);

            sb.AppendLine(string.Format(
                "mesh verts={0} tris={1} subMeshes={2} materials={3} bones={4} rootBone={5}",
                mesh.vertexCount, tris, mesh.subMeshCount, smr.sharedMaterials.Length,
                smr.bones != null ? smr.bones.Length : 0,
                smr.rootBone != null ? smr.rootBone.name : "(null)"));

            sb.AppendLine("mesh readable=" + mesh.isReadable + " bindposes=" + mesh.bindposes.Length);

            var weighted = 0;
            var weights = mesh.boneWeights;
            if (weights != null)
            {
                for (var i = 0; i < weights.Length; i++)
                {
                    var w = weights[i];
                    if (w.weight0 > 0f || w.weight1 > 0f || w.weight2 > 0f || w.weight3 > 0f) weighted++;
                }
            }
            sb.AppendLine("weightedVertices=" + weighted + "/" + mesh.vertexCount);

            if (animator == null)
            {
                sb.AppendLine("animator=(null)");
                return;
            }

            var avatar = animator.avatar;
            sb.AppendLine("avatar=" + (avatar != null) +
                          " isHuman=" + (avatar != null && avatar.isHuman) +
                          " isValid=" + (avatar != null && avatar.isValid));

            if (animator.avatar != null && animator.avatar.isHuman)
                sb.AppendLine("hasController=" + (animator.runtimeAnimatorController != null));
        }

        private static bool ApplyTestPose(Animator animator, StringBuilder sb)
        {
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
            {
                sb.AppendLine("pose SKIPPED: no valid Humanoid avatar");
                return false;
            }

            try
            {
                using (var handler = new HumanPoseHandler(animator.avatar, animator.transform))
                {
                    var pose = new HumanPose();
                    handler.GetHumanPose(ref pose);

                    var applied = 0;
                    applied += SetMuscle(pose.muscles, "Left Arm Down-Up", -0.7f, sb);
                    applied += SetMuscle(pose.muscles, "Right Arm Front-Back", 0.6f, sb);
                    applied += SetMuscle(pose.muscles, "Left Leg Front-Back", 0.5f, sb);
                    applied += SetMuscle(pose.muscles, "Spine Front-Back", 0.25f, sb);

                    sb.AppendLine("pose muscles applied=" + applied + "/4");
                    if (applied == 0)
                    {
                        sb.AppendLine("pose FAILED: none of the muscle names resolved");
                        return false;
                    }

                    handler.SetHumanPose(ref pose);
                    return true;
                }
            }
            catch (System.Exception exception)
            {
                sb.AppendLine("pose EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                return false;
            }
        }

        private static int SetMuscle(float[] muscles, string name, float value, StringBuilder sb)
        {
            for (var i = 0; i < HumanTrait.MuscleCount && i < muscles.Length; i++)
            {
                if (!string.Equals(HumanTrait.MuscleName[i], name, System.StringComparison.OrdinalIgnoreCase))
                    continue;

                muscles[i] = value;
                return 1;
            }

            sb.AppendLine("  muscle not found: '" + name + "'");
            return 0;
        }

        /// <summary>
        ///     Real deformed geometry. SkinnedMeshRenderer.bounds is stale in edit mode - measured
        ///     earlier this session - so every measurement here goes through BakeMesh.
        /// </summary>
        private static Bounds MeasureSkinned(SkinnedMeshRenderer smr, List<Object> temps)
        {
            var baked = new Mesh();
            temps.Add(baked);
            smr.BakeMesh(baked, true);

            var vertices = baked.vertices;
            if (vertices == null || vertices.Length == 0) return new Bounds();

            // BakeMesh writes the renderer's LOCAL space, so lift the result into world space.
            var toWorld = smr.transform.localToWorldMatrix;
            var bounds = new Bounds(toWorld.MultiplyPoint3x4(vertices[0]), Vector3.zero);
            for (var i = 1; i < vertices.Length; i++)
                bounds.Encapsulate(toWorld.MultiplyPoint3x4(vertices[i]));

            return bounds;
        }

        private static Texture FindBaseMap(SkinnedMeshRenderer smr)
        {
            foreach (var m in smr.sharedMaterials)
            {
                if (m == null) continue;
                var t = m.GetTexture("_BaseMap");
                if (t != null) return t;
            }
            return null;
        }

        private static void Render(
            Camera cam, ref RenderTexture rt, ref Texture2D tex, StringBuilder sb,
            string dir, string name, int width, int height, float fov, Vector3 position)
        {
            if (rt != null) { Object.DestroyImmediate(rt); rt = null; }
            if (tex != null) { Object.DestroyImmediate(tex); tex = null; }

            rt = new RenderTexture(width, height, 24);
            cam.fieldOfView = fov;
            cam.transform.position = position;
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture.active = rt;
            tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            // Coverage is the cheapest guard against a silently empty frame, which every step above can
            // produce without erroring.
            var pixels = tex.GetPixels32();
            var background = cam.backgroundColor;
            var nonBackground = 0;
            long magenta = 0;
            foreach (var p in pixels)
            {
                if (Mathf.Abs(p.r / 255f - background.r) > 0.05f ||
                    Mathf.Abs(p.g / 255f - background.g) > 0.05f ||
                    Mathf.Abs(p.b / 255f - background.b) > 0.05f) nonBackground++;

                // URP's shader-error colour. Counting it turns "the model looks a bit pink" into a number.
                if (p.r > 200 && p.g < 60 && p.b > 200) magenta++;
            }

            var percent = 100f * nonBackground / pixels.Length;
            var magentaPercent = 100f * magenta / pixels.Length;
            sb.AppendLine(string.Format("{0}: coverage {1:F1}% magenta {2:F2}%", name, percent, magentaPercent));
            if (percent < 2f) sb.AppendLine("[WARN] frame is nearly empty");

            var path = Path.Combine(dir, "unity-" + name + ".png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            sb.AppendLine("WROTE " + path);
        }

        private static GameObject NewLight(Scene scene, string name, Vector3 euler, float intensity)
        {
            var go = new GameObject(name, typeof(Light));
            SceneManager.MoveGameObjectToScene(go, scene);
            go.layer = Layer;
            var light = go.GetComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            light.cullingMask = 1 << Layer;
            go.transform.rotation = Quaternion.Euler(euler);
            return go;
        }
    }
}
