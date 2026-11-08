// RecipeSceneViewShot.cs - render the active Scene View camera to a PNG.
// Compiles in memory through `unity command run_script`; it lives outside Assets/ on purpose.
// It never touches the asset database, never saves a scene and never enters play mode. The only
// objects it creates are a temporary RenderTexture and Texture2D, both destroyed in finally.
#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class RecipeSceneViewShot
{
    public static string Run(int width, int height, string outputPath)
    {
        if (width < 64 || width > 2048 || height < 64 || height > 2048)
            return "RECIPE_BLOCKED reason=bad-size";
        if (string.IsNullOrEmpty(outputPath))
            return "RECIPE_BLOCKED reason=no-output";
        string full;
        try { full = Path.GetFullPath(outputPath); }
        catch { return "RECIPE_BLOCKED reason=bad-output"; }
        if (!Path.IsPathRooted(outputPath))
            return "RECIPE_BLOCKED reason=relative-output";
        string assets = Path.GetFullPath(Application.dataPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (full.Equals(assets, StringComparison.OrdinalIgnoreCase) ||
            full.StartsWith(assets + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return "RECIPE_BLOCKED reason=output-under-assets";
        if (!full.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return "RECIPE_BLOCKED reason=not-a-png";
        string directory = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            return "RECIPE_BLOCKED reason=no-output-directory";

        SceneView view = SceneView.lastActiveSceneView;
        if (view == null) return "RECIPE_BLOCKED reason=no-active-scene-view";
        Camera camera = view.camera;
        if (camera == null) return "RECIPE_BLOCKED reason=no-scene-view-camera";

        RenderTexture rt = null;
        Texture2D tex = null;
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        try
        {
            rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.Create();
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            byte[] png = tex.EncodeToPNG();
            if (png == null || png.Length == 0) return "RECIPE_BLOCKED reason=encode-failed";
            File.WriteAllBytes(full, png);
            return "RECIPE_OK path=" + full + " bytes=" + png.Length + " width=" + width + " height=" + height;
        }
        catch
        {
            return "RECIPE_BLOCKED reason=capture-failed";
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
            if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
        }
    }
}
#endif
