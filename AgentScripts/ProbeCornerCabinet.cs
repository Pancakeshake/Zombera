// Measures the corner base unit and photographs it, because an L-turn needs sockets on two ADJACENT faces
// rather than the two opposite ones a straight cabinet uses — and which two depends on where its doors and its
// wall sides actually are, which the bounds alone do not say.
//
// Read-only. Writes artifacts/corner-probe.txt plus corner-*.png.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ProbeCornerCabinet
{
    private const string Prefab = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_ACorner01 Variant.prefab";
    private const string OutFile = "artifacts/corner-probe.txt";

    /// <summary>Parts that exist only on a front face, most specific first.</summary>
    private static readonly string[] FrontMarkers =
        { "Drawer", "Seat", "Cover", "Lid", "Handle", "Knob", "Door" };

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        if (prefab == null) return "!! missing " + Prefab;

        var root = prefab.transform;
        if (!TryBounds(root, out var min, out var max)) return "!! no renderers";

        sb.AppendLine($"=== {prefab.name}");
        sb.AppendLine($"  rootLocal min={V(min)} max={V(max)} size={V(max - min)}");

        sb.AppendLine("  renderers:");
        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (!TryBounds(renderer, root, out var rMin, out var rMax)) continue;
            sb.AppendLine($"    {renderer.name,-28} X=[{rMin.x,7:F4},{rMax.x,7:F4}] " +
                          $"Z=[{rMin.z,7:F4},{rMax.z,7:F4}] Y=[{rMin.y,7:F4},{rMax.y,7:F4}]");
        }

        // Which of the four side faces does a front-side part touch?
        sb.AppendLine("  face occupancy (a part touching one extreme and not the opposite):");
        ReportFace(sb, prefab, root, min, max, "X-", new Vector3(-1f, 0f, 0f));
        ReportFace(sb, prefab, root, min, max, "X+", new Vector3(1f, 0f, 0f));
        ReportFace(sb, prefab, root, min, max, "Z-", new Vector3(0f, 0f, -1f));
        ReportFace(sb, prefab, root, min, max, "Z+", new Vector3(0f, 0f, 1f));

        RenderViews(sb);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>Reports which front-side parts reach the given face's plane.</summary>
    private static void ReportFace(StringBuilder sb, GameObject prefab, Transform root, Vector3 min, Vector3 max,
        string label, Vector3 axis)
    {
        var target = Vector3.Dot(axis, axis) > 0f
            ? Vector3.Dot(axis, max) // signed extreme along the axis
            : 0f;

        var hits = new List<string>(4);
        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (!IsFrontPart(renderer.name)) continue;
            if (!TryBounds(renderer, root, out var rMin, out var rMax)) continue;

            // Distance from this part to the face plane, measured along the axis.
            var partNear = Vector3.Dot(axis, rMin);
            var partFar = Vector3.Dot(axis, rMax);
            var faceLow = Vector3.Dot(axis, min);
            var faceHigh = Vector3.Dot(axis, max);

            var touchesLow = Mathf.Abs(partNear - faceLow) < 0.005f;
            var touchesHigh = Mathf.Abs(partFar - faceHigh) < 0.005f;
            if (touchesLow == touchesHigh) continue;

            hits.Add($"{renderer.name}({(touchesLow ? "low" : "high")})");
        }

        sb.AppendLine($"    {label}: {(hits.Count == 0 ? "(no front part reaches it)" : string.Join(", ", hits))}  " +
                      $"[plane {target:F4}]");
    }

    private static bool IsFrontPart(string name)
    {
        foreach (var token in FrontMarkers)
            if (name.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

        return false;
    }

    private static void RenderViews(StringBuilder sb)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        var scene = EditorSceneManager.NewPreviewScene();

        try
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);

            var key = new GameObject("Key").AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.25f;
            key.transform.rotation = Quaternion.Euler(42f, 34f, 0f);
            SceneManager.MoveGameObjectToScene(key.gameObject, scene);

            var fill = new GameObject("Fill").AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.transform.rotation = Quaternion.Euler(24f, 205f, 0f);
            SceneManager.MoveGameObjectToScene(fill.gameObject, scene);

            var centre = instance.transform.position + new Vector3(-0.39f, 0.46f, 0.39f);
            var outDir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts");

            Render(outDir, "corner-3q-frontleft.png", centre + new Vector3(-1.9f, 1.35f, -2.2f), centre, scene);
            Render(outDir, "corner-3q-frontright.png", centre + new Vector3(1.9f, 1.35f, -2.2f), centre, scene);
            Render(outDir, "corner-top.png", centre + new Vector3(0.02f, 2.6f, -0.02f), centre, scene);

            sb.AppendLine("  wrote corner-3q-frontleft.png, corner-3q-frontright.png, corner-top.png");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    private static void Render(string outDir, string fileName, Vector3 position, Vector3 lookAt, Scene scene)
    {
        const int width = 900;
        const int height = 700;

        var cameraObject = new GameObject("CaptureCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);

        var camera = cameraObject.AddComponent<Camera>();
        var direction = lookAt - position;
        camera.transform.SetPositionAndRotation(position,
            Quaternion.LookRotation(direction, Mathf.Abs(Vector3.Dot(direction.normalized, Vector3.up)) > 0.999f
                ? Vector3.forward
                : Vector3.up));
        camera.fieldOfView = 40f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 100f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.13f, 0.14f, 0.17f);
        camera.enabled = false;
        camera.scene = scene;

        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        target.Create();
        camera.targetTexture = target;
        camera.Render();

        RenderTexture.active = target;
        var image = new Texture2D(width, height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        image.Apply();
        RenderTexture.active = null;

        File.WriteAllBytes(Path.Combine(outDir, fileName), image.EncodeToPNG());

        camera.targetTexture = null;
        target.Release();
        Object.DestroyImmediate(target);
        Object.DestroyImmediate(image);
        Object.DestroyImmediate(cameraObject);
    }

    private static bool TryBounds(Transform root, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return false;

        var toRoot = root.worldToLocalMatrix;
        foreach (var renderer in renderers)
        {
            var local = renderer.localBounds;
            var matrix = toRoot * renderer.transform.localToWorldMatrix;

            for (var corner = 0; corner < 8; corner++)
            {
                var p = new Vector3(
                    (corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y,
                    (corner & 4) == 0 ? local.min.z : local.max.z);

                var q = matrix.MultiplyPoint3x4(p);
                min = Vector3.Min(min, q);
                max = Vector3.Max(max, q);
            }
        }

        return true;
    }

    private static bool TryBounds(Renderer renderer, Transform root, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var local = renderer.localBounds;
        var matrix = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;

        for (var corner = 0; corner < 8; corner++)
        {
            var p = new Vector3(
                (corner & 1) == 0 ? local.min.x : local.max.x,
                (corner & 2) == 0 ? local.min.y : local.max.y,
                (corner & 4) == 0 ? local.min.z : local.max.z);

            var q = matrix.MultiplyPoint3x4(p);
            min = Vector3.Min(min, q);
            max = Vector3.Max(max, q);
        }

        return true;
    }

    private static string V(Vector3 v) => $"({v.x:F4}, {v.y:F4}, {v.z:F4})";
}
