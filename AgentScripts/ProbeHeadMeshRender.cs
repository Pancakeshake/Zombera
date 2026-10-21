// ProbeHeadMeshRender.cs
// Render each female head SLOT ASSET as a bare mesh, so "which one has its lips shut" is answered without
// going through an avatar at all.
//
// WHY THIS EXISTS. Swapping the head slot on a built avatar and regenerating is measurably ignored: five
// different head assets - 3,033 / 785 / 3,126 / 422 vertices - all produced the SAME 6,429-vertex result, so
// UMA's pre-apply path reuses its already-combined recipe and the swap never reaches the mesh. Everything
// downstream of that (which head to use, whether the mouth can be closed) was therefore unanswerable that
// way.
//
// A slot asset already contains everything needed to draw it: `meshData.vertices` are in slot space (root
// `Global`), and `submeshes[i].getBaseTriangles()` are the indices. Building a Mesh from those and rendering
// it needs no skeleton, no avatar and no generator, and every candidate is in the SAME coordinate frame, so
// the mouths are directly comparable.
//
// The male head is rendered with the same code as the CONTROL: it renders with a shut mouth on an avatar, so
// its lips must read shut here too or the comparison is not trustworthy.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeHeadMeshRender.cs --entry ProbeHeadMeshRender.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeHeadMeshRender
{
    private const string FemaleRoot = "Assets/UMA/Content/Core/HumanFemale/Slots/";

    private static readonly string[,] Candidates =
    {
        { "female-head-mid", FemaleRoot + "UMA_Human_Female_Head_Mid_Slot.asset" },
        { "female-face-785", FemaleRoot + "UMA_Human_Female_Face_Slot.asset" },
        { "female-highface", FemaleRoot + "Female_High_Face_Slot.asset" },
        { "female-head-422", FemaleRoot + "UMA_Human_Female_Head_Head_Slot.asset" },
        { "female-head-mouth", FemaleRoot + "UMA_Human_Female_Head_Mouth_Slot.asset" },
        { "male-head-mid", "Assets/UMA/Content/Core/HumanMale/Slots/Body/MidPoly/UMA_Human_Male_Head_Mid_Slot.asset" }
    };

    public static string Run()
    {
        var log = new StringBuilder("=== head slot meshes ===\n");

        for (var c = 0; c < Candidates.GetLength(0); c++)
            Render(Candidates[c, 0], Candidates[c, 1], log);

        return log.ToString();
    }

    private static void Render(string label, string path, StringBuilder log)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
        if (slot == null || slot.meshData == null || slot.meshData.vertices == null)
        {
            log.AppendLine(label + ": not found");
            return;
        }

        var data = slot.meshData;
        var triangles = new List<int>();
        if (data.submeshes != null)
        {
            for (var s = 0; s < data.submeshes.Length; s++)
            {
                var tris = data.submeshes[s].getBaseTriangles();
                if (tris == null)
                    continue;
                for (var t = 0; t < tris.Length; t++)
                    triangles.Add(tris[t]);
            }
        }

        if (triangles.Count == 0)
        {
            log.AppendLine(label + ": no triangles");
            return;
        }

        var mesh = new Mesh();
        mesh.indexFormat = data.vertices.Length > 65000
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.vertices = data.vertices;
        mesh.triangles = triangles.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        var host = new GameObject("~HeadMesh");
        Material material = null;
        try
        {
            host.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = host.AddComponent<MeshRenderer>();
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            material = new Material(shader) { color = new Color(0.78f, 0.70f, 0.66f, 1f) };
            renderer.sharedMaterial = material;

            // PARKS THE MESH CLEAR OF THE SCENE. At the world origin it is occluded by whatever the open
            // scene already has standing there - the first attempt rendered the backdrop and no head at all.
            host.transform.position = new Vector3(500f, 0f, 0f);
            // SLOT SPACE IS Z-UP. Rendering the mesh raw in a Y-up world lays the head on its back, and two
            // rounds of "front/rear" renders both came back as the NECK HOLE because the camera was looking
            // straight down the head. Rotating -90 about X stands it up so the face points along world +Z.
            host.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);

            var bounds = mesh.bounds;
            var centre = host.transform.TransformPoint(bounds.center);
            var size = Mathf.Max(bounds.size.x, bounds.size.y);

            // Slot space has the character facing +Z, so a camera on +Z looking back sees the face.
            // BOTH SIDES, because slot space has no documented facing and guessing it produced two empty
            // renders in a row. The male head is the control: whichever suffix shows ITS face is the one to
            // read the female heads from.
            Capture(centre, size * 0.75f, label + "-front.png", 0f);
            Capture(centre, size * 0.75f, label + "-rear.png", 180f);
            log.AppendLine(label.PadRight(20) + " verts=" + data.vertices.Length.ToString().PadLeft(5)
                           + " tris=" + (triangles.Count / 3).ToString().PadLeft(5)
                           + " size=" + bounds.size.ToString("F3"));
        }
        finally
        {
            if (material != null) Object.DestroyImmediate(material);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(host);
        }
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName, float yaw)
    {
        var cameraObject = new GameObject("~HeadMeshCam");
        var target = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
        var previousActive = RenderTexture.active;
        try
        {
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = orthoSize;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.13f, 0.13f, 0.14f, 1f);
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 50f;

            var rotation = Quaternion.Euler(0f, yaw, 0f);
            camera.transform.rotation = rotation;
            camera.transform.position = centre - rotation * Vector3.forward * 5f;

            var key = new GameObject("~HeadMeshKey");
            var light = key.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.5f;
            light.color = new Color(1f, 0.97f, 0.93f);
            key.transform.rotation = Quaternion.Euler(18f, 200f, 0f);

            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;

            var texture = new Texture2D(512, 512, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0f, 0f, 512, 512), 0, 0);
            texture.Apply();

            var projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath);
            var absolute = System.IO.Path.Combine(projectRoot ?? ".",
                ("artifacts/uma-export/headmesh-" + fileName).Replace('/', System.IO.Path.DirectorySeparatorChar));
            System.IO.File.WriteAllBytes(absolute, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(key);
        }
        finally
        {
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraObject);
        }
    }
}




