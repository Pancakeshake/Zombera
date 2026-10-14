// Identifies what each prop actually IS: its child hierarchy, and a 3/4 photograph at a sensible distance.
//
// The front-on views were taken too close to read: one showed a brick wall with a window, the other a wood panel,
// which is what a wardrobe door at 40 cm looks like as easily as it is a window section. This stands back far
// enough to see the whole object and names every part inside it.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class PropIdentity
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";

    private static readonly string[] Names =
    {
        "Armoire_257x89x254_White",
        "Wardrobe_175x89x254_Cream",
        "Linen_109x89x254_Cream",
        "Etagere_62x46x117_Cream",
        "Tallboy_036x031x088_White",
        "Bed_Large_191x227x108_Blue",
        "Chest_034x042x052_Black",
    };

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var made = new List<GameObject>(Names.Length);
        var stage = new GameObject("IdentityStage");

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
            instance.transform.position = new Vector3(x, 0f, 0f);
            made.Add(instance);

            // EVERY PART INSIDE IT, which is what says whether a "wardrobe" is a carcass and two doors or a wall
            // with a window cut in it.
            var parts = new List<string>(16);
            foreach (var child in instance.GetComponentsInChildren<Transform>(true))
                if (child != instance.transform)
                    parts.Add(child.name);

            var box = Bounds(instance);
            sb.AppendLine($"{name}");
            sb.AppendLine($"    box {box.size.x:F2} x {box.size.z:F2} x {box.size.y:F2}   " +
                          $"parts({parts.Count}): {string.Join(", ", parts)}");

            // The child that reaches highest, which is the headboard on a bed and the cornice on a wardrobe.
            var tallest = "";
            var highest = float.MinValue;
            foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
                if (renderer.bounds.max.y > highest)
                {
                    highest = renderer.bounds.max.y;
                    tallest = renderer.name;
                }

            sb.AppendLine($"    tallest part: '{tallest}' at y {highest:F2} " +
                          $"(local z {instance.transform.InverseTransformPoint(new Vector3(0f, highest, 0f)).z:F2} " +
                          $"unused)");

            x += 4.5f;
        }

        // ── ONE PHOTOGRAPH OF THE WHOLE LINE-UP, from a 3/4 angle and far enough back to read ─────────────
        var span = new Bounds(new Vector3((x - 4.5f) * 0.5f, 1.2f, 0f), new Vector3(x + 2f, 3f, 4f));

        var key = new GameObject("IdentityKey");
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.1f;
        keyLight.transform.rotation = Quaternion.Euler(48f, 30f, 0f);

        var fill = new GameObject("IdentityFill");
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.65f;
        fillLight.transform.rotation = Quaternion.Euler(28f, 210f, 0f);

        // FROM THE -Z SIDE, so a prop whose local +Z is its front is seen from BEHIND and a prop whose local -Z is
        // its front is seen from the front. Both look like a wardrobe; only one shows its doors.
        var cameraObject = new GameObject("IdentityCamera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.15f, 0.15f, 0.17f);
        camera.orthographic = true;
        camera.orthographicSize = Mathf.Max(span.extents.y, span.extents.x / 2f) * 1.1f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 200f;
        camera.transform.position = new Vector3(span.center.x, span.center.y, -16f);
        camera.transform.LookAt(new Vector3(span.center.x, span.center.y, 0f));

        const int size = 1400;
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
        File.WriteAllBytes("artifacts/prop-identity-minusZ.png", tex.EncodeToPNG());
        sb.AppendLine();
        sb.AppendLine("view from -Z -> artifacts/prop-identity-minusZ.png");

        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(cameraObject);
        Object.DestroyImmediate(key);
        Object.DestroyImmediate(fill);
        Object.DestroyImmediate(stage);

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
}
