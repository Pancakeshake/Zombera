// Determines WHICH FACE of the kitchen cabinet is the front, because the sockets were placed on the assumption
// that +Z is the door side and that assumption was never actually verified - it came from a doc comment.
//
// Three independent reads:
//   1. Every renderer's bounds in ROOT-LOCAL space, with its material and mesh name, so a countertop or a
//      handle set can be told apart from a carcass.
//   2. Renders of the cabinet from BOTH +Z and -Z, which is the thing eyes are good at and numbers are not.
//   3. The same renders with temporary coloured markers dropped on the sockets, so where the convention PUT
//      them can be compared against where the doors actually are.
// Read-only: builds in a preview scene and saves only PNGs.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class CabinetFacingProbe
{
    private const string A01 = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetA01 Variant.prefab";
    private const string A02 = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetA02 Variant.prefab";

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var prefabs = new[] { A01, A02 };

        foreach (var path in prefabs)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            sb.Append("=== ").AppendLine(path);
            if (prefab == null)
            {
                sb.AppendLine("  !! not found");
                continue;
            }

            DescribeRenderers(sb, prefab.transform);

            foreach (var name in new[] { PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight })
            {
                var socket = prefab.transform.Find(name);
                sb.AppendLine(socket == null
                    ? $"  {name}: MISSING"
                    : $"  {name}: local={F(socket.localPosition)} forward={F(socket.forward)}");
            }

            sb.AppendLine();
        }

        var outDir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts");
        Directory.CreateDirectory(outDir);
        RenderBothSides(outDir, sb);

        sb.AppendLine("wrote cabinet-frontz*.png / cabinet-backz*.png to " + outDir);
        File.WriteAllText(Path.Combine(outDir, "cabinet-facing.txt"), sb.ToString());
        return sb.ToString();
    }

    private static void DescribeRenderers(StringBuilder sb, Transform root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        sb.AppendLine($"  renderers={renderers.Length}");

        foreach (var renderer in renderers)
        {
            if (!TryBoundsInRoot(renderer, root, out var min, out var max)) continue;

            var materials = new List<string>(4);
            foreach (var material in renderer.sharedMaterials)
                materials.Add(material == null ? "<null>" : material.name);

            var mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
            var meshName = mesh == null ? "<no mesh>" : mesh.name;
            var verts = mesh == null ? 0 : mesh.vertexCount;

            sb.AppendLine($"    {renderer.name}  mesh='{meshName}' verts={verts}");
            sb.AppendLine($"      materials: {string.Join(", ", materials)}");
            sb.AppendLine($"      rootLocal min={F(min)} max={F(max)} size={F(max - min)}");
            sb.AppendLine($"      Z extent {min.z:F4} .. {max.z:F4}   X extent {min.x:F4} .. {max.x:F4}");
        }
    }

    private static bool TryBoundsInRoot(Renderer renderer, Transform root, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var local = renderer.localBounds;
        var toRoot = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;

        for (var corner = 0; corner < 8; corner++)
        {
            var point = new Vector3(
                (corner & 1) == 0 ? local.min.x : local.max.x,
                (corner & 2) == 0 ? local.min.y : local.max.y,
                (corner & 4) == 0 ? local.min.z : local.max.z);

            var inRoot = toRoot.MultiplyPoint3x4(point);
            min = Vector3.Min(min, inRoot);
            max = Vector3.Max(max, inRoot);
        }

        return true;
    }

    /// <summary>
    ///     One cabinet, photographed from +Z and from -Z with identical framing, plus the same two views with
    ///     socket markers drawn. The cabinet is moved so its own depth centre is on the origin, so both views
    ///     frame it identically.
    /// </summary>
    private static void RenderBothSides(string outDir, StringBuilder sb)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(A01);
        if (prefab == null) return;

        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);

            // Depth centre, so +Z and -Z cameras frame the same box.
            var centreZ = 0.2469f;
            instance.transform.position = new Vector3(0f, 0f, -centreZ);

            AddLights(scene);

            const float distance = 1.85f;
            const float height = 0.62f;
            const float fov = 42f;
            var target = new Vector3(0f, 0.45f, 0f);

            // Three-quarter views: door relief and handles show at an angle, which a dead-on view hides.
            var plusZ = new Vector3(0.95f, height, centreZ + distance);
            var minusZ = new Vector3(0.95f, height, centreZ - distance);

            Render(outDir, "cabinet-frontz.png", plusZ, target, fov, scene);
            Render(outDir, "cabinet-backz.png", minusZ, target, fov, scene);

            // Now the same two views with the sockets marked, so "where the doors are" and "where the
            // convention put the sockets" can be compared in one image.
            Marker(scene, instance.transform, PropSnapSockets.SocketLeft, Color.red);
            Marker(scene, instance.transform, PropSnapSockets.SocketRight, Color.green);

            Render(outDir, "cabinet-frontz-sockets.png", plusZ, target, fov, scene);
            Render(outDir, "cabinet-backz-sockets.png", minusZ, target, fov, scene);

            sb.AppendLine("socket markers: red = SnapSocket_Left, green = SnapSocket_Right");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    private static void Marker(Scene scene, Transform root, string socketName, Color colour)
    {
        var socket = PropSnapSockets.FindSocket(root, socketName);
        if (socket == null) return;

        var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "Marker_" + socketName;
        marker.transform.position = socket.position;
        marker.transform.localScale = Vector3.one * 0.05f;
        SceneManager.MoveGameObjectToScene(marker, scene);

        var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        material.color = colour;
        marker.GetComponent<Renderer>().sharedMaterial = material;
    }

    private static void AddLights(Scene scene)
    {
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
    }

    private static void Render(string outDir, string fileName, Vector3 position, Vector3 lookAt, float fov,
        Scene scene)
    {
        const int width = 1100;
        const int height = 900;

        var cameraObject = new GameObject("CaptureCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);

        var camera = cameraObject.AddComponent<Camera>();
        camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(lookAt - position, Vector3.up));
        camera.fieldOfView = fov;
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

    private static string F(Vector3 v) => $"({v.x:F4}, {v.y:F4}, {v.z:F4})";
}
