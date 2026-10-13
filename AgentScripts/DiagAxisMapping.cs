using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Establishes, by measurement, which LOCAL axis of a prop maps to which WORLD axis once the placer
///     yaws it onto a wall. Prints the local-frame extents and the world-frame AABB side by side, so the
///     mapping can be read off instead of derived — this is the fact the depth/run permutation depends on.
/// </summary>
public static class DiagAxisMapping
{
    private const string Props = "Assets/02_Shared/Prefabs/Props/Bathroom/";

    public static string Run()
    {
        var sb = new StringBuilder(2048);

        foreach (var name in new[] { "Toilet02", "BathroomVanity01", "BathTub06" })
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Props + name + ".prefab");
            if (prefab == null)
                continue;

            sb.AppendLine($"=== {name} ===");

            // Local extents, measured in the prefab's own frame.
            var inst = Object.Instantiate(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var toLocal = inst.transform.worldToLocalMatrix;
            var local = UnionLocal(inst.transform, toLocal);
            sb.AppendLine($"  LOCAL  x=[{local.min.x:F3}..{local.max.x:F3}] " +
                          $"z=[{local.min.z:F3}..{local.max.z:F3}]");
            Object.DestroyImmediate(inst);

            // Now the same prefab yawed 90, which is what a +X wall run applies.
            inst = Object.Instantiate(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 90f, 0f));
            var world = UnionWorld(inst.transform);
            sb.AppendLine($"  yaw90  WORLD x=[{world.min.x:F3}..{world.max.x:F3}] " +
                          $"z=[{world.min.z:F3}..{world.max.z:F3}]");

            var localXSpan = local.max.x - local.min.x;
            var localZSpan = local.max.z - local.min.z;
            var worldXSpan = world.max.x - world.min.x;
            var worldZSpan = world.max.z - world.min.z;

            sb.AppendLine($"  spans  localX={localXSpan:F3} localZ={localZSpan:F3}  ->  " +
                          $"worldX={worldXSpan:F3} worldZ={worldZSpan:F3}");
            sb.AppendLine($"  so at yaw 90: worldX comes from " +
                          $"{(Mathf.Abs(worldXSpan - localXSpan) < 0.01f ? "localX" : "localZ")}" +
                          $", worldZ comes from " +
                          $"{(Mathf.Abs(worldZSpan - localXSpan) < 0.01f ? "localX" : "localZ")}");
            sb.AppendLine();
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static Bounds UnionWorld(Transform root)
    {
        var any = false;
        var b = new Bounds();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }

        return b;
    }

    private static Bounds UnionLocal(Transform root, Matrix4x4 toLocal)
    {
        var any = false;
        var b = new Bounds();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            var w = r.bounds;
            var p0 = toLocal.MultiplyPoint3x4(w.center - w.extents);
            var p1 = toLocal.MultiplyPoint3x4(w.center + w.extents);
            var local = new Bounds(p0, Vector3.zero);
            local.Encapsulate(p1);

            if (!any) { b = local; any = true; }
            else b.Encapsulate(local);
        }

        return b;
    }
}
