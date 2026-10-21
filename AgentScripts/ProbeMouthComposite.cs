// ProbeMouthComposite.cs
// Is the "open mouth" actually the INNER MOUTH showing through closed lips?
//
// MEASURED, AND IT POINTS HERE. Rendering `F_High poly head` as a bare mesh shows the lips CLOSED - a thin
// seam, no teeth, no cavity. So the head is not the problem, and every pose mechanism has already been ruled
// out (DNA identical, T-pose identical, skeleton modifiers identical, correcting the jaw and regenerating
// byte-identical). The only other mouth geometry the female base recipe wears is `FemaleInnerMouth` - the
// teeth, tongue and mouth interior - and if that sits PROUD of the lips it reads as an open mouth with teeth
// showing, which is exactly what the render looks like.
//
// So this draws the head and the inner mouth together in the SAME slot space, Z-up, in the rest
// configuration, and reports how far forward the inner mouth reaches relative to the lips. A composite that
// shows teeth where the head alone shows a seam confirms it; a depth comparison says by how much.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeMouthComposite.cs --entry ProbeMouthComposite.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeMouthComposite
{
    private const string HeadPath =
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_Head_Mid_Slot.asset";

    private const string InnerMouthPath =
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_InnerMouth_Slot.asset";

    public static string Run()
    {
        var log = new StringBuilder("=== head + inner mouth ===\n");

        var head = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(HeadPath);
        var inner = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(InnerMouthPath);
        if (head == null || inner == null)
            return log.AppendLine("slot asset missing").ToString();

        Report(log, head, "head");
        Report(log, inner, "innerMouth");

        // Depth: slot space is Z-up, so the face axis is Y (Blender-style front is -Y, which becomes +Z after
        // the -90 degree X rotation used for rendering).
        log.AppendLine();
        log.AppendLine("  head Y range      : " + Range(head, 1));
        log.AppendLine("  innerMouth Y range: " + Range(inner, 1) + "   (Y is the front/back axis)");

        var host = new GameObject("~MouthComposite");
        var meshes = new List<Mesh>();
        var materials = new List<Material>();
        try
        {
            host.transform.position = new Vector3(500f, 0f, 0f);
            host.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);

            AddMesh(host, head, "head", new Color(0.80f, 0.72f, 0.68f), meshes, materials);
            AddMesh(host, inner, "inner", new Color(0.92f, 0.35f, 0.38f), meshes, materials);

            // Frame on the HEAD mesh bounds, transformed - the first attempt used a fixed centre and
            // rendered nothing. Yaw 0 is the side that shows the face (established by the head-mesh renders).
            var headMesh = meshes[0];
            var centre = host.transform.TransformPoint(headMesh.bounds.center + new Vector3(0f, 0f, 0.02f));
            var size = headMesh.bounds.size.z * 0.34f;
            Capture(centre, size, "mouth-composite.png");

        }
        finally
        {
            for (var i = 0; i < meshes.Count; i++) Object.DestroyImmediate(meshes[i]);
            for (var i = 0; i < materials.Count; i++) Object.DestroyImmediate(materials[i]);
            Object.DestroyImmediate(host);
        }

        return log.ToString();
    }

    private static void Report(StringBuilder log, SlotDataAsset slot, string label)
    {
        var data = slot.meshData;
        if (data == null || data.vertices == null)
        {
            log.AppendLine("  " + label + ": no vertices");
            return;
        }

        log.AppendLine("  " + label.PadRight(10) + " name=" + slot.slotName.PadRight(22)
                       + " verts=" + data.vertices.Length.ToString().PadLeft(5));
    }

    /// <summary>Min/max of one axis, in metres, so the two meshes can be compared numerically.</summary>
    private static string Range(SlotDataAsset slot, int axis)
    {
        var vertices = slot.meshData.vertices;
        var low = float.MaxValue;
        var high = float.MinValue;
        for (var i = 0; i < vertices.Length; i++)
        {
            var value = axis == 0 ? vertices[i].x : axis == 1 ? vertices[i].y : vertices[i].z;
            if (value < low) low = value;
            if (value > high) high = value;
        }

        return (low * 1000f).ToString("F1") + ".." + (high * 1000f).ToString("F1") + " mm";
    }

    private static void AddMesh(GameObject host, SlotDataAsset slot, string name, Color colour,
        List<Mesh> meshes, List<Material> materials)
    {
        var data = slot.meshData;
        var triangles = new List<int>();
        if (data.submeshes != null)
        {
            for (var s = 0; s < data.submeshes.Length; s++)
            {
                var tris = data.submeshes[s].getBaseTriangles();
                if (tris == null) continue;
                for (var t = 0; t < tris.Length; t++) triangles.Add(tris[t]);
            }
        }

        if (triangles.Count == 0)
            return;

        var mesh = new Mesh();
        mesh.indexFormat = data.vertices.Length > 65000
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.vertices = data.vertices;
        mesh.triangles = triangles.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        meshes.Add(mesh);

        var child = new GameObject(name);
        child.transform.SetParent(host.transform, false);
        child.AddComponent<MeshFilter>().sharedMesh = mesh;

        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var material = new Material(shader) { color = colour };
        materials.Add(material);

        var renderer = child.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName)
    {
        var cameraObject = new GameObject("~MouthCam");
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

            var rotation = Quaternion.identity;
            camera.transform.rotation = rotation;
            camera.transform.position = centre - rotation * Vector3.forward * 5f;

            var key = new GameObject("~MouthKey");
            var light = key.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.6f;
            key.transform.rotation = Quaternion.Euler(16f, 200f, 0f);

            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;

            var texture = new Texture2D(512, 512, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0f, 0f, 512, 512), 0, 0);
            texture.Apply();

            var projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath);
            var absolute = System.IO.Path.Combine(projectRoot ?? ".",
                ("artifacts/uma-export/" + fileName).Replace('/', System.IO.Path.DirectorySeparatorChar));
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

