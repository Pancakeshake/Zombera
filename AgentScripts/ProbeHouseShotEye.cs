using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Renders an interior view of the open scene from inside the building, with everything above head
///     height hidden by GEOMETRY rather than by object name.
/// </summary>
/// <remarks>
///     Hiding rooms by name missed the roof: the generator builds it under a name that does not contain
///     "Roof" or "Ceiling", so the first attempt framed the building from outside and showed nothing of the
///     interior. Anything whose bounds start above head height is overhead, whatever it is called.
/// </remarks>
public static class ProbeHouseShotEye
{
    private const string OutPng = "artifacts/house-eye.png";
    private const int Width = 1400;
    private const int Height = 800;
    private const float HeadHeight = 2.6f;

    public static void Run()
    {
        var cam = Object.FindFirstObjectByType<Camera>();
        if (cam == null)
        {
            File.WriteAllText("artifacts/probe-houshoteye.txt", "no camera in the open scene");
            return;
        }

        var hidden = 0;
        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            if (r.bounds.min.y < HeadHeight) continue;

            r.gameObject.SetActive(false);
            hidden++;
        }

        // Stand in the Hallway looking north along the house's long axis, through the LivingRoom into it.
        cam.orthographic = false;
        cam.fieldOfView = 60f;
        cam.transform.position = new Vector3(3.0f, 1.6f, 13.5f);
        cam.transform.rotation = Quaternion.Euler(4f, 180f, 0f);

        var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
        rt.antiAliasing = 4;
        rt.Create();

        var previous = cam.targetTexture;
        cam.targetTexture = rt;
        cam.Render();

        var previousActive = RenderTexture.active;
        RenderTexture.active = rt;

        var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
        tex.Apply();

        cam.targetTexture = previous;
        RenderTexture.active = previousActive;
        rt.Release();

        var flipped = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
        var pixels = tex.GetPixels32();
        var outPixels = new Color32[pixels.Length];
        for (var y = 0; y < Height; y++)
            System.Array.Copy(pixels, y * Width, outPixels, (Height - 1 - y) * Width, Width);
        flipped.SetPixels32(outPixels);
        flipped.Apply();

        File.WriteAllBytes(OutPng, flipped.EncodeToPNG());
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(flipped);

        File.WriteAllText("artifacts/probe-houshoteye.txt",
            "wrote " + OutPng + " hiddenAboveHead=" + hidden);
        Debug.Log("ProbeHouseShotEye wrote " + OutPng);
    }
}
