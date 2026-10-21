// ProbeHeadMaterialRender.cs
// Render the female head mesh with ITS OWN material, isolated - the test that separates GEOMETRY from TEXTURE.
//
// The evidence that makes this the right question:
//   * the head carries a mouth opening of 50.40 x 2.16 mm - a lip seam, and NARROWER than the male head's
//     48.29 x 3.26 mm, so the female geometry is the more closed of the two;
//   * rendering that same mesh with a FLAT colour shows lips together and no teeth at all;
//   * the avatar, which uses the UMA atlas, shows a parted mouth with teeth.
//
// Same mesh, same rest pose, different material: if teeth appear here, the mouth is PAINTED into the albedo
// and the geometry was never open. That is a completely different fix from anything skinning-related, which is
// why it is worth confirming rather than inferring.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeHeadMaterialRender.cs --entry ProbeHeadMaterialRender.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeHeadMaterialRender
{
    private const string HeadPath =
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_Head_Mid_Slot.asset";

    private const string MaleHeadPath =
        "Assets/UMA/Content/Core/HumanMale/Slots/Body/MidPoly/UMA_Human_Male_Head_Mid_Slot.asset";

    public static string Run()
    {
        var log = new StringBuilder("=== head mesh with its own material ===\n");
        Render(log, "female", HeadPath);
        Render(log, "male", MaleHeadPath);
        return log.ToString();
    }

    private static void Render(StringBuilder log, string label, string path)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
        if (slot == null || slot.meshData == null)
        {
            log.AppendLine(label + ": missing");
            return;
        }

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

        var host = new GameObject("~HeadMat");
        Material fallback = null;
        try
        {
            host.transform.position = new Vector3(500f, 0f, 0f);
            host.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);

            host.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = host.AddComponent<MeshRenderer>();

            // The slot's own UMAMaterial carries the atlas and the shader UMA draws it with.
            var umaMaterial = slot.material;
            var unityMaterial = umaMaterial != null ? umaMaterial.material : null;
            if (unityMaterial != null)
            {
                renderer.sharedMaterial = unityMaterial;
                log.AppendLine(label + ": material='" + unityMaterial.name + "'"
                               + " shader='" + (unityMaterial.shader != null ? unityMaterial.shader.name : "(null)")
                               + "' texture='" + (unityMaterial.mainTexture != null
                                   ? unityMaterial.mainTexture.name
                                   : "(none)") + "'");
            }
            else
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                fallback = new Material(shader) { color = new Color(0.8f, 0.7f, 0.66f) };
                renderer.sharedMaterial = fallback;
                log.AppendLine(label + ": NO umamaterial on the slot, using a flat fallback");
            }

            var bounds = mesh.bounds;
            var centre = host.transform.TransformPoint(bounds.center + new Vector3(0f, 0f, 0.02f));
            Capture(centre, bounds.size.z * 0.32f, "headmat-" + label + ".png");
        }
        finally
        {
            if (fallback != null) Object.DestroyImmediate(fallback);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(host);
        }
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName)
    {
        var cameraObject = new GameObject("~HeadMatCam");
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

            var key = new GameObject("~HeadMatKey");
            var light = key.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.4f;
            key.transform.rotation = Quaternion.Euler(10f, 200f, 0f);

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
