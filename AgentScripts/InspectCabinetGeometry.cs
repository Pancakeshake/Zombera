using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Read-only geometry probe for the two kitchen cabinet variants. Reports the direct-child
///     hierarchy, the combined renderer bounds expressed in ROOT LOCAL space, and any existing
///     SnapSocket children, so socket planes can be chosen from measured numbers rather than guessed.
///
///     Writes artifacts/cabinet-geometry.txt and returns it.
/// </summary>
public static class InspectCabinetGeometry
{
    private const string OutFile = "artifacts/cabinet-geometry.txt";

    private static readonly string[] Paths =
    {
        "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetA01 Variant.prefab",
        "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetA02 Variant.prefab",
    };

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        foreach (var path in Paths)
        {
            sb.AppendLine("=== " + path);

            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null)
            {
                sb.AppendLine("  !! not found");
                continue;
            }

            var root = go.transform;
            sb.AppendLine($"  root.name={root.name} localPos={V(root.localPosition)} " +
                          $"localRot={root.localRotation.eulerAngles} localScale={V(root.localScale)}");
            sb.AppendLine($"  childCount={root.childCount}");

            for (var i = 0; i < root.childCount; i++)
            {
                var c = root.GetChild(i);
                var rends = c.GetComponentsInChildren<Renderer>(true).Length;
                sb.AppendLine($"    [{i}] {c.name}  localPos={V(c.localPosition)} scale={V(c.localScale)} " +
                              $"renderers={rends}");
            }

            ReportSockets(sb, root);
            ReportBounds(sb, root);
            sb.AppendLine();
        }

        System.IO.Directory.CreateDirectory("artifacts");
        System.IO.File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    private static void ReportSockets(StringBuilder sb, Transform root)
    {
        var names = new[] { "SnapSocket_Left", "SnapSocket_Right" };
        foreach (var n in names)
        {
            var t = root.Find(n);
            sb.AppendLine(t == null
                ? $"  socket {n}: ABSENT"
                : $"  socket {n}: present localPos={V(t.localPosition)}");
        }
    }

    /// <summary>
    ///     Renderer bounds are world-space/AABB, so a prefab with a rotated or scaled child reports
    ///     useless numbers. This walks every renderer's local bounds corners through the renderer's
    ///     own transform into ROOT LOCAL space, which is the space sockets live in.
    /// </summary>
    private static void ReportBounds(StringBuilder sb, Transform root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            sb.AppendLine("  renderers: NONE");
            return;
        }

        var toRoot = root.worldToLocalMatrix;
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        var any = false;

        foreach (var r in renderers)
        {
            var b = r.localBounds;
            var m = toRoot * r.transform.localToWorldMatrix;
            for (var i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? b.min.x : b.max.x,
                    (i & 2) == 0 ? b.min.y : b.max.y,
                    (i & 4) == 0 ? b.min.z : b.max.z);
                var p = m.MultiplyPoint3x4(corner);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                any = true;
            }
        }

        if (!any)
        {
            sb.AppendLine("  bounds: EMPTY");
            return;
        }

        var size = max - min;
        sb.AppendLine($"  renderers={renderers.Length}");
        sb.AppendLine($"  localBounds min={V(min)} max={V(max)}");
        sb.AppendLine($"  localBounds size={V(size)}  (W={size.x:F4} H={size.y:F4} D={size.z:F4})");
        sb.AppendLine($"  halfWidth={size.x * 0.5f:F4} centre={V((min + max) * 0.5f)}");
        sb.AppendLine($"  sidePlaneLeftX={min.x:F4} sidePlaneRightX={max.x:F4}");
    }

    private static string V(Vector3 v) => $"({v.x:F4}, {v.y:F4}, {v.z:F4})";
}
