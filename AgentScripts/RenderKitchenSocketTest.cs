// Renders the SAVED socket-snap scene so the joins can be LOOKED at rather than only counted.
//
// ISOLATION IS THE WHOLE TRICK HERE. Opening the saved scene ADDITIVELY does not isolate it: a camera bound to
// that scene still renders the union of every loaded scene, so the first attempt returned Prop Studio's
// furnished bedroom with four cabinet runs composited into it. The objects are therefore MOVED into a preview
// scene, which is genuinely isolated and is the only place `camera.scene` filtering is reliable.
//
// It also runs two negative controls. The builder reports 0.000 mm gaps, which is what a correct mate gives and
// also what a frozen measurement would give, so the controls deliberately break the join and check the number
// moves — one by displacing a cabinet, one by moving a socket and re-mating.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class RenderKitchenSocketTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/KitchenSocketSnapTest.unity";
    private const string OutFile = "artifacts/kitchen-socket-render.txt";

    public static string Run()
    {
        var report = new StringBuilder(2048);

        var previousActive = SceneManager.GetActiveScene();
        var loaded = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        var preview = EditorSceneManager.NewPreviewScene();

        try
        {
            var moved = MoveRootsInto(loaded, preview);
            EditorSceneManager.CloseScene(loaded, true);

            report.AppendLine($"moved {moved} root objects into an isolated preview scene");

            var outDir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts");
            Directory.CreateDirectory(outDir);

            Render(outDir, "kitchen-socket-plan.png", new Vector3(0f, 11f, 0f), new Vector3(90f, 0f, 0f), 45f,
                preview);

            // Inside the room: the walls are solid 3 m slabs, so any camera outside them photographs a box.
            RenderLookingAt(outDir, "kitchen-socket-persp.png", new Vector3(2.30f, 1.85f, 2.30f),
                new Vector3(-1.40f, 0.45f, -2.70f), 68f, preview);

            // Straight-on elevation of a whole run. This is the clearest flushness proof there is: any socket
            // error shows up as an uneven door pitch or a step in the countertop.
            var front = RunFrontElevation(preview, 0, out var centreX, out var frontZ);
            report.AppendLine($"run 0 front elevation: centreX={centreX:F3} frontZ={frontZ:F3} ({front})");

            RenderLookingAt(outDir, "kitchen-socket-run0.png", new Vector3(centreX, 0.55f, frontZ + 3.20f),
                new Vector3(centreX, 0.46f, frontZ), 34f, preview);

            // Close-up on the first joint of run 0: the view that shows whether two carcasses actually meet.
            // Distance matters — at 0.75 m the frame is filled by one cabinet's front panel and shows nothing.
            var joint = FindFirstJoint(preview);
            report.AppendLine($"first joint of run 0 at {joint}");
            RenderLookingAt(outDir, "kitchen-socket-joint.png",
                new Vector3(joint.x + 0.30f, 0.70f, frontZ + 1.90f),
                new Vector3(joint.x, 0.42f, frontZ), 36f, preview);

            report.AppendLine();
            report.AppendLine(NegativeControls(preview));
            report.AppendLine();
            report.AppendLine("wrote 3 views to " + outDir);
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

    private static int MoveRootsInto(Scene from, Scene to)
    {
        var roots = new List<GameObject>(from.rootCount);
        from.GetRootGameObjects(roots);

        foreach (var root in roots) SceneManager.MoveGameObjectToScene(root, to);
        return roots.Count;
    }

    /// <summary>
    ///     Breaks the first joint two different ways and re-measures, so that a reported zero can be told apart
    ///     from a measurement that cannot report anything else.
    /// </summary>
    private static string NegativeControls(Scene scene)
    {
        var container = FindRunContainer(scene, 0);
        if (container == null || container.childCount < 2) return "negative controls: no run 0";

        var first = container.GetChild(0).gameObject;
        var second = container.GetChild(1).gameObject;
        var direction = (second.transform.position - first.transform.position).normalized;

        var sb = new StringBuilder(1024);
        var baseline = MeasureGap(first, second, direction);
        sb.AppendLine($"control baseline gap = {baseline * 1000f:F3} mm   " +
                      "(negative = the sockets are inset to overlap the joint)");

        // Control 1 - displace the whole cabinet. Proves the flushness measurement can see a real change.
        var savedPosition = second.transform.position;
        second.transform.position = savedPosition + direction * 0.02f;
        var moved = MeasureGap(first, second, direction);
        sb.AppendLine($"control 1 (cabinet moved +20 mm)        gap = {moved * 1000f:F3} mm   " +
                      $"[delta {(moved - baseline) * 1000f:F3}, expect +20]");
        second.transform.position = savedPosition;

        // Control 2 - move the SOCKET and re-mate. Proves the socket position is what actually decides where
        // the cabinet lands, rather than the run happening to come out right on its own.
        var socket = PropSnapSockets.FindSocket(second.transform, PropSnapSockets.SocketLeft);
        var savedSocket = socket.localPosition;
        socket.localPosition = savedSocket + new Vector3(0.02f, 0f, 0f);

        var target = PropSnapSockets.FindSocket(first.transform, PropSnapSockets.SocketRight);
        PropSnapSockets.TryMateTo(second.transform, PropSnapSockets.SocketLeft, target);
        var shifted = MeasureGap(first, second, direction);
        sb.AppendLine($"control 2 (socket moved +20 mm, remated) gap = {shifted * 1000f:F3} mm   " +
                      $"[delta {(shifted - baseline) * 1000f:F3}, expect -20]");

        socket.localPosition = savedSocket;
        PropSnapSockets.TryMateTo(second.transform, PropSnapSockets.SocketLeft, target);
        var restored = MeasureGap(first, second, direction);
        sb.AppendLine($"restored                                gap = {restored * 1000f:F3} mm   " +
                      $"[delta {(restored - baseline) * 1000f:F3}, expect 0]");

        return sb.ToString().TrimEnd();
    }

    private static float MeasureGap(GameObject first, GameObject second, Vector3 direction) =>
        ExtentAlong(second, direction, true) - ExtentAlong(first, direction, false);

    /// <summary>Exact extent of a prop along an axis, walked through the oriented local bounds.</summary>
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

    private static Vector3 FindFirstJoint(Scene scene)
    {
        var container = FindRunContainer(scene, 0);
        if (container == null || container.childCount < 2) return new Vector3(0f, 0.5f, -3f);

        var socket = PropSnapSockets.FindSocket(container.GetChild(0), PropSnapSockets.SocketRight);
        return socket != null ? socket.position : container.GetChild(0).position;
    }

    /// <summary>
    ///     The run's horizontal centre and the Z of its FRONT face, measured from the geometry rather than
    ///     hardcoded, so the elevation camera frames the run wherever the layout put it.
    /// </summary>
    private static string RunFrontElevation(Scene scene, int index, out float centreX, out float frontZ)
    {
        centreX = 0f;
        frontZ = -3f;

        var container = FindRunContainer(scene, index);
        if (container == null) return "no run";

        var minX = float.MaxValue;
        var maxX = float.MinValue;
        frontZ = float.MinValue;

        for (var i = 0; i < container.childCount; i++)
        {
            var child = container.GetChild(i).gameObject;
            minX = Mathf.Min(minX, ExtentAlong(child, Vector3.right, true));
            maxX = Mathf.Max(maxX, ExtentAlong(child, Vector3.right, false));
            frontZ = Mathf.Max(frontZ, ExtentAlong(child, Vector3.forward, false));
        }

        centreX = (minX + maxX) * 0.5f;
        return $"spanX={maxX - minX:F4} m over {container.childCount} cabinets";
    }

    private static void Render(string outDir, string fileName, Vector3 position, Vector3 euler, float fov,
        Scene scene)
    {
        RenderInternal(outDir, fileName, position, Quaternion.Euler(euler), fov, scene);
    }

    /// <summary>
    ///     Aims the camera at a point, which is far easier to get right than hand-written euler angles — the
    ///     first joint close-up was authored as an euler and ended up behind the wall.
    /// </summary>
    private static void RenderLookingAt(string outDir, string fileName, Vector3 position, Vector3 lookAt,
        float fov, Scene scene)
    {
        var direction = lookAt - position;
        if (direction.sqrMagnitude < 1e-8f) direction = Vector3.forward;

        // LookRotation is undefined when the view direction is straight up or down.
        var up = Mathf.Abs(Vector3.Dot(direction.normalized, Vector3.up)) > 0.999f
            ? Vector3.forward
            : Vector3.up;

        RenderInternal(outDir, fileName, position, Quaternion.LookRotation(direction, up), fov, scene);
    }

    private static void RenderInternal(string outDir, string fileName, Vector3 position, Quaternion rotation,
        float fov, Scene scene)
    {
        const int width = 1600;
        const int height = 1000;

        var cameraObject = new GameObject("CaptureCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);

        var camera = cameraObject.AddComponent<Camera>();
        camera.transform.SetPositionAndRotation(position, rotation);
        camera.fieldOfView = fov;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 300f;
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
}
