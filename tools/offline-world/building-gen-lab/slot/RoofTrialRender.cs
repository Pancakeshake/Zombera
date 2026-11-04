#if UNITY_EDITOR
// RoofTrialRender.cs - render half of the building-gen-lab roof slot: measure each scratch prefab's roof and
// take two PreviewRenderUtility shots. The prefab is instantiated INSIDE the preview scene, so the open scene
// is never touched. Reads houses.txt written by RoofTrialSlot.Generate and writes render.txt plus
// renders/<label>_a45.png and _a225.png. One run_script call = one entry point; all temporaries are destroyed
// before it returns. This file is its own run_script unit and compiles without RoofTrialSlot.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
public static class RoofTrialRender
{
    private const string Scratch = "Assets/ZZ_RoofTrialScratch";
    private const string OutDir = "A:/Zombera/artifacts/building-gen-lab/roof-slot";
    private const int Width = 1280, Height = 720;
    public static string Render()
    {
        try
        {
            var rows = ReadRows();
            if (rows == null) return Write("render", "ERROR houses.txt missing");
            var lines = new List<string>();
            var rendered = 0;
            foreach (var row in rows)
            {
                var text = RenderOne(row, out var shot);
                if (text == null) continue;
                if (shot) rendered++;
                lines.Add(text);
            }
            var summary = "rendered=" + rendered + " measured=" + lines.Count + " -> render.txt + renders/";
            lines.Insert(0, summary);
            Directory.CreateDirectory(Path.Combine(OutDir, "renders"));
            File.WriteAllLines(Path.Combine(OutDir, "render.txt"), lines);
            return summary;
        }
        catch (Exception e) { return Fail("render", e); }
    }
    private static List<string> ReadRows()
    {
        var path = Path.Combine(OutDir, "houses.txt");
        return File.Exists(path) ? new List<string>(File.ReadAllLines(path)) : null;
    }
    private static string RenderOne(string line, out bool rendered)
    {
        rendered = false;
        var parts = line.Split('|');
        if (parts.Length != 6) return null;
        if (!parts[1].StartsWith(Scratch + "/", StringComparison.Ordinal)) return null;
        if (!int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var floors)) return null;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(parts[1]);
        if (prefab == null) return parts[0] + " ERROR prefab-missing";
        var preview = new PreviewRenderUtility();
        GameObject instance = null;
        try
        {
            instance = preview.InstantiatePrefabInScene(prefab);
            if (instance == null) return parts[0] + " ERROR preview-instance";
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var text = Measure(instance.transform.Find("Roof"), parts[0], parts[2], floors);
            if (!TryHouseBounds(instance, out var bounds)) return text + " renders=none";
            SetupPreview(preview);
            RenderPair(preview, bounds, parts[0]);
            rendered = true;
            return text;
        }
        finally
        {
            preview.Cleanup();
            if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
        }
    }
    private static string Measure(Transform roof, string label, string config, int floors)
    {
        var head = label + " " + config;
        if (roof == null) return head + " noRoof";
        var renderers = roof.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return head + " noRenderers";
        var maxY = float.MinValue;
        foreach (var renderer in renderers)
            if (renderer != null) maxY = Mathf.Max(maxY, renderer.bounds.max.y);
        var wallTop = 0.1f + floors * 3f;
        var rise = (maxY - wallTop).ToString("F2", CultureInfo.InvariantCulture);
        return head + " rise=" + rise
               + " roofChildren=" + roof.childCount.ToString(CultureInfo.InvariantCulture)
               + " names=" + RoofChildNames(roof);
    }
    private static string RoofChildNames(Transform roof)
    {
        var names = new List<string>();
        for (var i = 0; i < roof.childCount && names.Count < 8; i++)
        {
            var name = StripIndex(roof.GetChild(i).name);
            if (!names.Contains(name)) names.Add(name);
        }
        return names.Count == 0 ? "none" : string.Join(",", names);
    }
    private static string StripIndex(string name)
    {
        var withoutClone = System.Text.RegularExpressions.Regex.Replace(name, @"\s*\(\d+\)$", string.Empty);
        return System.Text.RegularExpressions.Regex.Replace(withoutClone, @"[_\s\-]*\d+$", string.Empty);
    }
    private static bool TryHouseBounds(GameObject instance, out Bounds bounds)
    {
        bounds = default;
        var found = false;
        foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            if (!found) { bounds = renderer.bounds; found = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        return found;
    }
    private static void RenderPair(PreviewRenderUtility preview, Bounds bounds, string label)
    {
        Directory.CreateDirectory(Path.Combine(OutDir, "renders"));
        Shoot(preview, bounds, 45f, Path.Combine(OutDir, "renders", label + "_a45.png"));
        Shoot(preview, bounds, 225f, Path.Combine(OutDir, "renders", label + "_a225.png"));
    }
    private static void SetupPreview(PreviewRenderUtility preview)
    {
        preview.camera.clearFlags = CameraClearFlags.SolidColor;
        preview.camera.backgroundColor = new Color(0.82f, 0.82f, 0.82f, 1f);
        preview.camera.fieldOfView = 30f;
        preview.camera.nearClipPlane = 0.05f;
        preview.camera.farClipPlane = 500f;
        preview.ambientColor = new Color(0.55f, 0.55f, 0.55f, 1f);
        if (preview.lights.Length > 0)
        {
            preview.lights[0].intensity = 1.3f;
            preview.lights[0].color = Color.white;
            preview.lights[0].transform.rotation = Quaternion.Euler(45f, -35f, 0f);
        }
        if (preview.lights.Length > 1)
        {
            preview.lights[1].intensity = 0.7f;
            preview.lights[1].color = Color.white;
            preview.lights[1].transform.rotation = Quaternion.Euler(20f, 140f, 0f);
        }
    }
    private static void Shoot(PreviewRenderUtility preview, Bounds bounds, float azimuth, string path)
    {
        Frame(preview.camera, bounds, azimuth);
        preview.BeginPreview(new Rect(0, 0, Width, Height), GUIStyle.none);
        preview.Render(true);
        var rendered = preview.EndPreview() as RenderTexture;
        if (rendered == null) throw new InvalidOperationException("EndPreview returned no RenderTexture");
        var image = new Texture2D(rendered.width, rendered.height, TextureFormat.RGB24, false);
        var previous = RenderTexture.active;
        try
        {
            RenderTexture.active = rendered;
            image.ReadPixels(new Rect(0, 0, rendered.width, rendered.height), 0, 0);
            image.Apply();
            File.WriteAllBytes(path, image.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = previous;
            UnityEngine.Object.DestroyImmediate(image);
        }
    }
    private static void Frame(Camera camera, Bounds bounds, float azimuth)
    {
        var radius = Mathf.Max(0.5f, bounds.extents.magnitude);
        var halfFov = camera.fieldOfView * 0.5f * Mathf.Deg2Rad;
        var distance = radius / Mathf.Sin(halfFov) * 1.1f;
        var elevation = 30f * Mathf.Deg2Rad;
        var bearing = azimuth * Mathf.Deg2Rad;
        var direction = new Vector3(
            Mathf.Cos(elevation) * Mathf.Sin(bearing),
            Mathf.Sin(elevation),
            Mathf.Cos(elevation) * Mathf.Cos(bearing));
        camera.transform.position = bounds.center + direction * distance;
        camera.transform.LookAt(bounds.center, Vector3.up);
        camera.nearClipPlane = Mathf.Max(0.05f, distance - radius * 3f);
        camera.farClipPlane = distance + radius * 3f;
    }
    private static string Write(string entry, string text)
    {
        Directory.CreateDirectory(OutDir);
        File.WriteAllText(Path.Combine(OutDir, entry + ".txt"), text + "\n", new System.Text.UTF8Encoding(false));
        return text;
    }
    private static string Fail(string entry, Exception e)
    {
        var message = "ERROR " + e.GetType().Name + ": "
                      + (e.Message ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');
        try { Write(entry, message); }
        catch (Exception) { }
        return message;
    }
}
#endif
