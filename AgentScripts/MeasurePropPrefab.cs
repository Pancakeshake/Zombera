using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Measures the prop prefabs a room palette draws on, so "is this the right kind of furniture for this
///     room?" is answered from the geometry rather than from a name.
/// </summary>
/// <remarks>
///     <para>
///     A PALETTE ENTRY IS A CHOICE OF ASSET, AND THE ASSET'S PROVENANCE IS NOT IN THE PALETTE. An entry
///     records a name, a guid and measured extents; it does not record which pack the prefab came from. So a
///     workbench from a garage pack and a dining table from a furniture pack are indistinguishable in the
///     asset file, and the only way to see the difference is to look at what each one measures and what it
///     inherits from.
///     </para>
///     <para>
///     Read only: every prefab is loaded from the asset database, nothing is instantiated into a scene.
///     </para>
/// </remarks>
public static class MeasurePropPrefab
{
    private static readonly string[] Folders =
    {
        "Assets/02_Shared/Prefabs/Props/Tables_0",
        "Assets/02_Shared/Prefabs/Props/Tables",
    };

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("PROP PREFABS - measured from the assets. 'base' is the prefab a variant inherits from.");
        sb.AppendLine();

        foreach (var folder in Folders)
        {
            sb.AppendLine(folder);

            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
            var paths = new System.Collections.Generic.List<string>(guids.Length);

            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(path) &&
                    path.EndsWith(".prefab", System.StringComparison.Ordinal))
                {
                    paths.Add(path);
                }
            }

            paths.Sort(System.StringComparer.Ordinal);

            // The full Tables folder holds 50 assets; show the first few plus anything the palettes name.
            var shown = 0;
            foreach (var path in paths)
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(path);
                var interesting = folder.EndsWith("Tables_0", System.StringComparison.Ordinal) ||
                                  name == "Table02" || name == "Table01";

                if (!interesting && shown >= 3)
                    continue;

                shown++;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                var source = PrefabUtility.GetCorrespondingObjectFromSource(prefab);
                var origin = source == null
                    ? "not a variant"
                    : "variant of " + source.name;

                var bounds = LocalBounds(prefab.transform);
                sb.AppendLine($"  {name,-28} {bounds.size.x,6:F3} x {bounds.size.y,6:F3} x " +
                              $"{bounds.size.z,6:F3} m   y[{bounds.min.y:F3}..{bounds.max.y:F3}]   {origin}");
            }

            if (paths.Count > shown)
                sb.AppendLine($"  ... and {paths.Count - shown} more");

            sb.AppendLine();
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
