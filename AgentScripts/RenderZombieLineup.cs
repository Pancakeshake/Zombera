using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Renders all eleven rebuilt zombies in one row, without touching the open scene.
/// </summary>
/// <remarks>
///     Uses a preview scene the same way the four-up check did: this project keeps a large generated scene
///     open and a stray save is not worth risking for a screenshot, so the instance, camera, lights and
///     render texture all live in a scene that is discarded at the end.
/// </remarks>
public static class RenderZombieLineup
{
    public static string Run()
    {
        var sb = new StringBuilder(4096);

        var prefabs = Directory.GetFiles(
                Path.Combine(Directory.GetCurrentDirectory(), "Assets/01_Game/04_Zombies/Assets"),
                "Zombie_*.prefab", SearchOption.AllDirectories)
            .OrderBy(p => Path.GetFileName(p)).ToArray();
        sb.AppendLine($"found {prefabs.Length} zombie prefabs");

        var outDir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "zombie-lineup");
        Directory.CreateDirectory(outDir);

        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        var instances = new List<GameObject>();
        GameObject camObj = null, keyObj = null, fillObj = null, rimObj = null;
        RenderTexture rt = null;
        Texture2D tex = null;
        try
        {
            // Spaced along X, facing the camera. 0.95 m apart keeps a 1.7 m character from overlapping its
            // neighbour while still reading as one row.
            const float spacing = 0.95f;
            var width = (prefabs.Length - 1) * spacing;
            for (var i = 0; i < prefabs.Length; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabs[i].Replace(
                    Directory.GetCurrentDirectory(), string.Empty).TrimStart('\\').Replace('\\', '/'));
                if (prefab == null)
                {
                    sb.AppendLine($"  [SKIP] {Path.GetFileName(prefabs[i])}");
                    continue;
                }

                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                go.transform.SetPositionAndRotation(
                    new Vector3(i * spacing - width * 0.5f, 0f, 0f), Quaternion.Euler(0f, 180f, 0f));
                instances.Add(go);

                var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
                sb.AppendLine($"  {go.name,-32} x={go.transform.position.x,6:F2}  " +
                              $"mesh={(smr == null || smr.sharedMesh == null ? "<MISSING>" : smr.sharedMesh.name),-8} " +
                              $"mat={(smr == null || smr.sharedMaterial == null ? "<MISSING>" : smr.sharedMaterial.name)}");
            }

            // Measure what actually got instantiated rather than trusting the intended layout. The first
            // attempt framed from `spacing * count` and produced an empty frame - a skinner mesh's world
            // bounds come from BakeMesh through the bones, not from the transform, so where a character
            // "is" is not where its transform says. This walks the real bounds and frames those.
            var union = new Bounds();
            var first = true;
            var probe = new Mesh();
            foreach (var go in instances)
            {
                foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    r.BakeMesh(probe, true);
                    var v = probe.vertices;
                    for (var i = 0; i < v.Length; i++)
                    {
                        var w = r.transform.TransformPoint(v[i]);
                        if (first) { union = new Bounds(w, Vector3.zero); first = false; }
                        else union.Encapsulate(w);
                    }
                }
            }
            Object.DestroyImmediate(probe);

            if (first)
            {
                sb.AppendLine("[FAIL] nothing rendered - no skinned vertices found in the preview scene");
                Debug.Log(sb.ToString());
                return sb.ToString();
            }

            sb.AppendLine($"union bounds centre={union.center} size={union.size}");

            // Aspect is wide, so the horizontal half-angle is what has to cover the row: with a 30 degree
            // vertical FOV and a 3:1 render, half-width at distance d is d * tan(15) * 3.
            var needHalfWidth = union.extents.x * 1.12f;
            var needHalfHeight = union.extents.y * 1.25f;
            var byWidth = needHalfWidth / (Mathf.Tan(15f * Mathf.Deg2Rad) * 3f);
            var byHeight = needHalfHeight / Mathf.Tan(15f * Mathf.Deg2Rad);
            var distance = Mathf.Max(byWidth, byHeight);

            var cam = new GameObject("cam", typeof(Camera)).GetComponent<Camera>();
            camObj = cam.gameObject;
            cam.fieldOfView = 30f;
            cam.transform.position = new Vector3(union.center.x, union.center.y, union.min.z - distance);
            cam.transform.rotation = Quaternion.identity;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.07f, 0.07f, 0.09f);
            sb.AppendLine($"row half-width={union.extents.x:F2} m, camera distance={distance:F2} m, " +
                          $"camera at {cam.transform.position}");

            keyObj = NewLight("key", new Vector3(46f, -38f, 0f), 1.25f);
            fillObj = NewLight("fill", new Vector3(12f, 160f, 0f), 0.55f);
            rimObj = NewLight("rim", new Vector3(62f, 8f, 0f), 0.9f);

            rt = new RenderTexture(2400, 800, 24);
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture.active = rt;
            tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            var path = Path.Combine(outDir, "zombie-lineup.png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            sb.AppendLine($"WROTE {path}");
        }
        finally
        {
            if (camObj != null && camObj.GetComponent<Camera>() != null)
                camObj.GetComponent<Camera>().targetTexture = null;
            foreach (var go in instances.Where(g => g != null))
                Object.DestroyImmediate(go);
            foreach (var o in new[] { camObj, keyObj, fillObj, rimObj }.Where(o => o != null))
                Object.DestroyImmediate(o);
            if (tex != null) Object.DestroyImmediate(tex);
            if (rt != null) Object.DestroyImmediate(rt);
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
        }

        sb.AppendLine("open scene untouched");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static GameObject NewLight(string name, Vector3 euler, float intensity)
    {
        var go = new GameObject(name, typeof(Light));
        var l = go.GetComponent<Light>();
        l.type = LightType.Directional;
        l.intensity = intensity;
        go.transform.rotation = Quaternion.Euler(euler);
        return go;
    }
}
