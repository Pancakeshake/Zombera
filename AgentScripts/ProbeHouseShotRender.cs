using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Renders the top-down probe camera in the open scene to a PNG on disk.
/// </summary>
/// <remarks>
///     Composed into one file with the scene builder because a second file would need its own import, and
///     the picture is the whole point: numbers cannot show whether an opening reads as an arch or as a gap
///     between columns.
/// </remarks>
public static class ProbeHouseShotRender
{
    private const string OutPng = "artifacts/house-top.png";
    private const int Size = 1400;

    public static void Run()
    {
        var cam = Object.FindFirstObjectByType<Camera>();
        if (cam == null)
        {
            File.WriteAllText("artifacts/probe-houshotrender.txt", "no camera in the open scene");
            return;
        }

        var rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32);
        rt.antiAliasing = 4;
        rt.Create();

        var previous = cam.targetTexture;
        cam.targetTexture = rt;
        cam.Render();

        var previousActive = RenderTexture.active;
        RenderTexture.active = rt;

        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
        tex.Apply();

        cam.targetTexture = previous;
        RenderTexture.active = previousActive;
        rt.Release();

        // PNG rows run bottom-up, so a top-down view written straight out appears mirrored vertically.
        var flipped = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        var pixels = tex.GetPixels32();
        var outPixels = new Color32[pixels.Length];
        for (var y = 0; y < Size; y++)
            System.Array.Copy(pixels, y * Size, outPixels, (Size - 1 - y) * Size, Size);
        flipped.SetPixels32(outPixels);
        flipped.Apply();

        File.WriteAllBytes(OutPng, flipped.EncodeToPNG());
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(flipped);

        File.WriteAllText("artifacts/probe-houshotrender.txt",
            "wrote " + OutPng + " size=" + Size + " camera=" + cam.name);
        Debug.Log("ProbeHouseShotRender wrote " + OutPng);
    }
}
