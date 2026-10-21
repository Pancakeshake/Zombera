// ProbeTextMesh.cs
// Cheap, isolated probe for the two unknowns in CivilianLineupTool's label:
//   1. does a legacy TextMesh render AT ALL under URP (and with which material)?
//   2. what world height does a given characterSize/fontSize produce?
// It builds its own additive scene, renders 4 variants, writes a PNG per variant, then closes the scene
// without saving. Nothing in the user's open scenes is touched.

using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class ProbeTextMesh
{
    private const int Resolution = 640;
    private const int Layer = 31;
    private static readonly Color Background = new(0.05f, 0.20f, 0.05f, 1f);

    public static string Run()
    {
        var log = new StringBuilder();
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        log.AppendLine("font=" + (font == null ? "NULL" : font.name) +
                       " font.fontSize=" + (font != null ? font.fontSize : 0) +
                       " lineHeight=" + (font != null ? font.lineHeight : 0) +
                       " dynamic=" + (font != null && font.dynamic) +
                       " material=" + (font != null && font.material != null
                           ? font.material.shader.name
                           : "NULL"));

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);

        try
        {
            var camera = MakeCamera(scene);
            var holder = new GameObject("TextHolder");
            SceneManager.MoveGameObjectToScene(holder, scene);
            holder.layer = Layer;

            var text = holder.AddComponent<TextMesh>();
            text.font = font;
            text.anchor = TextAnchor.LowerCenter;
            text.alignment = TextAlignment.Center;
            text.color = new Color(1f, 0.95f, 0.6f, 1f);
            holder.GetComponent<MeshRenderer>().sharedMaterial = font.material;

            Probe(camera, text, 48, 0.10f, log);
            Probe(camera, text, 48, 0.20f, log);
            Probe(camera, text, 48, 0.40f, log);
            Probe(camera, text, 96, 0.20f, log);
            Probe(camera, text, 24, 0.20f, log);
        }
        catch (Exception exception)
        {
            log.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
            log.AppendLine(exception.StackTrace);
        }
        finally
        {
            EditorSceneManager.CloseScene(scene, true);
        }

        Debug.Log(log.ToString());
        return log.ToString();
    }

    private static void Probe(Camera camera, TextMesh text, int fontSize, float characterSize, StringBuilder log)
    {
        text.fontSize = fontSize;
        text.characterSize = characterSize;
        text.text = "Decimated 0.50\n6336 v / 11328 t";

        // Force the mesh to regenerate, so a lazily-rebuilt TextMesh cannot be measured stale.
        text.gameObject.SetActive(false);
        text.gameObject.SetActive(true);

        var filter = text.GetComponent<MeshFilter>();
        var mesh = filter != null ? filter.sharedMesh : null;
        var renderer = text.GetComponent<MeshRenderer>();
        var meshBounds = mesh != null ? mesh.bounds : new Bounds();
        var label = "fontSize=" + fontSize + " characterSize=" + characterSize;

        log.AppendLine();
        log.AppendLine(label);
        log.AppendLine("  mesh=" + (mesh == null ? "NULL" : mesh.name + " verts=" + mesh.vertexCount) +
                       " meshBounds.size=" + meshBounds.size);
        log.AppendLine("  renderer.bounds.size=" + renderer.bounds.size);

        // Frame a fixed 2.2 m half-height box around the text so the PNG is comparable between variants.
        camera.transform.position = new Vector3(0f, 0.35f, -5f);
        camera.transform.rotation = Quaternion.identity;
        camera.fieldOfView = 35f;
        log.AppendLine("  camera world size at text plane = " +
                       (2f * 5f * Mathf.Tan(35f * 0.5f * Mathf.Deg2Rad)).ToString("F3") + " m across 640 px");

        RenderTexture target = null;
        Texture2D readback = null;
        try
        {
            target = RenderTexture.GetTemporary(Resolution, Resolution, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = target;
            camera.Render();

            var prior = RenderTexture.active;
            RenderTexture.active = target;
            readback = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false);
            readback.ReadPixels(new Rect(0, 0, Resolution, Resolution), 0, 0);
            readback.Apply();
            RenderTexture.active = prior;

            var pixels = CountNonBackground(readback);
            var path = WriteImage(readback, "probe-fs" + fontSize + "-cs" + characterSize.ToString("F2"));
            log.AppendLine("  pixels=" + pixels + " image=" + path);
        }
        finally
        {
            camera.targetTexture = null;
            if (readback != null) Object.DestroyImmediate(readback);
            if (target != null) RenderTexture.ReleaseTemporary(target);
        }
    }

    private static Camera MakeCamera(Scene scene)
    {
        var holder = new GameObject("ProbeCamera");
        SceneManager.MoveGameObjectToScene(holder, scene);
        var camera = holder.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Background;
        camera.fieldOfView = 35f;
        camera.nearClipPlane = 0.01f;
        camera.farClipPlane = 200f;
        camera.enabled = false;
        camera.cullingMask = 1 << Layer;
        holder.transform.position = new Vector3(0f, 0.35f, -5f);
        return camera;
    }

    private static int CountNonBackground(Texture2D texture)
    {
        var pixels = texture.GetPixels32();
        var bg = (Color32)Background;
        var count = 0;
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            if (Mathf.Abs(p.r - bg.r) <= 3 && Mathf.Abs(p.g - bg.g) <= 3 && Mathf.Abs(p.b - bg.b) <= 3)
                continue;
            count++;
        }

        return count;
    }

    private static string WriteImage(Texture2D image, string name)
    {
        try
        {
            var dir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts/civilian-optimiser/probe-text");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, name + ".png");
            File.WriteAllBytes(path, image.EncodeToPNG());
            return path;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[ProbeTextMesh] could not write image: " + exception.Message);
            return null;
        }
    }
}
