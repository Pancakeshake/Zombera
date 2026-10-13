using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Prints where each authored bathroom layout's furniture sits in the LAYOUT'S OWN frame.
/// </summary>
/// <remarks>
///     <para>
///     THIS SETTLES THE STAMP ANCHOR. <c>RoomLayoutFitter.ResolveStampPose</c> anchors a stamp at the room
///     rectangle's CENTROID, which is only correct if the layout is authored CENTRED on its pivot. A layout
///     authored from its min corner lands half a room away — measured, BathroomLayout_C's toilet came out
///     1.5 m outside a 3 m wide room, which is exactly half that room's width.
///     </para>
///     <para>
///     Read in the layout's LOCAL frame, so the answer is about the asset rather than about any building it
///     was stamped into: a prefab authored at a non-zero position would otherwise report that position as if
///     it were the furniture's layout.
///     </para>
/// </remarks>
public static class ProbeLayoutAnchors
{
    private static readonly string[] Layouts =
    {
        "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/3x3/BathroomLayout_A.prefab",
        "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/3x3/BathroomLayout_B.prefab",
        "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/3x6/BathroomLayout_C.prefab",
    };

    public static string Run()
    {
        var sb = new StringBuilder(2048);

        foreach (var path in Layouts)
            Append(sb, path);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, string path)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        sb.AppendLine();
        sb.AppendLine($"=== {System.IO.Path.GetFileNameWithoutExtension(path)}");

        if (prefab == null)
        {
            sb.AppendLine("  MISSING");
            return;
        }

        sb.AppendLine($"  root position={prefab.transform.position} rotation={prefab.transform.eulerAngles} " +
                      $"scale={prefab.transform.localScale}");

        if (!TryLocalBounds(prefab.transform, out var bounds, out var meshes))
        {
            sb.AppendLine("  no renderers");
            return;
        }

        sb.AppendLine($"  {meshes} mesh(es), bounds in the LAYOUT'S OWN frame {bounds.size} " +
                      $"centred at ({bounds.center.x:F3}, {bounds.center.z:F3})");
        sb.AppendLine($"    x=[{bounds.min.x:F3}..{bounds.max.x:F3}]  z=[{bounds.min.z:F3}..{bounds.max.z:F3}]  " +
                      $"footprint {bounds.size.x:F2} x {bounds.size.z:F2} m");

        foreach (Transform child in prefab.transform)
        {
            if (!TryLocalBounds(child, out var childBounds, out _))
                continue;

            sb.AppendLine($"    {child.name,-22} x=[{childBounds.min.x:F2}..{childBounds.max.x:F2}] " +
                          $"z=[{childBounds.min.z:F2}..{childBounds.max.z:F2}]");
        }
    }

    /// <summary>The aggregate renderer bounds of a subtree, expressed in <paramref name="frame"/>'s space.</summary>
    private static bool TryLocalBounds(Transform frame, out Bounds bounds, out int meshes)
    {
        bounds = default;
        meshes = 0;
        var toLocal = frame.worldToLocalMatrix;

        var renderers = frame.GetComponentsInChildren<Renderer>(true);
        for (var i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;

            var world = r.bounds;
            var centre = toLocal.MultiplyPoint3x4(world.center);
            var half = world.extents;
            var extents = new Vector3(
                Mathf.Abs(toLocal.m00) * half.x + Mathf.Abs(toLocal.m01) * half.y + Mathf.Abs(toLocal.m02) * half.z,
                Mathf.Abs(toLocal.m10) * half.x + Mathf.Abs(toLocal.m11) * half.y + Mathf.Abs(toLocal.m12) * half.z,
                Mathf.Abs(toLocal.m20) * half.x + Mathf.Abs(toLocal.m21) * half.y + Mathf.Abs(toLocal.m22) * half.z);

            var local = new Bounds(centre, extents * 2f);
            if (meshes == 0)
                bounds = local;
            else
                bounds.Encapsulate(local);

            meshes++;
        }

        return meshes > 0;
    }
}
