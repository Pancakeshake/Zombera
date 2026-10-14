// Renames every bed in the Bedroom props folder to a name that STATES ITS KIND AND ITS SIZE.
//
// WHY MEASUREMENT AND NOT THE EXISTING NAMES. The folder's names do not describe the beds and two of them are
// actively wrong: `Single_bed02`, `Single_bed04` and `Single_bed06` measure 1.80-1.88 m across and are DOUBLE
// beds, while `Bed09`-`Bed19` measure 1.37-1.50 m and are singles. So the kind is derived from the geometry —
// which is also the only thing a placement tool cares about — and the name is rebuilt from it.
//
// THE NAME CARRIES THE FOOTPRINT IN CENTIMETRES, in the order the bounds are measured: X x Z x Y. That is the
// whole point of the exercise: an AI reading `Bed_Single_121x222x105` knows the kind and the exact world box
// without opening the prefab, and knows that its length runs along Z. `Bed_Makeshift_284x118x61` says the
// opposite — its length runs along X — purely from which number is larger.
//
// The prefab ASSET and its ROOT GAMEOBJECT are both renamed, so the Project window, the Hierarchy and every
// scene instance agree. GUIDs are preserved (`RenameAsset`, not delete-and-recreate), which is what keeps the
// Bedroom palette's references intact; its stored `prefabName` strings are updated to match.
//
// DRY RUN BY DEFAULT. Set Apply to true to write.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RenameBeds
{
    private const bool Apply = true;

    private const string BedroomFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/bed-rename.txt";

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        sb.AppendLine(Apply ? "== BED RENAME — APPLYING ==" : "== BED RENAME — DRY RUN ==");
        sb.AppendLine();

        var beds = new List<Bed>(64);
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { BedroomFolder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            // BEDS ONLY. The folder also holds 50 closets and 50 drawers, which this must not touch.
            if (name.StartsWith("Closet", System.StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Drawer", System.StringComparison.OrdinalIgnoreCase))
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var box = Bounds(prefab);
            beds.Add(new Bed
            {
                Guid = guid,
                Path = path,
                Old = name,
                Kind = KindOf(box),
                X = Mathf.RoundToInt(box.size.x * 100f),
                Z = Mathf.RoundToInt(box.size.z * 100f),
                Y = Mathf.RoundToInt(box.size.y * 100f),
            });
        }

        // Size order inside each kind, so the list reads smallest to largest and the suffixes are stable. The old
        // name is the final tiebreaker because `List.Sort` is not stable and three identical bunks would otherwise
        // take their suffixes in an arbitrary order that changes between runs.
        beds.Sort((a, b) =>
        {
            var byKind = string.CompareOrdinal(a.Kind, b.Kind);
            if (byKind != 0) return byKind;

            var byX = a.X.CompareTo(b.X);
            if (byX != 0) return byX;

            var byZ = a.Z.CompareTo(b.Z);
            if (byZ != 0) return byZ;

            var byY = a.Y.CompareTo(b.Y);
            return byY != 0 ? byY : string.CompareOrdinal(a.Old, b.Old);
        });

        // ── UNIQUE NAMES: the same box in two models is two beds, so the second gets a suffix ─────────────
        var used = new Dictionary<string, int>(64);
        foreach (var bed in beds)
        {
            var stem = $"{bed.Kind}_{bed.X}x{bed.Z}x{bed.Y}";
            used.TryGetValue(stem, out var seen);
            used[stem] = seen + 1;
            bed.New = seen == 0 ? stem : $"{stem}_{seen + 1}";
        }

        sb.AppendLine($"{"old name",-22} {"new name",-32} kind");
        sb.AppendLine(new string('-', 78));
        foreach (var bed in beds)
            sb.AppendLine($"{bed.Old,-22} {bed.New,-32} {bed.Kind}");

        sb.AppendLine();
        var kinds = new Dictionary<string, int>(12);
        foreach (var bed in beds)
        {
            kinds.TryGetValue(bed.Kind, out var n);
            kinds[bed.Kind] = n + 1;
        }

        foreach (var pair in kinds)
            sb.AppendLine($"  {pair.Key,-14} {pair.Value}");

        if (!Apply)
        {
            sb.AppendLine();
            sb.AppendLine("DRY RUN — nothing written. Set Apply = true to rename.");
            Write(sb);
            return sb.ToString();
        }

        // ── THE ASSET, THEN ITS ROOT GAMEOBJECT ───────────────────────────────────────────────────────────
        var renamed = 0;
        foreach (var bed in beds)
        {
            // The root inside the prefab carries the asset's old name; rename it first, at the old path.
            var contents = PrefabUtility.LoadPrefabContents(bed.Path);
            if (contents != null)
            {
                contents.name = bed.New;
                PrefabUtility.SaveAsPrefabAsset(contents, bed.Path);
                PrefabUtility.UnloadPrefabContents(contents);
            }

            var error = AssetDatabase.RenameAsset(bed.Path, bed.New);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {bed.Old} -> {bed.New}: {error}");
                continue;
            }

            renamed++;
            bed.Path = $"{BedroomFolder}/{bed.New}.prefab";
        }

        AssetDatabase.Refresh();
        sb.AppendLine();
        sb.AppendLine($"renamed {renamed} of {beds.Count} bed prefab(s)");

        // ── THE PALETTE'S STORED NAMES ────────────────────────────────────────────────────────────────────
        // GUIDs survive a rename, so the palette still RESOLVES every bed. Its `prefabName` is a fallback for the
        // case where a GUID lookup fails, and leaving it pointing at a file that no longer exists would make that
        // fallback silently useless.
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            sb.AppendLine($"!! no palette at {PalettePath} — its prefabName fields are untouched");
        }
        else
        {
            var byGuid = new Dictionary<string, string>(64);
            foreach (var bed in beds)
                byGuid[bed.Guid] = bed.New;

            var updated = 0;
            foreach (var entry in palette.entries)
            {
                if (entry.guid == null || !byGuid.TryGetValue(entry.guid, out var fresh))
                    continue;

                if (entry.prefabName == fresh)
                    continue;

                sb.AppendLine($"  palette: '{entry.prefabName}' -> '{fresh}'");
                entry.prefabName = fresh;
                updated++;
            }

            if (updated > 0)
            {
                EditorUtility.SetDirty(palette);
                AssetDatabase.SaveAssetIfDirty(palette);
            }

            sb.AppendLine($"palette entries updated: {updated} of {palette.entries.Count}");
        }

        Write(sb);
        return sb.ToString();
    }

    /// <summary>
    ///     Which sort of bed a measured box is.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE ORDER OF THESE TESTS IS THE CLASSIFICATION, and two of them have already been wrong once. Each
    ///     threshold sits in a gap the measurements leave, so no bed is near a boundary: the largest cot is 1.60 m
    ///     across against the next kind's 2.24, the shortest framed bed stands 2.33 m against a bunk's 1.69, and the
    ///     widest single is 1.50 m against the narrowest double's 1.78.
    ///     </para>
    ///     <para>
    ///     A COT IS SMALL IN BOTH AXES, not short in one. Testing only Z made `Bed43` and `Bed44` — 2.82 x 1.28 m
    ///     makeshift beds — into cots, because their Z is 1.28. And the WIDTH test for a makeshift bed has to come
    ///     after the height tests, or a 2.66 x 2.62 m four-poster is read as makeshift on its width alone.
    ///     </para>
    /// </remarks>
    private static string KindOf(Bounds box)
    {
        // A cot is small overall: nothing else in the set is under 1.70 m on either horizontal axis.
        if (Mathf.Max(box.size.x, box.size.z) <= 1.70f)
            return "Cot";

        // A framed bed is a four-poster with drapes; nothing else stands over 2 m.
        if (box.size.y >= 2.00f)
            return "Bed_Framed";

        // A bunk is a single footprint at twice the height of the bed under it.
        if (box.size.y >= 1.55f)
            return "Bed_Bunk";

        // An air bed is flat and thin: 0.37 m against the thinnest real mattress's 0.46.
        if (box.size.y <= 0.40f)
            return box.size.x >= 1.60f ? "AirBed_Large" : "AirBed_Single";

        // A bare mattress has no legs and no headboard, so it is barely half a bed's height.
        if (box.size.y <= 0.55f)
            return box.size.x >= 1.60f ? "Mattress_Large" : "Mattress_Single";

        // A makeshift bed is the only one whose LENGTH runs along X rather than Z.
        if (box.size.x >= 2.40f)
            return "Bed_Makeshift";

        // What is left is a bed with a frame, and its width is what makes it single or double.
        return box.size.x >= 1.70f ? "Bed_Large" : "Bed_Single";
    }

    private static Bounds Bounds(GameObject prefab)
    {
        var box = new Bounds();
        var any = false;
        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { box = renderer.bounds; any = true; }
            else box.Encapsulate(renderer.bounds);
        }

        return box;
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }

    private sealed class Bed
    {
        public string Guid;
        public string Path;
        public string Old;
        public string New;
        public string Kind;
        public int X;
        public int Z;
        public int Y;
    }
}
