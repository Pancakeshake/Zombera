using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Reports, for every module in the bathroom palette, WHICH WAY ITS FRONT FACES — measured from the one
///     part of each prop that cannot be symmetric.
/// </summary>
/// <remarks>
///     <para>
///     A prop's depth extents cannot answer this: a vanity is -0.251..+0.231, so its bounds are nearly
///     symmetric front-to-back and say nothing about which end is the drawer. Its DRAWER does, and a
///     toilet's SEAT does, because those parts sit on the front face only.
///     </para>
///     <para>
///     Markers are tried most-specific first, and the one used is printed, so a value can always be traced
///     back to the geometry it came from rather than to a guess.
///     </para>
/// </remarks>
public static class MeasurePropFronts
{
    private const string BathroomPalette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    /// <summary>Front-side parts, most specific first. A lid and a handle count: both sit on the front face.</summary>
    private static readonly string[] Markers = { "Drawer", "Seat", "Cover", "Lid", "Handle", "Knob", "Door" };

    public static string Run()
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(BathroomPalette);
        if (palette?.entries == null)
            return "no palette or no entries";

        var sb = new StringBuilder(2048);
        sb.AppendLine("module               minDepth  maxDepth   marker              localZ   front   flag");
        sb.AppendLine();

        foreach (var entry in palette.entries)
        {
            if (entry == null || string.IsNullOrEmpty(entry.prefabName))
                continue;

            var prefab = Load(entry);
            if (prefab == null)
            {
                sb.AppendLine($"{entry.prefabName,-20} no prefab for guid '{entry.guid}'");
                continue;
            }

            if (!TryMeasureFront(prefab, out var marker, out var localZ))
            {
                sb.AppendLine($"{entry.prefabName,-20} {entry.minDepth,8:F3} {entry.maxDepth,8:F3}  " +
                              $"{ "(no front part)",-20}       --   unknown   (leave as-is)");
                continue;
            }

            var negative = localZ < 0f;
            sb.AppendLine($"{entry.prefabName,-20} {entry.minDepth,8:F3} {entry.maxDepth,8:F3}  " +
                          $"{marker,-20} {localZ,7:F3}   {(negative ? "-Z" : "+Z"),-5}   " +
                          $"frontIsNegativeZ: {(negative ? 1 : 0)}");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static GameObject Load(RoomPropPaletteEntry entry)
    {
        if (string.IsNullOrEmpty(entry.guid))
            return null;

        var path = AssetDatabase.GUIDToAssetPath(entry.guid);
        return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    /// <summary>
    ///     The local Z of the most specific front-side part, in the PREFAB's own frame.
    /// </summary>
    private static bool TryMeasureFront(GameObject prefab, out string marker, out float localZ)
    {
        foreach (var token in Markers)
            foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
            {
                if (t == prefab.transform ||
                    t.name.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                marker = t.name;
                localZ = prefab.transform.InverseTransformPoint(t.position).z;
                return true;
            }

        marker = null;
        localZ = 0f;
        return false;
    }
}
