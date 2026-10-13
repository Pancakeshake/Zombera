using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Compares every palette entry's DECLARED extents against the geometry its prefab actually has.
/// </summary>
/// <remarks>
///     <para>
///     WHY THIS IS NEEDED. The placer seats a prop from its recorded run and depth extents, so a wrong record
///     is a wrong placement — and it is invisible in every clearance table, because the table measures the
///     geometry while the placer used the number. Measured: <c>BathTub06</c> is a symmetric 1.20 x 1.20 shower
///     tray but is recorded as spanning -0.512..+0.688 in both axes, 0.088 m off centre, which seats it
///     0.126 m through the wall on 2 of every 8 seeds.
///     </para>
///     <para>
///     IT ALSO MEASURES THE CHILDREN. A basin is placed at its parent vanity's PIVOT rather than from its own
///     geometry, and a vanity's pivot is not its centre, so a deep basin ends up inside the wall. The child
///     rows below say how deep each child really is and where its own pivot sits.
///     </para>
///     <para>
///     READ-ONLY: prefab assets are measured, never instantiated into a scene, and nothing is written back.
///     </para>
/// </remarks>
public static class AuditPaletteExtents
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    /// <summary>Past this a recorded extent is not a rounding difference.</summary>
    private const float Tolerance = 0.005f;

    public static string Run()
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return "no palette at " + PalettePath;

        var sb = new StringBuilder(4096);
        sb.AppendLine("DECLARED vs MEASURED - run is local X, depth is local Z, in the prefab's own frame");
        sb.AppendLine("entry                  declared run        measured run      declared depth      measured depth   verdict");

        var wrong = 0;
        var missing = 0;

        foreach (var entry in palette.entries)
        {
            var prefab = RoomPropPlacementTool.ResolveProp(palette, entry.prefabName, entry.guid);
            if (prefab == null)
            {
                missing++;
                sb.AppendLine($"{entry.prefabName,-22} MISSING PREFAB");
                continue;
            }

            if (!TryLocalBounds(prefab, out var b))
            {
                missing++;
                sb.AppendLine($"{entry.prefabName,-22} no renderers");
                continue;
            }

            var runOk = Near(entry.minAlongRun, b.min.x) && Near(entry.maxAlongRun, b.max.x);
            var depthOk = Near(entry.minDepth, b.min.z) && Near(entry.maxDepth, b.max.z);
            if (!runOk || !depthOk)
                wrong++;

            sb.AppendLine($"{entry.prefabName,-22} " +
                          $"[{entry.minAlongRun,6:F3}..{entry.maxAlongRun,6:F3}] " +
                          $"[{b.min.x,6:F3}..{b.max.x,6:F3}]   " +
                          $"[{entry.minDepth,6:F3}..{entry.maxDepth,6:F3}] " +
                          $"[{b.min.z,6:F3}..{b.max.z,6:F3}]   " +
                          $"{(runOk && depthOk ? "ok" : $"{(runOk ? string.Empty : "RUN ")}{(depthOk ? string.Empty : "DEPTH ")}WRONG")}");
        }

        sb.AppendLine();
        sb.AppendLine("children - placed at their PARENT'S PIVOT, so their own pivot offset is what decides");
        sb.AppendLine("child                  parent                 own depth z         own run x        pivot offset from parent");

        var seen = new HashSet<string>();
        foreach (var child in palette.children)
        {
            if (string.IsNullOrEmpty(child.prefabName) || !seen.Add(child.prefabName))
                continue;

            var prefab = RoomPropPlacementTool.ResolveProp(palette, child.prefabName, null);
            if (prefab == null || !TryLocalBounds(prefab, out var b))
            {
                sb.AppendLine($"{child.prefabName,-22} MISSING");
                continue;
            }

            var parent = RoomPropPlacementTool.ResolveProp(palette, child.parentPrefab, null);
            var parentNote = "unknown";
            if (parent != null && TryLocalBounds(parent, out var pb))
                parentNote = $"parent z[{pb.min.z:F3}..{pb.max.z:F3}] centre {(pb.min.z + pb.max.z) * 0.5f:F3}";

            sb.AppendLine($"{child.prefabName,-22} {child.parentPrefab,-22} " +
                          $"[{b.min.z,6:F3}..{b.max.z,6:F3}] [{b.min.x,6:F3}..{b.max.x,6:F3}]   {parentNote}");
        }

        sb.AppendLine();
        sb.AppendLine($"{wrong} entr(ies) with a wrong extent, {missing} unreadable. " +
                      $"Tolerance {Tolerance:F3} m.");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static bool Near(float a, float b) => Mathf.Abs(a - b) <= Tolerance;

    /// <summary>The aggregate renderer bounds of a prefab, in the prefab's OWN frame.</summary>
    private static bool TryLocalBounds(GameObject prefab, out Bounds bounds)
    {
        bounds = default;
        var renderers = prefab.GetComponentsInChildren<Renderer>(true);
        var toLocal = prefab.transform.worldToLocalMatrix;
        var count = 0;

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
            bounds = count == 0 ? local : Encapsulate(bounds, local);
            count++;
        }

        return count > 0;
    }

    private static Bounds Encapsulate(in Bounds a, in Bounds b)
    {
        var result = a;
        result.Encapsulate(b);
        return result;
    }
}
