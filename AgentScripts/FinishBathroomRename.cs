// Finishes the bathroom pass: resolves the two prefabs left on temporary names by a size-and-colour collision,
// points the palette at whatever they end up called, and then RE-MEASURES the repaired tissue hangers so the
// origin repair is proven rather than assumed.
//
// The temp names exist because two pairs of props measure to the same `{Kind}_{X}x{Z}x{Y}_{Colour}` — they differ
// by less than a centimetre. A collision cannot be fixed by re-measuring it: the second one gets `_b`, meaning
// "the other prop of this size and colour", and its palette entry is rewritten to match.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class FinishBathroomRename
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/bathroom-finish.txt";

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine("== BATHROOM RENAME — FINISH ==");
        sb.AppendLine();

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("!! no palette"));
            return sb.ToString();
        }

        // ── 1. THE TWO STRANDED PREFABS ───────────────────────────────────────────────────────────────────────
        var stranded = 0;
        var disambiguated = 0;

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!Path.GetFileNameWithoutExtension(path).StartsWith("__bath_", System.StringComparison.Ordinal))
                continue;

            stranded++;

            // The palette already holds the name this prefab was meant to get — it was synced BY GUID, so it does
            // not care that the file rename failed. Read the intent from there rather than re-deriving it.
            var entry = EntryFor(palette, guid);
            if (entry == null)
            {
                sb.AppendLine($"!! {path}: no palette entry, cannot recover its intended name");
                continue;
            }

            var wanted = entry.prefabName;
            if (File.Exists($"{Folder}/{wanted}.prefab"))
            {
                wanted += "_b";
                disambiguated++;
            }

            var error = AssetDatabase.RenameAsset(path, wanted);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {path} -> {wanted}: {error}");
                continue;
            }

            sb.AppendLine($"{Path.GetFileName(path)} -> {wanted}");
            entry.prefabName = wanted;
        }

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        sb.AppendLine($"stranded prefabs resolved: {stranded} (disambiguated with _b: {disambiguated})");
        sb.AppendLine();

        // ── 2. PROOF THE ORIGIN REPAIR LANDED ─────────────────────────────────────────────────────────────────
        sb.AppendLine("tissue hangers, geometry centre distance from pivot:");
        var far = 0;

        foreach (var guid in AssetDatabase.FindAssets("TissueHanger t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var bounds = Measure(prefab);
            var distance = bounds.center.magnitude;
            if (distance > 1f)
                far++;

            sb.AppendLine($"    {Path.GetFileNameWithoutExtension(path),-36} {distance,7:F3} m" +
                          $"   min=({bounds.min.x:F3},{bounds.min.y:F3},{bounds.min.z:F3})" +
                          $" max=({bounds.max.x:F3},{bounds.max.y:F3},{bounds.max.z:F3})");
        }

        sb.AppendLine($"    hangers still more than 1 m from their pivot: {far}");
        sb.AppendLine();

        // ── 3. AND THAT NOTHING IN THE PALETTE IS UNRESOLVABLE ────────────────────────────────────────────────
        var unresolved = 0;
        foreach (var entry in palette.entries)
        {
            if (entry == null || !entry.enabled)
                continue;

            if (RoomPropPlacementTool.ResolveProp(palette, entry.prefabName, entry.guid) != null)
                continue;

            unresolved++;
            sb.AppendLine($"    MISSING {entry.prefabName}");
        }

        sb.AppendLine($"palette entries enabled but unresolvable: {unresolved}");
        sb.AppendLine($"prefabs in folder: " +
                      $"{AssetDatabase.FindAssets("t:Prefab", new[] { Folder }).Length}");

        Write(sb);
        return sb.ToString();
    }

    private static RoomPropPaletteEntry EntryFor(RoomPropPalette palette, string guid)
    {
        foreach (var entry in palette.entries)
            if (entry != null && entry.guid == guid)
                return entry;

        return null;
    }

    /// <summary>The prefab's geometry in its ROOT's local space.</summary>
    private static Bounds Measure(GameObject prefab)
    {
        var has = false;
        var total = new Bounds();

        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            var matrix = prefab.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
            var local = renderer.localBounds;

            var centre = matrix.MultiplyPoint3x4(local.center);
            var extents = local.extents;
            var size = new Vector3(
                AbsAxis(matrix, extents, 0),
                AbsAxis(matrix, extents, 1),
                AbsAxis(matrix, extents, 2));

            var box = new Bounds(centre, size * 2f);
            if (!has)
            {
                total = box;
                has = true;
            }
            else
            {
                total.Encapsulate(box);
            }
        }

        return total;
    }

    private static float AbsAxis(Matrix4x4 matrix, Vector3 extents, int axis)
    {
        var x = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
        var y = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
        var z = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));
        return Mathf.Abs(x[axis]) + Mathf.Abs(y[axis]) + Mathf.Abs(z[axis]);
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
