using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Settles whether the basin seat height the catalog authors is the height the geometry needs.
/// </summary>
/// <remarks>
///     <para>
///     THE BASIN IS NOT A CHILD OF THE VANITY. Measured from the prefab assets: <c>WashBasin05</c> is its own
///     prefab whose root holds <c>WashBasin05_model</c> and the faucet, and <c>BathroomVanity05</c> contains
///     no basin at all. So the placer instantiates two independent objects from two catalog entries, and the
///     height in <c>BathroomModuleCatalog.TryGetBasinFor</c> is the ONLY thing joining them.
///     </para>
///     <para>
///     That makes a few millimetres of overlap a real placement question rather than a prefab artefact: the
///     vanity's top surface is a measured number, and the basin's bottom sits at the mounted height plus
///     whatever its own model is offset by. The two agree only if the catalog's value is right.
///     </para>
/// </remarks>
public static class ProbeBasinSeat
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props/Bathroom";

    public static string Run()
    {
        var sb = new StringBuilder(2048);
        sb.AppendLine("BASIN SEAT - measured from the prefab assets in their OWN frames.");
        sb.AppendLine("For each catalog pair: the vanity's top surface, the basin's own bottom offset, and");
        sb.AppendLine("the height the catalog mounts it at. bottom = mount + offset; it should equal the top.");
        sb.AppendLine();

        Check(sb, "BathroomVanity03", "WashBasin03", 0.80f);
        Check(sb, "BathroomVanity05", "WashBasin05", 0.89f);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Check(StringBuilder sb, string vanity, string basin, float mount)
    {
        var vanityPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{vanity}.prefab");
        var basinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{basin}.prefab");

        if (vanityPrefab == null || basinPrefab == null)
        {
            sb.AppendLine($"{vanity} / {basin}: prefab not found");
            return;
        }

        // In each prefab's OWN local space: the vanity root is the placement pivot, and so is the basin's.
        var vanityTop = LocalBounds(vanityPrefab.transform).max.y;
        var basinBounds = LocalBounds(basinPrefab.transform);
        var basinBottom = basinBounds.min.y;
        var bottomAtMount = mount + basinBottom;

        sb.AppendLine($"{vanity} / {basin}");
        sb.AppendLine($"    vanity top (local y)        = {vanityTop,8:F4}");
        sb.AppendLine($"    basin model local y range   = [{basinBounds.min.y:F4}..{basinBounds.max.y:F4}]");
        sb.AppendLine($"    catalog mounts the basin at = {mount,8:F4}");
        sb.AppendLine($"    -> basin bottom lands at    = {bottomAtMount,8:F4}");
        sb.AppendLine($"    -> against the vanity top   = {bottomAtMount - vanityTop,+8:F4} m " +
                      (Mathf.Abs(bottomAtMount - vanityTop) <= 0.001f
                          ? "SEATED"
                          : bottomAtMount < vanityTop
                              ? "SUNK into the vanity top by that much"
                              : "FLOATING above the vanity top by that much"));
        sb.AppendLine();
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

            // The renderer's world bounds corners, brought into the root's local frame.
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
