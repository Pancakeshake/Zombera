using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Measures a prop prefab's own geometry relative to its pivot, at identity. This is the ground truth
///     for "where does the bottom of the prop sit" — everything the placer derives about floor seating comes
///     from it, and a wrong value here floats or sinks every prop.
/// </summary>
public static class DiagPropLocalBounds
{
    private const string Props = "Assets/02_Shared/Prefabs/Props/Bathroom/";

    public static string Run()
    {
        var sb = new StringBuilder(2048);
        sb.AppendLine("prefab               local min.y   max.y   min.x   max.x   min.z   max.z");

        string[] names =
        {
            "BathTub03", "BathTub06", "Toilet02", "BathroomVanity01",
            "TowelHanger03", "TissueHanger01",
        };

        foreach (var name in names)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Props + name + ".prefab");
            if (prefab == null)
            {
                sb.AppendLine($"{name,-20} (missing)");
                continue;
            }

            var inst = Object.Instantiate(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            try
            {
                var toLocal = inst.transform.worldToLocalMatrix;
                var any = false;
                var b = new Bounds();

                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    var w = r.bounds;
                    var p0 = toLocal.MultiplyPoint3x4(w.center - w.extents);
                    var p1 = toLocal.MultiplyPoint3x4(w.center + w.extents);
                    var local = new Bounds(p0, Vector3.zero);
                    local.Encapsulate(p1);

                    if (!any) { b = local; any = true; }
                    else b.Encapsulate(local);
                }

                if (!any)
                {
                    sb.AppendLine($"{name,-20} (no renderers)");
                    continue;
                }

                sb.AppendLine($"{name,-20} {b.min.y,9:F3} {b.max.y,7:F3} {b.min.x,7:F3} " +
                              $"{b.max.x,7:F3} {b.min.z,7:F3} {b.max.z,7:F3}");
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        sb.AppendLine();
        sb.AppendLine("A prop sits ON the floor when its pivot is placed at floorY - min.y.");
        sb.AppendLine("A prop is wall-backed when its back edge (min.z) is placed 0.02 off the wall face.");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
