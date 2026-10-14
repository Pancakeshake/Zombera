// Photographs the LivingRoom props that a SOCKET has to be authored onto, from -Z and from +Z.
//
// WHY THIS EXISTS RATHER THAN A MEASUREMENT. Which face of a prop is its front is the one field in the room
// palette that arithmetic cannot settle: the placer reads `frontIsNegativeZ` and that flag both turns the prop
// through 180 degrees AND swaps which depth extreme is treated as the wall side, so a wrong value is invisible to
// every clearance check in the system and only shows up in the scene. This session's precedents — the toilets, the
// towel racks, the showers — all cost multiple rounds to a guess and one render to settle.
//
// A CUSHION IS THE SAME QUESTION IN A HARDER FORM. "Add a socket to the backside of cushions" needs to know which
// of its two flat faces IS the back, and both faces are flat, so no profile can tell them apart.
//
// Read-only. Writes artifacts/lr-face-{name}-{view}.png.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class LivingRoomFaceChart
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

    private static readonly string[] Names =
    {
        "SM_Television 1.fbx",
        "Sofa01 Variant",
        "Sofa29 Variant",
        "Sofa38 Variant",
        "Sofa45 Variant",
        "Cushion01 Variant",
        "Cushion02 Variant",
        "Cushion37 Variant",
        "Cushion41 Variant",
        "Table38 Variant",
        "Table39 Variant",
        "Table40 Variant",
    };

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        Directory.CreateDirectory("artifacts");

        foreach (var name in Names)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{name}.prefab")
                         ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{name}");
            if (prefab == null)
            {
                sb.AppendLine($"!! missing {name}");
                continue;
            }

            var instance = Object.Instantiate(prefab);

            // OFF THE SCENE, AND OFF THE GROUND. The first run of this put the prop at the world origin, which
            // in the working scene is INSIDE a generated house: both photographs came back as a close-up of a
            // wall and a floor with no prop in them at all, because the camera was inside the building. A studio
            // 2 km up has no scenery in the frustum and nothing to occlude the key light.
            instance.transform.SetPositionAndRotation(Studio, Quaternion.identity);

            try
            {
                var box = Bounds(instance);
                var label = name.Replace(" Variant", string.Empty).Replace(".fbx", string.Empty).Replace(' ', '_');
                sb.AppendLine($"{label}: box min({box.min.x:F3},{box.min.y:F3},{box.min.z:F3}) " +
                              $"max({box.max.x:F3},{box.max.y:F3},{box.max.z:F3})");

                var centre = box.center;
                var reach = Mathf.Max(box.size.x, box.size.y, box.size.z) * 1.15f + 1.2f;
                var half = Mathf.Max(box.size.x, box.size.y) * 0.5f + 0.15f;
                var sideHalf = Mathf.Max(box.size.z, box.size.y) * 0.5f + 0.15f;

                Shoot(centre + new Vector3(0f, 0f, -reach), centre, half, $"{label}-fromMinusZ");
                Shoot(centre + new Vector3(0f, 0f, reach), centre, half, $"{label}-fromPlusZ");

                // THE SIDE VIEW IS WHAT SETTLES A SOFA, BUT ONLY IF THE READER KNOWS WHICH WAY ROUND IT IS.
                // Reading the silhouette alone is exactly the kind of inference that has cost this project
                // several rounds, so the view carries its own LABEL: a RED cube placed just beyond local -Z and a
                // GREEN one just beyond local +Z. Whichever end of the picture the green cube is at IS +Z, and
                // then "the tall thin thing is at the green end" is a fact rather than a convention.
                Mark(Studio + new Vector3(0f, 0.06f, box.min.z - 0.16f), Color.red);
                Mark(Studio + new Vector3(0f, 0.06f, box.max.z + 0.16f), Color.green);
                Shoot(centre + new Vector3(-reach, 0f, 0f), centre, sideHalf, $"{label}-fromMinusX");

                // AND A MARKED PLAN. The two end-on views are genuinely ambiguous on a sofa whose back panel and
                // seat apron are both large flat surfaces, and reading them the wrong way round is the exact
                // mistake this whole exercise exists to avoid. From directly above there is nothing to misread:
                // the arms are the two side strips, the backrest is the strip at one END, and the red and green
                // cubes name which end that is. Screen-up is +Z, so GREEN IS AT THE TOP.
                Shoot(centre + new Vector3(0f, reach, 0f), centre, half, $"{label}-fromTop",
                    Quaternion.Euler(90f, 0f, 0f));
            }
            finally
            {
                Object.DestroyImmediate(instance);
                foreach (var mark in Marks) Object.DestroyImmediate(mark);
                Marks.Clear();
            }
        }

        return sb.ToString();
    }

    /// <summary>Where the studio sits: high enough that no scene geometry shares the frustum.</summary>
    private static readonly Vector3 Studio = new(0f, 2000f, 0f);

    /// <summary>A small unlit cube used to label an axis end in a photograph.</summary>
    private static void Mark(Vector3 position, Color colour)
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = colour == Color.red ? "MarkMinusZ" : "MarkPlusZ";
        cube.transform.position = position;
        cube.transform.localScale = new Vector3(0.10f, 0.10f, 0.10f);

        var shader = Shader.Find("Universal Render Pipeline/Unlit")
                     ?? Shader.Find("Unlit/Color")
                     ?? Shader.Find("Standard");

        var material = new Material(shader);
        material.color = colour;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
        cube.GetComponent<Renderer>().sharedMaterial = material;

        Marks.Add(cube);
    }

    /// <summary>Markers created for the current prop, destroyed with it.</summary>
    private static readonly List<GameObject> Marks = new();

    private static void Shoot(Vector3 eye, Vector3 target, float halfSize, string label,
        Quaternion? rotation = null)
    {
        var key = new GameObject("FaceKey");
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.15f;
        keyLight.transform.rotation = Quaternion.Euler(50f, 20f, 0f);

        var fill = new GameObject("FaceFill");
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.45f;
        fillLight.transform.rotation = Quaternion.Euler(20f, 200f, 0f);

        var cameraObject = new GameObject("FaceCamera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.16f, 0.16f, 0.18f);
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 100f;
        camera.orthographic = true;
        camera.orthographicSize = halfSize;
        camera.transform.position = eye;
        camera.transform.rotation = rotation ?? Quaternion.LookRotation(target - eye, Vector3.up);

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

        var path = $"artifacts/lr-face-{label}.png";
        File.WriteAllBytes(path, tex.EncodeToPNG());

        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(cameraObject);
        Object.DestroyImmediate(key);
        Object.DestroyImmediate(fill);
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
