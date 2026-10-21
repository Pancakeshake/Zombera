// InspectLineupGeometry.cs
// READ-ONLY recon for CivilianLineupTool. Reports the geometry a camera must frame, from four different
// sources, so the framing maths can be chosen from measurement instead of assumption.
//
// WHY. The existing rig's saved camera (NpcCreator.unity) sits at local (1.014, 1.037, -5.944) with fov 35
// and padding 1.3, which back-solves to a bounds centre of x=1.014 and radius=1.4416 - and the render that
// camera produced shows the character about 0.8 frame-widths right of centre. So renderer.bounds in edit
// mode is NOT the visible geometry's box. Framing and the "label above the head" offset both depend on
// getting this right.
//
// It instantiates into its OWN additive scene, so the user's open scene is never dirtied. Nothing is saved.

using System;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class InspectLineupGeometry
{
    public static string Run()
    {
        var log = new StringBuilder();

        log.AppendLine("--- open scenes BEFORE (proving this recon does not dirty them) ---");
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            log.AppendLine("  " + s.name + " dirty=" + s.isDirty + " active=" + (s == SceneManager.GetActiveScene()));
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);

        try
        {
            Describe("Assets/Survivor.prefab", scene, log, true);
            Describe("Assets/00_Inbox/Characters/UmaCivilians/Civilian_Baked_20260119.prefab", scene, log, false);
        }
        finally
        {
            EditorSceneManager.CloseScene(scene, true);
        }

        log.AppendLine("--- open scenes AFTER ---");
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            log.AppendLine("  " + s.name + " dirty=" + s.isDirty + " active=" + (s == SceneManager.GetActiveScene()));
        }

        Debug.Log(log.ToString());
        return log.ToString();
    }

    private static void Describe(string path, Scene scene, StringBuilder log, bool bake)
    {
        log.AppendLine();
        log.AppendLine("=== " + path);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            log.AppendLine("  MISSING");
            return;
        }

        log.AppendLine("  prefab root localPosition=" + prefab.transform.localPosition +
                       " localScale=" + prefab.transform.localScale +
                       " lossyScale=" + prefab.transform.lossyScale);

        var model = UnityEngine.Object.Instantiate(prefab);
        model.name = prefab.name + "_recon";
        SceneManager.MoveGameObjectToScene(model, scene);

        // Mirrors CivilianRenderCheck: SetParent(subject, false) after the move, so the prefab root's own
        // local position survives. That is what decides where the model lands inside a slot.
        var holder = new GameObject("Subject");
        SceneManager.MoveGameObjectToScene(holder, scene);
        model.transform.SetParent(holder.transform, false);

        log.AppendLine("  after SetParent(false): model localPosition=" + model.transform.localPosition +
                       " worldPosition=" + model.transform.position);

        var renderers = model.GetComponentsInChildren<Renderer>(true);
        log.AppendLine("  renderers=" + renderers.Length);

        for (var i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            log.AppendLine("  [" + i + "] " + r.GetType().Name + " '" + r.name + "'");
            log.AppendLine("      renderer.bounds  center=" + r.bounds.center + " size=" + r.bounds.size +
                           " extents.magnitude=" + r.bounds.extents.magnitude);
            log.AppendLine("      localToWorld pos=" + r.transform.position + " scale=" + r.transform.lossyScale);

            var mesh = MeshOf(r);
            if (mesh == null)
            {
                log.AppendLine("      mesh=NULL");
                continue;
            }

            log.AppendLine("      mesh '" + mesh.name + "' verts=" + mesh.vertexCount +
                           " subMeshes=" + mesh.subMeshCount + " isReadable=" + mesh.isReadable +
                           " bounds.center=" + mesh.bounds.center + " bounds.size=" + mesh.bounds.size);
            log.AppendLine("      mesh.bounds -> world center=" +
                           r.transform.localToWorldMatrix.MultiplyPoint3x4(mesh.bounds.center) +
                           " size=" + r.transform.localToWorldMatrix.MultiplyVector(mesh.bounds.size));

            if (mesh.isReadable)
                log.AppendLine("      raw vertices -> world AABB " + WorldAabbOfVertices(mesh, r.transform));

            // BakeMesh is the geometry the renderer actually draws (skinning applied).
            if (bake && r is SkinnedMeshRenderer skinned)
                log.AppendLine("      BakeMesh -> world AABB " + BakedAabb(skinned));
        }

        UnityEngine.Object.DestroyImmediate(model);
        UnityEngine.Object.DestroyImmediate(holder);
    }

    private static string WorldAabbOfVertices(Mesh mesh, Transform transform)
    {
        var vertices = mesh.vertices;
        if (vertices.Length == 0) return "(none)";

        var matrix = transform.localToWorldMatrix;
        var bounds = new Bounds(matrix.MultiplyPoint3x4(vertices[0]), Vector3.zero);
        for (var i = 1; i < vertices.Length; i++)
            bounds.Encapsulate(matrix.MultiplyPoint3x4(vertices[i]));

        return "center=" + bounds.center + " size=" + bounds.size +
               " extents.magnitude=" + bounds.extents.magnitude;
    }

    private static string BakedAabb(SkinnedMeshRenderer skinned)
    {
        var baked = new Mesh();
        try
        {
            skinned.BakeMesh(baked);
            if (baked.vertexCount == 0) return "(bake empty)";
            return WorldAabbOfVertices(baked, skinned.transform);
        }
        catch (Exception exception)
        {
            return "(bake threw " + exception.GetType().Name + ": " + exception.Message + ")";
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(baked);
        }
    }

    private static Mesh MeshOf(Renderer renderer)
    {
        if (renderer is SkinnedMeshRenderer skinned)
            return skinned.sharedMesh;

        var filter = renderer.GetComponent<MeshFilter>();
        return filter != null ? filter.sharedMesh : null;
    }
}
