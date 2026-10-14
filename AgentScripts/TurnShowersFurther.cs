// Puts the shower columns a further quarter turn round, so their total is -180 from how they were authored, and
// brings the names and the palette with them.
//
// The user turned one in the scene and said to take it from -90 to -180. A further -90 about WORLD Y does that. A
// half turn preserves the X and Z extents, but the quarter turn already applied does not, so the step is not a
// no-op: the columns go 0.485 x 0.321 back to 0.321 x 0.485, which is what their original names said. The names are
// therefore re-derived from the measurement rather than assumed, and the height and colour are carried across from
// the existing name instead of being re-guessed — a colour parser that took the last `_` segment dropped `White`
// from `..._White_b` the last time this ran.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class TurnShowersFurther
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/shower-turn-further.txt";

    /// <summary>A quarter turn about the WORLD Y axis — a LEFT-multiply, see RepairShowerRotation.</summary>
    private static readonly Quaternion Turn = Quaternion.Euler(0f, -90f, 0f);

    /// <summary>Everything settled on this palette, re-asserted after the re-measure resets it.</summary>
    private static readonly Dictionary<string, (bool Front, float Mount, bool Clutter)> Settled = new()
    {
        { "Toilet", (true, 0f, false) },
        { "BathroomVanity", (true, 0f, false) },
        { "WashBasin", (true, 0f, false) },
        { "BathTub", (false, 0f, false) },
        { "ShowerSystem", (false, 0f, false) },
        { "TowelHanger", (true, 1.20f, true) },
        { "TissueHanger", (true, 0.70f, true) },
    };

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("!! no bathroom palette"));
            return sb.ToString();
        }

        // ── 1. THE QUARTER TURN ───────────────────────────────────────────────────────────────────────────────
        sb.AppendLine("== SHOWER FURTHER QUARTER TURN ==");
        sb.AppendLine();

        var paths = new List<string>(8);
        foreach (var guid in AssetDatabase.FindAssets("ShowerSystem t:Prefab", new[] { Folder }))
            paths.Add(AssetDatabase.GUIDToAssetPath(guid));

        paths.Sort(System.StringComparer.Ordinal);

        var turned = 0;
        foreach (var path in paths)
        {
            var before = Axis(path);
            if (!Apply(path, Turn))
                continue;

            turned++;
            var after = Axis(path);

            // A QUARTER TURN HAS TO SWAP THE EXTENTS. If it does not, the turn went about the wrong axis and
            // running it again would only compound the error, so it stops here rather than carrying on.
            var swapped = Mathf.Abs(after.x - before.y) < 0.005f &&
                          Mathf.Abs(after.y - before.x) < 0.005f;

            sb.AppendLine($"{Path.GetFileNameWithoutExtension(path),-36} " +
                          $"{before.x:F3}x{before.y:F3} -> {after.x:F3}x{after.y:F3}" +
                          (swapped ? "   OK" : "   !! extents did not swap"));

            if (!swapped)
                Apply(path, Quaternion.Euler(0f, 90f, 0f));
        }

        AssetDatabase.Refresh();
        sb.AppendLine();
        sb.AppendLine($"columns turned: {turned} of {paths.Count}");
        sb.AppendLine();

        // ── 2. RE-MEASURE, THEN RE-ASSERT ─────────────────────────────────────────────────────────────────────
        var problems = new List<string>(8);
        var measured = RoomPropMeasure.MeasureFolder(palette.roomPropFolder, palette.entries, problems);
        palette.entries.Clear();
        palette.entries.AddRange(measured);

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null || !Settled.TryGetValue(KindOf(entry.prefabName), out var settled))
                continue;

            entry.frontIsNegativeZ = settled.Front;

            if (!settled.Clutter)
                continue;

            entry.mountHeight = settled.Mount;
            entry.wallBacked = true;
            entry.freestanding = false;
        }

        sb.AppendLine($"re-measured {measured.Count} prop(s)");
        foreach (var problem in problems)
            sb.AppendLine($"    NOTE {problem}");

        sb.AppendLine();

        // ── 3. THE NAMES, FROM THE MEASUREMENT ────────────────────────────────────────────────────────────────
        var wanted = new Dictionary<string, (string New, string Guid)>(8);

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null ||
                !entry.prefabName.StartsWith("ShowerSystem", System.StringComparison.Ordinal))
                continue;

            // THE HEIGHT AND THE TAIL COME FROM THE EXISTING NAME. A Y-rotation cannot change the height, and the
            // tail holds the colour and any `_b` disambiguator — re-deriving either is how the colour was lost once.
            var parts = entry.prefabName.Split('_');
            if (parts.Length < 2)
                continue;

            var axes = parts[1].Split('x');
            var tail = parts.Length > 2 ? "_" + string.Join("_", parts, 2, parts.Length - 2) : string.Empty;
            var height = axes.Length > 2 ? axes[2] : Cm(0f).ToString();

            var fresh = $"{parts[0]}_{Cm(entry.run):D3}x{Cm(entry.protrusion):D3}x{height}{tail}";
            wanted[entry.prefabName] = (fresh, entry.guid);

            sb.AppendLine($"    {entry.prefabName,-40} -> {fresh}");
        }

        sb.AppendLine();

        var staged = new List<(string Temp, string New, string Old)>(wanted.Count);
        var index = 0;

        foreach (var pair in wanted)
        {
            if (pair.Key == pair.Value.New)
                continue;

            var path = $"{Folder}/{pair.Key}.prefab";
            if (!File.Exists(path))
            {
                sb.AppendLine($"!! {pair.Key}: no file");
                continue;
            }

            var temp = $"__shower2_{index++:D2}";
            var error = AssetDatabase.RenameAsset(path, temp);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {pair.Key} (staging): {error}");
                continue;
            }

            staged.Add((temp, pair.Value.New, pair.Key));
        }

        AssetDatabase.Refresh();

        var renamed = 0;
        foreach (var (temp, fresh, old) in staged)
        {
            if (File.Exists($"{Folder}/{fresh}.prefab"))
            {
                sb.AppendLine($"!! {old} -> {fresh}: target exists, left as {temp}");
                continue;
            }

            var error = AssetDatabase.RenameAsset($"{Folder}/{temp}.prefab", fresh);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {old} -> {fresh}: {error}");
                continue;
            }

            renamed++;
        }

        AssetDatabase.Refresh();

        var byGuid = new Dictionary<string, string>(wanted.Count);
        foreach (var pair in wanted)
            byGuid[pair.Value.Guid] = pair.Value.New;

        foreach (var entry in palette.entries)
            if (entry?.guid != null && byGuid.TryGetValue(entry.guid, out var fresh))
                entry.prefabName = fresh;

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        sb.AppendLine($"renamed: {renamed} of {wanted.Count}");

        // ── 4. READ BACK ──────────────────────────────────────────────────────────────────────────────────────
        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        var unresolved = 0;

        sb.AppendLine();
        foreach (var entry in reread.entries)
        {
            if (entry?.prefabName == null ||
                !entry.prefabName.StartsWith("ShowerSystem", System.StringComparison.Ordinal))
                continue;

            var found = RoomPropPlacementTool.ResolveProp(reread, entry.prefabName, entry.guid) != null;
            if (!found)
                unresolved++;

            sb.AppendLine($"    {entry.prefabName,-40} resolves={found} run={entry.run:F3} " +
                          $"depth={entry.protrusion:F3} mount={entry.mountHeight:F2} " +
                          $"front={(entry.frontIsNegativeZ ? 1 : 0)}");
        }

        sb.AppendLine();
        sb.AppendLine($"unresolvable: {unresolved}");
        sb.AppendLine($"validation: {(reread.Validate().Count == 0 ? "clean" : "PROBLEMS")}");

        Write(sb);
        return sb.ToString();
    }

    private static bool Apply(string path, Quaternion turn)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null)
            return false;

        try
        {
            var moved = 0;

            foreach (var child in contents.transform)
            {
                var childTransform = (Transform)child;
                if (childTransform.GetComponentsInChildren<Renderer>(true).Length == 0)
                    continue;

                childTransform.localRotation = turn * childTransform.localRotation;
                moved++;
            }

            if (moved == 0)
                return false;

            contents.name = Path.GetFileNameWithoutExtension(path);
            PrefabUtility.SaveAsPrefabAsset(contents, path);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static Vector2 Axis(string path)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var renderers = prefab == null ? null : prefab.GetComponentsInChildren<Renderer>(true);
        if (renderers == null || renderers.Length == 0)
            return Vector2.zero;

        var has = false;
        var total = new Bounds();

        foreach (var renderer in renderers)
        {
            var matrix = prefab.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
            var local = renderer.localBounds;
            var centre = matrix.MultiplyPoint3x4(local.center);
            var e = local.extents;
            var size = new Vector3(AbsAxis(matrix, e, 0), AbsAxis(matrix, e, 1), AbsAxis(matrix, e, 2));

            var box = new Bounds(centre, size * 2f);
            if (!has) { total = box; has = true; }
            else total.Encapsulate(box);
        }

        return new Vector2(total.size.x, total.size.z);
    }

    private static float AbsAxis(Matrix4x4 matrix, Vector3 extents, int axis)
    {
        var x = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
        var y = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
        var z = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));
        return Mathf.Abs(x[axis]) + Mathf.Abs(y[axis]) + Mathf.Abs(z[axis]);
    }

    private static string KindOf(string name)
    {
        var cut = name.IndexOf('_');
        return cut > 0 ? name.Substring(0, cut) : name;
    }

    private static int Cm(float metres) => Mathf.Max(0, Mathf.RoundToInt(metres * 100f));

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
