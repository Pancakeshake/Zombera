// Works out what the vertical seam at a cabinet joint actually IS, because insetting the sockets by 1 mm did not
// remove it and that rules out a rasterisation crack between two edge-to-edge faces.
//
// Three renders of the same joint:
//   A. normal          - the baseline, seam present.
//   B. flat red/blue   - every cabinet becomes unlit RED and the room unlit BLUE, no lights. A geometric gap or
//                        a see-through crack can only show up as BLUE, so a red-on-red line means the surface is
//                        continuous and the seam is purely a shading artefact.
//   C. shadows off     - same materials as A but every light casts no shadows. Shadow acne down an edge is
//                        jagged and dotted, and disappears here.
//
// Read-only: builds in a preview scene, restores materials, closes without saving.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class DiagnoseJointSeam
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/KitchenSocketSnapTest.unity";
    private const string OutFile = "artifacts/joint-seam-diagnosis.txt";

    public static string Run()
    {
        var report = new StringBuilder(2048);
        var previousActive = SceneManager.GetActiveScene();
        var loaded = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        var preview = EditorSceneManager.NewPreviewScene();

        try
        {
            MoveRoots(loaded, preview);
            EditorSceneManager.CloseScene(loaded, true);

            var outDir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts");
            Directory.CreateDirectory(outDir);

            var joint = FindFirstJoint(preview);
            var front = FrontPlane(preview);
            var camera = new Vector3(joint.x + 0.30f, 0.70f, front + 1.90f);
            var lookAt = new Vector3(joint.x, 0.42f, front);
            report.AppendLine($"joint={joint} front={front:F3} camera={camera}");

            // A - the baseline.
            Render(outDir, "seam-A-normal.png", camera, lookAt, preview);

            // C - baseline with shadows switched off, before the materials are swapped.
            // ENUMERATED FROM THE SCENE ROOTS, not with FindObjectsByType: that call does not return objects
            // living in a preview scene, so it silently found nothing and swapped nothing.
            foreach (var light in InScene<Light>(preview))
                light.shadows = LightShadows.None;
            Render(outDir, "seam-C-noshadow.png", camera, lookAt, preview);

            // B - flat unlit colours. Cabinets red, everything else blue.
            var restore = new List<(Renderer renderer, Material[] materials)>(64);
            var red = Unlit(new Color(0.85f, 0.10f, 0.10f));
            var blue = Unlit(new Color(0.10f, 0.25f, 0.85f));
            var swappedCount = 0;

            foreach (var renderer in InScene<Renderer>(preview))
            {
                restore.Add((renderer, renderer.sharedMaterials));

                var isCabinet = IsUnder(renderer.transform, "KitchenRuns");
                var count = Mathf.Max(1, renderer.sharedMaterials.Length);
                var swapped = new Material[count];
                for (var i = 0; i < count; i++) swapped[i] = isCabinet ? red : blue;
                renderer.sharedMaterials = swapped;
                swappedCount++;
            }

            report.AppendLine($"swapped {swappedCount} renderers to flat unlit colours");

            Render(outDir, "seam-B-flat.png", camera, lookAt, preview);

            foreach (var (renderer, materials) in restore)
                if (renderer != null)
                    renderer.sharedMaterials = materials;

            report.AppendLine("A=normal  B=flat unlit (cabinets red, room blue)  C=no shadows");
            report.AppendLine("Read: a BLUE line in B is a real geometric crack; a red-on-red line means the");
            report.AppendLine("surface is continuous and the seam comes from shading, not from geometry.");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
            if (previousActive.IsValid()) SceneManager.SetActiveScene(previousActive);
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static IEnumerable<T> InScene<T>(Scene scene) where T : Component
    {
        foreach (var root in scene.GetRootGameObjects())
            foreach (var component in root.GetComponentsInChildren<T>(true))
                yield return component;
    }

    private static Material Unlit(Color color)
    {
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");

        var material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        return material;
    }

    private static bool IsUnder(Transform transform, string rootName)
    {
        for (var t = transform; t != null; t = t.parent)
            if (t.name == rootName)
                return true;

        return false;
    }

    private static void MoveRoots(Scene from, Scene to)
    {
        var roots = new List<GameObject>(from.rootCount);
        from.GetRootGameObjects(roots);
        foreach (var root in roots) SceneManager.MoveGameObjectToScene(root, to);
    }

    private static float FrontPlane(Scene scene)
    {
        var container = FindRunContainer(scene, 0);
        if (container == null) return -2.4f;

        var front = float.MinValue;
        for (var i = 0; i < container.childCount; i++)
            front = Mathf.Max(front, ExtentAlong(container.GetChild(i).gameObject, Vector3.forward, false));

        return front;
    }

    private static Vector3 FindFirstJoint(Scene scene)
    {
        var container = FindRunContainer(scene, 0);
        if (container == null || container.childCount < 2) return new Vector3(0f, 0.5f, -3f);

        var socket = PropSnapSockets.FindSocket(container.GetChild(0), PropSnapSockets.SocketRight);
        return socket != null ? socket.position : container.GetChild(0).position;
    }

    private static Transform FindRunContainer(Scene scene, int index)
    {
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.name != "KitchenRuns") continue;

            var prefix = $"Run{index}_";
            for (var i = 0; i < root.transform.childCount; i++)
                if (root.transform.GetChild(i).name.StartsWith(prefix))
                    return root.transform.GetChild(i);

            return null;
        }

        return null;
    }

    private static float ExtentAlong(GameObject root, Vector3 axis, bool wantMin)
    {
        var best = wantMin ? float.MaxValue : float.MinValue;

        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            var local = renderer.localBounds;
            var toWorld = renderer.transform.localToWorldMatrix;

            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    (corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y,
                    (corner & 4) == 0 ? local.min.z : local.max.z);

                var along = Vector3.Dot(toWorld.MultiplyPoint3x4(point), axis);
                best = wantMin ? Mathf.Min(best, along) : Mathf.Max(best, along);
            }
        }

        return best;
    }

    private static void Render(string outDir, string fileName, Vector3 position, Vector3 lookAt, Scene scene)
    {
        const int width = 1200;
        const int height = 800;

        var cameraObject = new GameObject("CaptureCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);

        var camera = cameraObject.AddComponent<Camera>();
        camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(lookAt - position, Vector3.up));
        camera.fieldOfView = 30f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 100f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0f, 0f, 0f);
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
}
