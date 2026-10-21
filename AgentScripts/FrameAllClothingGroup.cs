// FrameAllClothingrow.cs
// Point the Scene View at ONE row of the all-clothing grid, and optionally capture it to a PNG.
//
// The row index lives in each avatar's name ("R3_07_MaleJeans"), so selecting a row is a regex rather
// than a second copy of the layout maths - and a copy would drift the moment the layout changed.
//
// Run:
//   unity command run_script --file AgentScripts/FrameAllClothingrow.cs --entry FrameAllClothingrow.row1 --project-path A:\Zombera

using System;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

public static class FrameAllClothingGroup
{
    private const string RootName = "~AllClothing";

    public static string Row1() => Frame(1, false);
    public static string Row2() => Frame(2, false);
    public static string Row3() => Frame(3, false);
    public static string Row4() => Frame(4, false);
    public static string Row5() => Frame(5, false);

    public static string CaptureRow1() => Frame(1, true);
    public static string CaptureRow2() => Frame(2, true);
    public static string CaptureRow3() => Frame(3, true);
    public static string CaptureRow4() => Frame(4, true);
    public static string CaptureRow5() => Frame(5, true);

    private static string Frame(int row, bool capture)
    {
        var root = GameObject.Find(RootName);
        if (root == null)
            return "refused: '" + RootName + "' not in the open scene. Run ShowAllClothingInScene first.";

        var pattern = new Regex("^Dressed_R" + row + "_");
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        var selected = new System.Collections.Generic.List<Renderer>();
        for (var i = 0; i < renderers.Length; i++)
        {
            var name = AvatarNameOf(renderers[i].transform, root.transform);
            if (pattern.IsMatch(name))
                selected.Add(renderers[i]);
        }

        if (selected.Count == 0)
            return "refused: no avatars matched R" + row;

        var bounds = selected[0].bounds;
        for (var i = 1; i < selected.Count; i++)
            bounds.Encapsulate(selected[i].bounds);

        if (capture)
            return Capture(bounds, row, selected.Count);

        var view = SceneView.lastActiveSceneView;
        if (view == null)
            return "refused: no active Scene View";

        view.orthographic = true;
        view.pivot = bounds.center;
        view.rotation = Quaternion.Euler(60f, 180f, 0f);
        view.size = Mathf.Max(bounds.extents.y, bounds.extents.z) * 1.1f;
        view.Repaint();

        return "framed R" + row + ": renderers=" + selected.Count
               + " centre=" + bounds.center.ToString("F2")
               + " size=" + bounds.size.ToString("F2");
    }

    /// <summary>
    ///     High angle, because a 4-deep grid seen from the front hides the back rows behind the front ones.
    ///     A throwaway camera is used rather than the Scene View's, whose pivot only reaches its camera on
    ///     the next editor update - that race already produced a capture of the wrong framing once.
    /// </summary>
    private static string Capture(Bounds bounds, int row, int count)
    {
        const int width = 1100;
        const int height = 900;

        var cameraObject = new GameObject("~rowCapture");
        var camera = cameraObject.AddComponent<Camera>();
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        var previousActive = RenderTexture.active;
        try
        {
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(bounds.extents.y, bounds.extents.z) * 1.15f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.10f, 0.11f, 1f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 200f;
            camera.transform.position = bounds.center + new Vector3(0f, 24f, -22f);
            camera.transform.rotation = Quaternion.Euler(42f, 0f, 0f);

            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;

            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
            texture.Apply();

            var projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath);
            var relative = "artifacts/uma-export/clothing-row-" + row + ".png";
            var absolute = System.IO.Path.Combine(projectRoot ?? ".",
                relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            System.IO.File.WriteAllBytes(absolute, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);

            return "captured R" + row + " (" + count + " avatars) -> " + absolute;
        }
        catch (Exception exception)
        {
            return "capture FAILED: " + exception.Message;
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = previousActive;
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(cameraObject);
        }
    }

    private static string AvatarNameOf(Transform transform, Transform root)
    {
        var current = transform;
        while (current.parent != null && current.parent != root)
            current = current.parent;
        return current.name;
    }
}
