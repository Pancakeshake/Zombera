// Photographs a sample of props side by side, and prints what the colour scan concluded about each one.
//
// This exists to CHECK the scan rather than to decorate anything. A colour read through a render target can come
// back wrong in ways that look plausible in a table — a colour-space conversion, a dark atlas border, a texture
// that is not the one the shader shows — and the only way to tell a correct "dark brown" from a wrong one is to
// look at the object next to the number claimed for it.
//
// Texture names are printed too, because a set of props that all share one atlas texture cannot have different
// dominant colours, and that would explain a column of identical hex codes at a glance.
//
// Read-only. Writes artifacts/prop-swatches.png and artifacts/prop-swatches.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class PropColourSwatches
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string OutFile = "artifacts/prop-swatches.txt";

    /// <summary>One of each kind, so a wrong reading is visible rather than averaged away.</summary>
    private static readonly string[] Names =
    {
        "Bed_Large_181x234x104",
        "Bed_Single_121x224x101",
        "Bed_Bunk_125x224x161",
        "Bed_Framed_226x261x233",
        "Bed_Makeshift_284x118x61",
        "Cot_139x75x82",
        "Mattress_Single_118x226x46",
        "AirBed_Single_122x227x37",
        "Armoire_243x89x254",
        "Hutch_135x98x254",
        "Etagere_62x46x117",
        "Drawer01 Variant",
        "Drawer17 Variant",
        "Drawer33 Variant",
    };

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var made = new List<GameObject>(Names.Length);
        var stage = new GameObject("ColourSwatchStage");

        var x = 0f;
        foreach (var name in Names)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{name}.prefab");
            if (prefab == null)
            {
                sb.AppendLine($"!! missing {name}");
                continue;
            }

            var instance = Object.Instantiate(prefab, stage.transform);
            instance.name = name;

            // Laid out on a fixed pitch, standing on the floor, so nothing overlaps and every object is lit the
            // same way. Depth is ignored: this is a line-up, not a room.
            instance.transform.position = new Vector3(x, 0f, 0f);
            x += 3.2f;
            made.Add(instance);

            var box = Bounds(instance);
            sb.AppendLine($"{name,-30} box {box.size.x:F2} x {box.size.z:F2} x {box.size.y:F2}");

            foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
            foreach (var material in renderer.sharedMaterials)
            {
                if (material == null)
                    continue;

                var texture = material.HasProperty("_BaseMap")
                    ? material.GetTexture("_BaseMap")
                    : material.GetTexture("_MainTex");

                var baseColour = material.HasProperty("_BaseColor")
                    ? material.GetColor("_BaseColor")
                    : material.color;

                sb.AppendLine($"    {renderer.name,-24} mat '{material.name}' " +
                              $"shader '{material.shader.name}' " +
                              $"base {Hex(baseColour)} tex '{(texture == null ? "<none>" : texture.name)}'");
            }
        }

        sb.AppendLine();
        sb.AppendLine($"swatches: {made.Count}");

        // ── THE PHOTOGRAPH ────────────────────────────────────────────────────────────────────────────────
        var span = new Bounds(new Vector3((x - 3.2f) * 0.5f, 1.2f, 0f), new Vector3(x + 2f, 2.6f, 3f));

        var key = new GameObject("SwatchKey");
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.2f;
        keyLight.transform.rotation = Quaternion.Euler(55f, 25f, 0f);

        var fill = new GameObject("SwatchFill");
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.6f;
        fillLight.transform.rotation = Quaternion.Euler(30f, 205f, 0f);

        const int size = 1024;
        var cameraObject = new GameObject("SwatchCamera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.45f, 0.45f, 0.5f);
        camera.orthographic = true;
        camera.orthographicSize = Mathf.Max(span.extents.y, span.extents.x / 2f) * 1.15f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 200f;
        camera.transform.position = new Vector3(span.center.x, span.center.y, -12f);
        camera.transform.LookAt(new Vector3(span.center.x, span.center.y, 0f));

        var rt = new RenderTexture(size, size, 24);
        var previous = RenderTexture.active;
        camera.targetTexture = rt;
        camera.Render();

        RenderTexture.active = rt;
        var tex = new Texture2D(size, size, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);
        tex.Apply();
        RenderTexture.active = previous;
        camera.targetTexture = null;

        Directory.CreateDirectory("artifacts");
        File.WriteAllBytes("artifacts/prop-swatches.png", tex.EncodeToPNG());
        sb.AppendLine("render -> artifacts/prop-swatches.png");

        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(cameraObject);
        Object.DestroyImmediate(key);
        Object.DestroyImmediate(fill);
        Object.DestroyImmediate(stage);

        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    private static Bounds Bounds(GameObject go)
    {
        var box = new Bounds();
        var any = false;
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { box = renderer.bounds; any = true; }
            else box.Encapsulate(renderer.bounds);
        }

        return box;
    }

    private static string Hex(Color c) =>
        $"#{(int)(Mathf.Clamp01(c.r) * 255f):X2}{(int)(Mathf.Clamp01(c.g) * 255f):X2}" +
        $"{(int)(Mathf.Clamp01(c.b) * 255f):X2}";
}
