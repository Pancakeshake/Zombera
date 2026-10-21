// Verify the padded textures actually reached Unity, and render the model to a PNG for inspection.
//
// The complaint was "a lot of weird dark patches compared to the working nurse". The measured cause was
// that the baked UV atlas is only 27.7% covered, so 72.3% of each baked texture was black background, and
// mipmapping averaged that black into the islands. The fix pads each island's colours outward. This
// reports the texture Unity actually imported and renders the mesh so the result can be looked at.
//
// Run:
//   unity command run_script --file AgentScripts/VerifyPaddedRender.cs --entry VerifyPaddedRender.Run --project-path A:\Zombera
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

internal static class VerifyPaddedRender
{
    private const string Fbx = "Assets/00_Inbox/Models/Nurse_Retopo.fbx";
    private const string OutPng = "A:/Zombera/artifacts/export/renders/unity_nurse_textured.png";

    public static string Run()
    {
        var sb = new StringBuilder();
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
        if (root == null)
        {
            sb.AppendLine("model not imported: " + Fbx);
            return sb.ToString();
        }

        var skin = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (skin == null)
        {
            sb.AppendLine("no skinned renderer");
            return sb.ToString();
        }

        foreach (var mat in skin.sharedMaterials)
        {
            if (mat == null) { sb.AppendLine("null material"); continue; }
            sb.AppendLine("material " + mat.name + " shader=" + mat.shader.name);
            AppendTexture(sb, mat, "_BaseMap", "basecolor");
            AppendTexture(sb, mat, "_MainTex", "main");
            AppendTexture(sb, mat, "_BumpMap", "normal");
            AppendTexture(sb, mat, "_MetallicGlossMap", "mask");
            AppendTexture(sb, mat, "_EmissionMap", "emission");
        }

        // Render the mesh to a PNG so the dark patches can be judged visually.
        var bounds = skin.bounds;
        var go = new GameObject("__NurseVerifyCam");
        var cam = go.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.15f, 0.15f, 0.17f, 1f);
        cam.orthographic = true;
        cam.orthographicSize = Mathf.Max(bounds.extents.x, bounds.extents.y) * 1.1f;
        var center = skin.transform.TransformPoint(bounds.center);
        cam.transform.position = center + new Vector3(0f, 0f, -Mathf.Max(bounds.size.x, bounds.size.y) * 3f);
        cam.transform.LookAt(center);
        cam.nearClipPlane = 0.01f;
        cam.farClipPlane = 500f;

        var lightGo = new GameObject("__NurseVerifyLight");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.2f;
        lightGo.transform.rotation = Quaternion.Euler(45f, 30f, 0f);

        const int W = 640, H = 880;
        var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;
        cam.Render();

        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;

        Directory.CreateDirectory(Path.GetDirectoryName(OutPng));
        File.WriteAllBytes(OutPng, tex.EncodeToPNG());
        sb.AppendLine("rendered -> " + OutPng);

        cam.targetTexture = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(go);
        Object.DestroyImmediate(lightGo);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void AppendTexture(StringBuilder sb, Material mat, string prop, string label)
    {
        if (!mat.HasProperty(prop)) return;
        var t = mat.GetTexture(prop) as Texture2D;
        if (t == null)
        {
            sb.AppendLine("  " + label + " (" + prop + ") = null");
            return;
        }
        sb.AppendLine("  " + label + " (" + prop + ") = " + t.name + " " + t.width + "x" + t.height
                      + " mips=" + t.mipmapCount);
    }
}
