using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Measures a hand-authored layout prefab: what is in it, where each piece sits, and how it stands.
/// </summary>
/// <remarks>
///     <para>
///     A REFERENCE LAYOUT IS THE SPECIFICATION. The placer's rules were all inferred from a bathroom layout
///     before, and every one of them that was reasoned about instead of measured turned out wrong — the yaw
///     convention, the front datum, the wall side. This reads the arrangement instead: positions in the
///     layout's own frame, heights off its floor, and which pieces sit at the same depth, because that is what
///     says whether a kitchen is a RUN of counters or a scatter of individual props.
///     </para>
///     <para>
///     Read from the prefab asset in place — nothing is instantiated, so it touches no scene.
///     </para>
/// </remarks>
public static class MeasureReferenceLayout
{
    private const string Path = "Assets/02_Shared/Prefabs/Prop_Placement/Kitchen/KitchenLayout1.prefab";

    public static string Run()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Path);
        if (prefab == null)
            return "no prefab at " + Path;

        var sb = new StringBuilder(8192);
        var root = prefab.transform;

        // The layout's own footprint, which is the room it was authored for.
        var overall = new Bounds();
        var any = false;
        var renderers = prefab.GetComponentsInChildren<Renderer>(true);

        for (var i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;

            if (!any)
            {
                overall = r.bounds;
                any = true;
            }
            else
            {
                overall.Encapsulate(r.bounds);
            }
        }

        sb.AppendLine($"REFERENCE '{prefab.name}'   {renderers.Length} renderer(s)");
        if (any)
            sb.AppendLine($"  footprint x=[{overall.min.x:F3}..{overall.max.x:F3}] " +
                          $"z=[{overall.min.z:F3}..{overall.max.z:F3}]  " +
                          $"({overall.size.x:F2} x {overall.size.z:F2} m)  " +
                          $"heights y=[{overall.min.y:F3}..{overall.max.y:F3}]");
        sb.AppendLine($"  root position={root.position} rotation={root.eulerAngles.y:F1}");

        // Every distinct placeable piece: a direct child, or the deepest ancestor that is one object.
        sb.AppendLine();
        sb.AppendLine("pieces (position is in the layout's frame; height is off the layout's floor)");
        sb.AppendLine("  name                          pos (x, y, z)            yaw   size (x, y, z)      kind");

        var seen = new HashSet<Transform>();
        for (var i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;

            // The piece is the highest ancestor below the layout root, so a multi-mesh prop counts once.
            var piece = r.transform;
            while (piece.parent != null && piece.parent != root)
                piece = piece.parent;

            if (!seen.Add(piece))
                continue;

            var local = root.InverseTransformPoint(piece.position);
            var bounds = new Bounds();
            var first = true;
            foreach (var r2 in piece.GetComponentsInChildren<Renderer>(true))
            {
                if (first)
                {
                    bounds = r2.bounds;
                    first = false;
                }
                else
                {
                    bounds.Encapsulate(r2.bounds);
                }
            }

            var kind = bounds.min.y - overall.min.y > 0.9f ? "WALL" :
                bounds.size.y > 0.9f ? "TALL" : "floor";

            sb.AppendLine($"  {piece.name,-28} ({local.x,6:F2},{local.y,6:F2},{local.z,6:F2})  " +
                          $"{piece.eulerAngles.y,5:F0}  " +
                          $"({bounds.size.x,5:F2},{bounds.size.y,5:F2},{bounds.size.z,5:F2})  {kind}");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
