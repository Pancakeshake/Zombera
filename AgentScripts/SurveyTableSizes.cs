using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Ranks the furniture tables in the residential set by how well they sit against a hallway wall.
/// </summary>
/// <remarks>
///     <para>
///     A WALL-BACKED PROP MUST BE WIDER THAN IT IS DEEP. The placer seats a wall-backed fixture with its run
///     along the wall and its depth across it, so a piece whose footprint is square — or deeper than it is
///     wide — either wastes the run or sticks into the corridor. The values a palette entry actually needs
///     are these extents, so they are measured here rather than guessed from the asset name.
///     </para>
///     <para>
///     Read only: loaded from the asset database, nothing instantiated.
///     </para>
/// </remarks>
public static class SurveyTableSizes
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props/Tables";

    /// <summary>The table the hallway palette currently draws on, for comparison.</summary>
    private const string Incumbent = "Assets/02_Shared/Prefabs/Props/Tables_0/Table02_URP Variant.prefab";

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine("RESIDENTIAL TABLES by footprint - a wall-backed piece wants run > depth.");
        sb.AppendLine("  name          run(X)  depth(Z)  height   run/depth");

        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Folder });
        var paths = new List<string>(guids.Length);

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab", System.StringComparison.Ordinal))
                paths.Add(path);
        }

        paths.Sort(System.StringComparer.Ordinal);

        var ranked = new List<(string Name, Vector3 Size, float Ratio)>(paths.Count);

        foreach (var path in paths)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var size = LocalBounds(prefab.transform).size;
            ranked.Add((System.IO.Path.GetFileNameWithoutExtension(path), size,
                size.z > 0.0001f ? size.x / size.z : 0f));
        }

        ranked.Sort((a, b) => b.Ratio.CompareTo(a.Ratio));

        foreach (var (name, size, ratio) in ranked)
            sb.AppendLine($"  {name,-12} {size.x,7:F3} {size.z,8:F3} {size.y,8:F3}   {ratio,7:F2}" +
                          (ratio >= 1.4f ? "   <- suits a wall" : string.Empty));

        var incumbent = AssetDatabase.LoadAssetAtPath<GameObject>(Incumbent);
        if (incumbent != null)
        {
            var size = LocalBounds(incumbent.transform).size;
            sb.AppendLine();
            sb.AppendLine($"  CURRENT HALLWAY PICK (garage workbench Table02_URP Variant)");
            sb.AppendLine($"    {size.x:F3} x {size.z:F3} x {size.y:F3} m   run/depth " +
                          $"{(size.z > 0.0001f ? size.x / size.z : 0f):F2}");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>Bounds of a prefab in its own root's local space, ignoring particles and lines.</summary>
    private static Bounds LocalBounds(Transform root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        var bounds = new Bounds();
        var first = true;
        var inverse = root.worldToLocalMatrix;

        foreach (var r in renderers)
        {
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;

            var b = r.bounds;
            var min = b.min;
            var max = b.max;

            for (var corner = 0; corner < 8; corner++)
            {
                var p = new Vector3(
                    (corner & 1) == 0 ? min.x : max.x,
                    (corner & 2) == 0 ? min.y : max.y,
                    (corner & 4) == 0 ? min.z : max.z);

                var local = inverse.MultiplyPoint3x4(p);

                if (first)
                {
                    bounds = new Bounds(local, Vector3.zero);
                    first = false;
                }
                else
                {
                    bounds.Encapsulate(local);
                }
            }
        }

        return bounds;
    }
}
