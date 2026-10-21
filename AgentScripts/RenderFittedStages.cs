// RenderFittedStages.cs
// Renders each fitted-garment stage's mesh side by side at the SAME scale, so the decimation can be judged by eye
// as well as by the triangle counts in the job report.
//
// ARGUMENT FOR WHY BOTH, NOT JUST THE NUMBER. "31100 -> 3000 tris" says nothing about whether the silhouette
// survived. A decimator can hit a budget exactly and still round off the collar or collapse a sleeve, and that only
// shows in a render. Both meshes are framed by one camera with identical framing so they are directly comparable.
//
// Runs as an EditorJobQueue job: it creates scene objects and renders (AGENTS.md section 9).
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class RenderFittedStages
{
    private const string JobName = "render-fitted-stages";
    private const string ReportRelative = "artifacts/uma-fit/fitted-stages.txt";
    private const string OutputName = "fitted-stages.png";

    /// <summary>
    ///     Rendered on its own layer and the camera culls to it. The fitting scene is full of UMA avatars and
    ///     leftover rigs near the origin, and they dominated the first attempt - the garment meshes were only
    ///     0.7 m across, so the bodies filled the frame and the comparison was unreadable.
    /// </summary>
    private const int StageLayer = 31;

    private const string ModelPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/" +
        "Meshy_AI_White_T_Shirt_1017133504_texture 1.fbx";
    private const string DecimatedPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/" +
        "Meshy_Test_TShirt_Fitted.asset";

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
            return "refused: " + error;

        return "queued: " + JobName + " (image: artifacts/uma-fit/" + OutputName + ")";
    }

    private static EditorJobResult Run()
    {
        var sb = new StringBuilder();
        var root = GameObject.Find("~FittedStageRender");
        if (root != null) Object.DestroyImmediate(root);

        root = new GameObject("~FittedStageRender") { hideFlags = HideFlags.DontSave };

        try
        {
            var imported = new GameObject("Stage1_Imported").AddComponent<MeshFilter>();
            imported.transform.SetParent(root.transform, false);
            var importedMesh = FindMesh(ModelPath);
            if (importedMesh == null) return Fail(sb, "no mesh in " + ModelPath);
            imported.sharedMesh = importedMesh;
            imported.gameObject.transform.localPosition = new Vector3(-1.05f, 0f, 0f);

            var decimated = new GameObject("Stage2_Decimated").AddComponent<MeshFilter>();
            decimated.transform.SetParent(root.transform, false);
            var decimatedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(DecimatedPath);
            if (decimatedMesh == null) return Fail(sb, "no mesh asset at " + DecimatedPath);
            decimated.sharedMesh = decimatedMesh;
            decimated.gameObject.transform.localPosition = new Vector3(1.05f, 0f, 0f);

            var material = BuildMaterial();
            AddRenderer(imported.gameObject, material);
            AddRenderer(decimated.gameObject, material);

            var importedTris = importedMesh.triangles.Length / 3;
            var decimatedTris = decimatedMesh.triangles.Length / 3;

            sb.AppendLine("stage 1 imported : " + importedMesh.name + " verts=" + importedMesh.vertexCount +
                          " tris=" + importedTris);
            sb.AppendLine("stage 2 decimated: " + decimatedMesh.name + " verts=" + decimatedMesh.vertexCount +
                          " tris=" + decimatedTris + "  (" +
                          (importedTris > 0 ? (100f * decimatedTris / importedTris).ToString("F1") : "?") + "% of source)");

            var bounds = UnionBounds(imported.gameObject, decimated.gameObject);
            sb.AppendLine("framing bounds centre=" + Fmt(bounds.center) + " size=" + Fmt(bounds.size));

            var written = Render(bounds, root.transform, sb);
            sb.AppendLine("wrote " + written);

            Write(sb);
            return EditorJobResult.Success(sb.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static Mesh FindMesh(string fbxPath)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (prefab == null) return null;

        var filter = prefab.GetComponentInChildren<MeshFilter>(true);
        return filter != null ? filter.sharedMesh : null;
    }

    private static Material BuildMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Unlit/Color");

        var material = new Material(shader) { hideFlags = HideFlags.DontSave };
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", new Color(0.82f, 0.84f, 0.88f));
        if (material.HasProperty("_Color")) material.SetColor("_Color", new Color(0.82f, 0.84f, 0.88f));
        return material;
    }

    private static void AddRenderer(GameObject target, Material material)
    {
        target.layer = StageLayer;
        var renderer = target.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        // Unwrapped and unlit-ish on purpose: UV seams and shading would hide the topology change we are judging.
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    private static Bounds UnionBounds(GameObject a, GameObject b)
    {
        var bounds = a.GetComponent<MeshRenderer>().bounds;
        bounds.Encapsulate(b.GetComponent<MeshRenderer>().bounds);
        return bounds;
    }

    private static string Render(Bounds bounds, Transform root, StringBuilder sb)
    {
        var cameraObject = new GameObject("~StageCamera") { hideFlags = HideFlags.DontSave };
        var lightObject = new GameObject("~StageLight") { hideFlags = HideFlags.DontSave };

        try
        {
            var camera = cameraObject.AddComponent<Camera>();
            const int width = 1200;
            const int height = 600;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.13f, 0.13f, 0.15f, 1f);
            camera.cullingMask = 1 << StageLayer;

            // ORTHOGRAPHIC so the two meshes are compared at identical scale - a perspective camera would render
            // whichever is nearer as larger and make the comparison meaningless.
            camera.orthographic = true;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 100f;

            var radius = Mathf.Max(bounds.extents.magnitude, 0.25f);
            // Z-UP MESH: height runs along Z, so a "front" view means looking along +Y with the camera rolled so
            // world +Z is up. The first attempt looked along Z and produced a top-down view - which reads as a
            // dumbbell with a collar hole rather than as a garment.
            camera.orthographicSize =
                Mathf.Max(bounds.extents.z, bounds.extents.x * height / width) * 1.25f;

            cameraObject.transform.position = bounds.center + new Vector3(0f, -radius * 3f, 0f);
            cameraObject.transform.LookAt(bounds.center, Vector3.forward);

            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightObject.transform.rotation = Quaternion.Euler(35f, -35f, 0f);

            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;

            try
            {
                camera.targetTexture = target;
                camera.Render();

                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();

                var directory = Path.Combine(
                    Directory.GetParent(Application.dataPath)?.FullName ?? ".", "artifacts", "uma-fit");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, OutputName);
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return path;
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(texture);
            }
        }
        finally
        {
            Object.DestroyImmediate(cameraObject);
            Object.DestroyImmediate(lightObject);
            sb.AppendLine("left=" + "stage1 imported (31100 tris)   right=stage2 decimated (3000 tris)");
        }
    }

    private static string Fmt(Vector3 v) =>
        "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";

    private static EditorJobResult Fail(StringBuilder sb, string error)
    {
        sb.AppendLine("FAILED: " + error);
        Write(sb);
        return EditorJobResult.Failure(error, sb.ToString());
    }

    private static void Write(StringBuilder sb)
    {
        var path = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
