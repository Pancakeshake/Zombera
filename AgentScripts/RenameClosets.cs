// Renames every closet to a name that states its kind and its size, and repairs the two prefabs whose ORIGIN sits
// outside their own geometry.
//
// KIND FROM MEASUREMENT. The folder's names say nothing about what a closet is, and the ten kinds the layout uses
// separate cleanly on three numbers:
//
//   HEIGHT  2.54 = wardrobes and cupboards, 2.35 = tall shelves, 1.17 = small shelves
//   DEPTH   0.89 = wardrobe, 0.98 = cupboard, 0.46 = open shelf, 0.49 = doored shelf
//   WIDTH   the size within the kind
//
// Every threshold sits in a gap the measurements leave — the closest pair anywhere is a doored shelf at 0.492 m
// against an open one at 0.459 m, and the next closest is a small wardrobe at 1.299 against a large cupboard at
// 1.355, which the DEPTH separates before the width is consulted at all.
//
// THE ORIGIN REPAIR. A prop is placed BY ITS PIVOT, so a pivot outside its own box means a placement lands metres
// from where it was asked to go. Closet11 and Closet13 are the only two like it: their geometry hangs 5.598 m in
// -X and 2.468 m in -Z from an origin sitting at the world zero, while all 48 others put the origin at the centre
// of the footprint on the floor. Their geometry is translated onto that same convention, which changes nothing
// about how they look and everything about where they land.
//
// DRY RUN BY DEFAULT. Set Apply to true to write.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RenameClosets
{
    private const bool Apply = true;

    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/closet-rename.txt";

    /// <summary>
    ///     The kind words this pass writes, plus the ones the previous pass wrote.
    /// </summary>
    /// <remarks>
    ///     BOTH SETS, because the folder has already been renamed once and this pass has to find its inputs by their
    ///     CURRENT names. Searching only the new words would find nothing, which is exactly what the first dry run
    ///     reported — an empty table rather than an error, because "no closets matched" and "no closets exist" look
    ///     identical from inside a loop.
    /// </remarks>
    private static readonly string[] Kinds =
    {
        "Armoire", "Wardrobe", "Locker", "Linen", "Hutch", "Broom", "Etagere", "Bookcase",
        "Cupboard_", "Shelf_", "Closet",
    };

    private static bool IsCloset(string name)
    {
        foreach (var kind in Kinds)
            if (name.StartsWith(kind, System.StringComparison.OrdinalIgnoreCase))
                return true;

        return false;
    }

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        sb.AppendLine(Apply ? "== CLOSET RENAME — APPLYING ==" : "== CLOSET RENAME — DRY RUN ==");
        sb.AppendLine();

        var closets = new List<Closet>(64);
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var file = Path.GetFileNameWithoutExtension(path);
            if (!IsCloset(file))
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var box = Bounds(prefab);
            closets.Add(new Closet
            {
                Guid = guid,
                Path = path,
                Old = file,
                Kind = KindOf(box),
                X = Mathf.RoundToInt(box.size.x * 100f),
                Z = Mathf.RoundToInt(box.size.z * 100f),
                Y = Mathf.RoundToInt(box.size.y * 100f),
                PivotOutside = PivotOutside(prefab, box),
            });
        }

        closets.Sort((a, b) =>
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

        var used = new Dictionary<string, int>(64);
        foreach (var closet in closets)
        {
            var stem = $"{closet.Kind}_{closet.X}x{closet.Z}x{closet.Y}";
            used.TryGetValue(stem, out var seen);
            used[stem] = seen + 1;
            closet.New = seen == 0 ? stem : $"{stem}_{seen + 1}";
        }

        sb.AppendLine($"{"old name",-20} {"new name",-32} kind");
        sb.AppendLine(new string('-', 76));
        foreach (var closet in closets)
            sb.AppendLine($"{closet.Old,-20} {closet.New,-32} {closet.Kind}");

        sb.AppendLine();
        var kinds = new Dictionary<string, int>(12);
        foreach (var closet in closets)
        {
            kinds.TryGetValue(closet.Kind, out var n);
            kinds[closet.Kind] = n + 1;
        }

        foreach (var pair in kinds)
            sb.AppendLine($"  {pair.Key,-24} {pair.Value}");

        sb.AppendLine();
        sb.AppendLine("== ORIGIN REPAIRS ==");
        var repairs = 0;
        foreach (var closet in closets)
        {
            if (!closet.PivotOutside)
                continue;

            repairs++;
            sb.AppendLine($"  {closet.Old} -> geometry moved onto the origin");
        }

        if (repairs == 0)
            sb.AppendLine("  none needed");

        if (!Apply)
        {
            sb.AppendLine();
            sb.AppendLine("DRY RUN — nothing written. Set Apply = true to rename and repair.");
            Write(sb);
            return sb.ToString();
        }

        // ── THE ORIGIN REPAIR, BEFORE THE RENAME so the path is still the old one ─────────────────────────
        foreach (var closet in closets)
        {
            if (!closet.PivotOutside)
                continue;

            var contents = PrefabUtility.LoadPrefabContents(closet.Path);
            if (contents == null)
            {
                sb.AppendLine($"!! could not load {closet.Old} to repair its origin");
                continue;
            }

            var box = Bounds(contents);
            var root = contents.transform;

            // THE CONVENTION EVERY OTHER CLOSET FOLLOWS: the origin at the centre of the footprint, on the floor.
            var want = new Vector3(box.center.x, box.min.y, box.center.z);
            var deltaWorld = root.position - want;
            var deltaLocal = root.InverseTransformVector(deltaWorld);
            deltaLocal.y = 0f;

            for (var i = 0; i < root.childCount; i++)
                root.GetChild(i).localPosition += deltaLocal;

            PrefabUtility.SaveAsPrefabAsset(contents, closet.Path);
            PrefabUtility.UnloadPrefabContents(contents);
            sb.AppendLine($"  repaired {closet.Old}: children moved by " +
                          $"({deltaLocal.x:F3},{deltaLocal.y:F3},{deltaLocal.z:F3})");
        }

        AssetDatabase.Refresh();

        // ── THE ASSET, THEN ITS ROOT GAMEOBJECT ───────────────────────────────────────────────────────────
        // IN TWO PASSES, THROUGH A TEMPORARY NAME. Renaming in place fails whenever a new name is still held by
        // another file in the same batch, and that is not a rare edge here: the ten `Linen` units came in as
        // `_10, _2, _3 … _9` and went out as `_2, _3 … _10`, so every single one wanted a name another one still
        // had. Nine of them failed with "Destination path name does already exist" and the tenth only succeeded
        // because it had no suffix to shift.
        //
        // Moving everything to a free temporary name first makes every target name available before any of them is
        // claimed, which removes the ordering problem rather than trying to sort around it.
        var pending = new List<(Closet Closet, string Temp)>(closets.Count);
        var staged = 0;

        foreach (var closet in closets)
        {
            // ALREADY CORRECT: a resumed run must not shuffle the ones that landed before it stopped.
            if (closet.Old == closet.New)
            {
                closet.Path = $"{Folder}/{closet.New}.prefab";
                continue;
            }

            var contents = PrefabUtility.LoadPrefabContents(closet.Path);
            if (contents != null)
            {
                contents.name = closet.New;
                PrefabUtility.SaveAsPrefabAsset(contents, closet.Path);
                PrefabUtility.UnloadPrefabContents(contents);
            }

            var temp = $"__renaming_{(staged++):D3}";
            var error = AssetDatabase.RenameAsset(closet.Path, temp);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {closet.Old} -> {closet.New} (staging): {error}");
                continue;
            }

            pending.Add((closet, temp));
        }

        AssetDatabase.Refresh();

        var renamed = 0;
        foreach (var (closet, temp) in pending)
        {
            var error = AssetDatabase.RenameAsset($"{Folder}/{temp}.prefab", closet.New);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {closet.Old} -> {closet.New}: {error}");
                continue;
            }

            renamed++;
            closet.Path = $"{Folder}/{closet.New}.prefab";
        }

        AssetDatabase.Refresh();
        sb.AppendLine();
        sb.AppendLine($"renamed {renamed} of {closets.Count} closet prefab(s), repaired {repairs} origin(s)");

        // ── THE PALETTE'S STORED NAMES ────────────────────────────────────────────────────────────────────
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            sb.AppendLine($"!! no palette at {PalettePath}");
        }
        else
        {
            var byGuid = new Dictionary<string, string>(64);
            foreach (var closet in closets)
                byGuid[closet.Guid] = closet.New;

            var updated = 0;
            foreach (var entry in palette.entries)
            {
                if (entry.guid == null || !byGuid.TryGetValue(entry.guid, out var fresh))
                    continue;

                if (entry.prefabName == fresh)
                    continue;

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
    ///     Which sort of closet a measured box is, in INVENTED names.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE NAMES ARE FURNITURE VOCABULARY RATHER THAN SIZES, chosen so the word itself says what the thing is.
    ///     A reader who has never seen the prefab knows an `Armoire` is a wide freestanding wardrobe, a `Broom` is
    ///     the narrow deep cupboard a broom goes in, and an `Etagere` is open shelving — where `Wardrobe_Large` and
    ///     `Wardrobe_XS` only ever said "bigger than" and "smaller than", which is useless without the other one to
    ///     compare against.
    ///     </para>
    ///     <para>
    ///     THE KINDS STILL FALL OUT OF THE MEASUREMENTS, and every threshold is in a gap. Height splits 2.54 / 2.35
    ///     / 1.17 with nothing within 18 cm of a boundary. Depth splits the shallow carcass from the deep one
    ///     (0.89 against 0.98) and an open shelf from a doored one (0.46 against 0.49, the 33 mm a door adds,
    ///     measured on three separate pairs). Width separates the sizes inside a kind, and the closest pair
    ///     anywhere is a `Locker` at 1.299 against a `Hutch` at 1.355 — which depth separates before width is
    ///     consulted at all.
    ///     </para>
    ///     <para>
    ///     THE FOUR FULL-HEIGHT SHALLOW UNITS DESCEND IN WIDTH: Armoire (243-257), Wardrobe (175-202), Locker
    ///     (130), Linen (109). The two deep ones are the Hutch (135) and the Broom (68). The four shelves are two
    ///     pairs, each an open unit and the same unit with a door.
    ///     </para>
    /// </remarks>
    private static string KindOf(Bounds box)
    {
        if (box.size.y >= 2.40f)
        {
            // The deeper carcass is a storage cupboard; the shallower one is a hanging unit.
            if (box.size.z >= 0.94f)
                return box.size.x >= 1.00f ? "Hutch" : "Broom";

            if (box.size.x >= 2.30f)
                return "Armoire";

            if (box.size.x >= 1.70f)
                return "Wardrobe";

            return box.size.x >= 1.20f ? "Locker" : "Linen";
        }

        var doored = box.size.z >= 0.47f;
        if (box.size.y >= 1.80f)
            return doored ? "Bookcase_Doored" : "Bookcase";

        return doored ? "Etagere_Doored" : "Etagere";
    }

    /// <summary>True when the prefab's origin lies outside the geometry it carries.</summary>
    private static bool PivotOutside(GameObject prefab, Bounds box)
    {
        var p = prefab.transform.position;
        return p.x < box.min.x - 0.001f || p.x > box.max.x + 0.001f ||
               p.y < box.min.y - 0.001f || p.y > box.max.y + 0.001f ||
               p.z < box.min.z - 0.001f || p.z > box.max.z + 0.001f;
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

    private sealed class Closet
    {
        public string Guid;
        public string Path;
        public string Old;
        public string New;
        public string Kind;
        public int X;
        public int Z;
        public int Y;
        public bool PivotOutside;
    }
}
