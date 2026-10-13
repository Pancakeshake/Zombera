// Answers the question the 1 mm inset was meant to answer: DOES MORE OVERLAP REMOVE THE SEAM?
//
// The prefabs are not touched. Cabinets in a preview scene are simply pushed further together along the run, so
// the overlap can be swept independently of the socket authoring.
//
// For each overlap it renders the joint close-up AND measures it: the seam is quantified as the peak column
// deviation from the surrounding door colour, so "looks better" becomes a number. Sweeping is what separates
// the two live hypotheses, which no single render can:
//   * the seam is the V-groove between two chamfered door edges -> more overlap narrows it;
//   * the seam is the door mesh's own edge detail -> the number does not move at all.
//
// Read-only: preview scene only.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class SweepJointOverlap
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/KitchenSocketSnapTest.unity";
    private const string OutFile = "artifacts/joint-overlap-sweep.txt";

    /// <summary>
    ///     Extra overlap added on top of what the sockets already give, in millimetres. The NEGATIVE step
    ///     pushes the cabinets apart again to cancel the 10 mm baked into the sockets, so the original
    ///     edge-to-edge joint is in the sweep as a real baseline.
    /// </summary>
    private static readonly float[] ExtraMm = { -10f, 0f, -5f };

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

            var container = FindRunContainer(preview, 0);
            if (container == null || container.childCount < 4) return "!! run 0 not found";

            var originals = new Vector3[container.childCount];
            for (var i = 0; i < container.childCount; i++)
                originals[i] = container.GetChild(i).position;

            var direction = (originals[1] - originals[0]).normalized;
            var joint = PropSnapSockets.FindSocket(container.GetChild(0), PropSnapSockets.SocketRight).position;
            var front = FrontPlane(container);

            // AIMED AT THE COUNTERTOP, AT A GRAZING ANGLE. Two earlier framings both failed to show the thing
            // under test: the first looked at the DOOR band at mid-height, and the second sat almost on the
            // countertop at near-normal incidence, where a hairline seam is invisible and every frame came back
            // uniformly white. A counter seam is a shallow feature and only reads when the surface is seen
            // nearly edge-on — which is also how anyone standing at the counter sees it.
            var camera = new Vector3(joint.x + 0.30f, 1.30f, front + 1.05f);
            var lookAt = new Vector3(joint.x, 0.9168f, front - 0.30f);

            var outDir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts");
            Directory.CreateDirectory(outDir);

            report.AppendLine($"joint={joint} front={front:F3} view=COUNTERTOP grazing (front is the far edge)");
            report.AppendLine();
            report.AppendLine("extraMm | seamStrength | atX | image");

            foreach (var extra in ExtraMm)
            {
                for (var i = 0; i < container.childCount; i++)
                    container.GetChild(i).position = originals[i] - direction * (extra * 0.001f * i);

                var fileName = $"seam-counter-{extra:F0}mm.png";
                var pixels = Render(outDir, fileName, camera, lookAt, preview, 1200, 600);
                var (strength, atX) = MeasureSeam(pixels, 1200, 600);
                report.AppendLine($"{extra,7:F0} | {strength,17:F2} | {atX,11} | {fileName}");
            }

            for (var i = 0; i < container.childCount; i++)
                container.GetChild(i).position = originals[i];

            report.AppendLine();
            report.AppendLine("peakColumnDeviation = brightest column's distance from the door colour, 0-255.");
            report.AppendLine("If the number barely moves across the sweep, overlap is not the lever.");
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

    /// <summary>
    ///     SEAM STRENGTH: the largest horizontal luma step across the joint.
    /// </summary>
    /// <remarks>
    ///     The first metric was the peak column deviation from the median, which was the wrong shape for this
    ///     image twice over: the joint runs DIAGONALLY across a grazing view, so a column mean smears it, and
    ///     the countertop's silhouette against the dark wall is a far bigger step that swamps everything. A
    ///     seam is a sharp EDGE, so an edge detector is what measures it.
    /// </remarks>
    private static (float strength, int atX) MeasureSeam(Color32[] pixels, int width, int height)
    {
        var rows = 0;
        var columns = new float[width];

        // Sample the countertop band only, away from the counter's own front edge and the toe kick.
        var y0 = Mathf.RoundToInt(height * 0.30f);
        var y1 = Mathf.RoundToInt(height * 0.62f);

        for (var y = y0; y < y1; y++)
        {
            rows++;
            for (var x = 0; x < width; x++)
                columns[x] += Luma(pixels[y * width + x]);
        }

        for (var x = 0; x < width; x++) columns[x] /= Mathf.Max(1, rows);

        // The joint sits at the horizontal centre of the frame; the outer thirds are counter against wall.
        var searchFrom = Mathf.RoundToInt(width * 0.32f);
        var searchTo = Mathf.RoundToInt(width * 0.68f);

        var strength = 0f;
        var atX = searchFrom;
        for (var x = searchFrom; x < searchTo - 1; x++)
        {
            var step = Mathf.Abs(columns[x + 1] - columns[x]);
            if (step <= strength) continue;
            strength = step;
            atX = x;
        }

        return (strength, atX);
    }

    private static float Luma(Color32 c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

    private static float FrontPlane(Transform container)
    {
        var front = float.MinValue;
        for (var i = 0; i < container.childCount; i++)
            front = Mathf.Max(front, ExtentAlong(container.GetChild(i).gameObject, Vector3.forward, false));

        return front;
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

    private static void MoveRoots(Scene from, Scene to)
    {
        var roots = new List<GameObject>(from.rootCount);
        from.GetRootGameObjects(roots);
        foreach (var root in roots) SceneManager.MoveGameObjectToScene(root, to);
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

    private static Color32[] Render(string outDir, string fileName, Vector3 position, Vector3 lookAt, Scene scene,
        int width, int height)
    {
        var cameraObject = new GameObject("CaptureCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);

        var camera = cameraObject.AddComponent<Camera>();
        camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(lookAt - position, Vector3.up));
        camera.fieldOfView = 18f;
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
        var pixels = image.GetPixels32();

        camera.targetTexture = null;
        target.Release();
        Object.DestroyImmediate(target);
        Object.DestroyImmediate(image);
        Object.DestroyImmediate(cameraObject);

        return pixels;
    }
}
