// Photographs ONE prop from the -Z side and from the +Z side, so the model's own front can be identified rather
// than assumed.
//
// THIS IS THE QUESTION THE WHOLE FACING DECISION TURNS ON. The placer reads `frontIsNegativeZ` and, when it is
// false, stands the prop's local -Z edge against the wall and points local +Z into the room — which is correct
// only if the model's FRONT is local +Z. These props are all authored with the flag false, and the kitchen pack
// turned out to be authored the other way round, so "which face has the doors on it" decides whether every
// wardrobe in the game is standing with its back to the room.
//
// Read-only. Writes artifacts/prop-facing-{name}-{view}.png.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class PropFacingChart
{
    private const string BedroomFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";

    private static readonly string[] Names =
    {
        "Armoire_257x89x254_White",
        "Chest_034x042x052_Black",
        "Bed_Large_191x227x108_Blue",
    };

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        foreach (var name in Names)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{BedroomFolder}/{name}.prefab");
            if (prefab == null)
            {
                sb.AppendLine($"!! missing {name}");
                continue;
            }

            var instance = Object.Instantiate(prefab);
            instance.name = name;
            instance.transform.position = Vector3.zero;

            var box = Bounds(instance);
            sb.AppendLine($"{name}: local box min ({box.min.x:F2},{box.min.y:F2},{box.min.z:F2}) " +
                          $"max ({box.max.x:F2},{box.max.y:F2},{box.max.z:F2})");

            // THE TALL END OF A BED IS ITS HEADBOARD, so the height profile along local Z says which way it points
            // without any judgement about what a furniture front looks like.
            sb.AppendLine($"    height profile along local Z: {Profile(instance, box)}");

            var centre = new Vector3(box.center.x, box.center.y, 0f);
            var reach = Mathf.Max(box.size.x, box.size.y) * 1.1f + 1.5f;

            Shoot(instance, centre + new Vector3(0f, 0f, -reach), centre, $"{name}-fromMinusZ", sb);
            Shoot(instance, centre + new Vector3(0f, 0f, reach), centre, $"{name}-fromPlusZ", sb);

            Object.DestroyImmediate(instance);
        }

        return sb.ToString();
    }

    /// <summary>Mean height of the geometry in each quarter of the local Z extent.</summary>
    private static string Profile(GameObject instance, Bounds box)
    {
        var quarters = new float[4];
        var counts = new int[4];
        var span = Mathf.Max(0.0001f, box.size.z);

        foreach (var filter in instance.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            var toInstance = instance.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            foreach (var vertex in mesh.vertices)
            {
                var local = toInstance.MultiplyPoint3x4(vertex);
                var q = Mathf.Clamp((int)((local.z - box.min.z) / span * 4f), 0, 3);
                quarters[q] += local.y;
                counts[q]++;
            }
        }

        var parts = new List<string>(4);
        for (var i = 0; i < 4; i++)
            parts.Add(counts[i] == 0 ? "?" : $"{quarters[i] / counts[i]:F2}");

        return string.Join(" | ", parts);
    }

    private static void Shoot(GameObject instance, Vector3 eye, Vector3 target, string label, StringBuilder sb)
    {
        var key = new GameObject("FacingKey");
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.1f;
        keyLight.transform.rotation = Quaternion.Euler(50f, 20f, 0f);

        var cameraObject = new GameObject("FacingCamera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.16f, 0.16f, 0.18f);
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 100f;
        camera.orthographic = true;
        camera.orthographicSize = 2.0f;
        camera.transform.position = eye;
        camera.transform.LookAt(target);

        const int size = 768;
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
        var path = $"artifacts/prop-facing-{label}.png";
        File.WriteAllBytes(path, tex.EncodeToPNG());
        sb.AppendLine($"    view {label} -> {path}");

        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(cameraObject);
        Object.DestroyImmediate(key);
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
