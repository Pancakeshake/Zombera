// Photographs the sockets the living-room authoring pass just wrote, on the pieces they were written onto.
//
// A NUMBER IN A REPORT CANNOT SHOW PLACEMENT. The seat plan for a sofa is four floats and a count; whether they
// landed on the SEAT, at the FOOT OF THE BACKREST, and one per cushion, is a question only a picture answers —
// and the last three rounds of facing work in this project each cost a round precisely because a plausible-looking
// set of numbers was taken for a correct one.
//
// Read-only. Writes artifacts/lr-socket-{label}-{view}.png.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

public static class VerifyLivingRoomSockets
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";
    private static readonly Vector3 Studio = new(0f, 2000f, 0f);
    private static readonly List<GameObject> Temp = new();

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        Directory.CreateDirectory("artifacts");

        ShootProp("Sofa01 Variant", sb);
        ShootProp("Sofa29 Variant", sb);
        ShootProp("Chair11 Variant", sb);
        ShootDressedTable(sb);

        return sb.ToString();
    }

    /// <summary>A seat: its own ±Z marks, plus a bright cube on every socket it carries.</summary>
    private static void ShootProp(string name, StringBuilder sb)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{name}.prefab");
        if (prefab == null)
        {
            sb.AppendLine($"!! missing {name}");
            return;
        }

        var instance = Object.Instantiate(prefab);
        instance.transform.SetPositionAndRotation(Studio, Quaternion.identity);

        try
        {
            var box = Bounds(instance);
            var seats = new List<Transform>();
            PropSnapSockets.FindSocketsByPrefix(instance.transform, PropSnapSockets.SocketSeat, seats);

            sb.Append($"{name}: {seats.Count} seat socket(s)");
            foreach (var seat in seats)
            {
                var local = instance.transform.InverseTransformPoint(seat.position);
                sb.Append($"  [{local.x:F3},{local.y:F3},{local.z:F3}]");

                Mark(seat.position, Color.cyan, 0.05f);
            }

            sb.AppendLine();

            var label = name.Replace(" Variant", string.Empty);
            Mark(Studio + new Vector3(0f, 0.05f, box.min.z - 0.18f), Color.red, 0.09f);
            Mark(Studio + new Vector3(0f, 0.05f, box.max.z + 0.18f), Color.green, 0.09f);

            var reach = Mathf.Max(box.size.x, box.size.y, box.size.z) * 1.2f + 1.2f;
            var centre = box.center;

            Shoot(centre + new Vector3(-reach, 0f, 0f), centre,
                Mathf.Max(box.size.z, box.size.y) * 0.5f + 0.25f, $"{label}-side");
            Shoot(centre + new Vector3(0f, reach, 0f), centre,
                Mathf.Max(box.size.x, box.size.z) * 0.5f + 0.25f, $"{label}-top", Quaternion.Euler(90f, 0f, 0f));
        }
        finally
        {
            Cleanup(instance);
        }
    }

    /// <summary>A table with the television mated onto its top socket, by the same maths the placer will use.</summary>
    private static void ShootDressedTable(StringBuilder sb)
    {
        var tablePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/Table38 Variant.prefab");
        var tvPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom/TV_159x033x086_Grey.prefab");

        if (tablePrefab == null || tvPrefab == null)
        {
            sb.AppendLine("!! table or television missing");
            return;
        }

        var table = Object.Instantiate(tablePrefab);
        table.transform.SetPositionAndRotation(Studio, Quaternion.identity);

        var tv = Object.Instantiate(tvPrefab);
        Temp.Add(tv);

        try
        {
            var top = PropSnapSockets.FindSocket(table.transform, PropSnapSockets.SocketTop);
            var foot = PropSnapSockets.FindSocket(tv.transform, PropSnapSockets.SocketBase);

            if (top == null || foot == null)
            {
                sb.AppendLine($"!! table top socket {(top == null ? "MISSING" : "ok")}, " +
                              $"television foot socket {(foot == null ? "MISSING" : "ok")}");
                return;
            }

            var offset = tv.transform.InverseTransformPoint(foot.position);
            PropSnapSockets.TryMate(offset, Quaternion.Inverse(tv.transform.rotation) * foot.rotation,
                top.position, top.rotation, out var position, out var rotation);
            tv.transform.SetPositionAndRotation(position, rotation);

            var tvBox = Bounds(tv);
            var tableBox = Bounds(table);

            sb.AppendLine($"Table38 + television: table top y={top.position.y:F4}, " +
                          $"TV foot lands at y={foot.position.y:F4}");
            sb.AppendLine($"  television footprint X=[{tvBox.min.x - Studio.x:F3},{tvBox.max.x - Studio.x:F3}] " +
                          $"Z=[{tvBox.min.z - Studio.z:F3},{tvBox.max.z - Studio.z:F3}]");
            sb.AppendLine($"  table top face   X=[{tableBox.min.x - Studio.x:F3},{tableBox.max.x - Studio.x:F3}] " +
                          $"Z=[{tableBox.min.z - Studio.z:F3},{tableBox.max.z - Studio.z:F3}]");
            sb.AppendLine($"  television bottom {tvBox.min.y - Studio.y:F4} against table top " +
                          $"{tableBox.max.y - Studio.y:F4} (0 is seated)");

            // The whole assembly, table and television, centred on the TABLE's own box — the television is taller
            // than the table and would otherwise be framed from the middle of the screen upward.
            var centre = new Vector3(Studio.x, (tvBox.min.y + tvBox.max.y) * 0.5f, Studio.z);
            var reach = Mathf.Max(tvBox.size.x, tvBox.size.y) * 1.1f + 1.4f;
            Shoot(centre + new Vector3(0f, 0f, -reach), centre, tvBox.size.y * 0.75f + 0.35f, "TableTV-front");
            Shoot(centre + new Vector3(-reach, 0f, 0f), centre, tvBox.size.y * 0.75f + 0.35f, "TableTV-side");
        }
        finally
        {
            Cleanup(table);
        }
    }

    private static void Mark(Vector3 position, Color colour, float size)
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.transform.position = position;
        cube.transform.localScale = Vector3.one * size;

        var shader = Shader.Find("Universal Render Pipeline/Unlit")
                     ?? Shader.Find("Unlit/Color")
                     ?? Shader.Find("Standard");

        var material = new Material(shader);
        material.color = colour;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
        cube.GetComponent<Renderer>().sharedMaterial = material;

        Temp.Add(cube);
    }

    private static void Shoot(Vector3 eye, Vector3 target, float halfSize, string label,
        Quaternion? rotation = null)
    {
        var key = new GameObject("Key");
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.1f;
        keyLight.transform.rotation = Quaternion.Euler(50f, 20f, 0f);

        var fill = new GameObject("Fill");
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.5f;
        fillLight.transform.rotation = Quaternion.Euler(15f, 200f, 0f);

        var cameraObject = new GameObject("Camera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.14f, 0.15f, 0.18f);
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 100f;
        camera.orthographic = true;
        camera.orthographicSize = halfSize;
        camera.transform.position = eye;
        camera.transform.rotation = rotation ?? Quaternion.LookRotation(target - eye, Vector3.up);

        const int size = 900;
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

        File.WriteAllBytes($"artifacts/lr-socket-{label}.png", tex.EncodeToPNG());

        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(cameraObject);
        Object.DestroyImmediate(key);
        Object.DestroyImmediate(fill);
    }

    private static void Cleanup(GameObject instance)
    {
        Object.DestroyImmediate(instance);
        foreach (var go in Temp) if (go != null) Object.DestroyImmediate(go);
        Temp.Clear();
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
