// Configures the BATHROOM palette from measured geometry, so the room gets the set that was asked for:
//
//   one toilet, one tissue holder BESIDE the toilet, one to two towel holders, one bath, one shower,
//   one vanity, and a wash basin standing ON the vanity.
//
// Three things it writes, all to the palette asset:
//
//   1. `enabled` per entry, from each entry's OWN measurements. The broken props in this pack are broken by
//      GEOMETRY — six of the seven TissueHanger variants carry mesh 19-47 m from their origin — so sanity is
//      decidable from the entry rather than from a name list, and a prop added tomorrow is judged by the same rule.
//   2. `preferredGroups`, one row per piece. A role seats ONE module, so "Bathing" alone can only ever give a bath
//      OR a shower; naming both is the only way to get both.
//   3. `attachments` and `children` — the tissue holder beside the toilet, and the basin on the vanity.
//
// Writes artifacts/bathroom-palette-setup.txt and re-reads the asset afterwards, so the log states what the asset
// ACTUALLY holds rather than what was meant to be written.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ConfigureBathroomPalette
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    /// <summary>How far from its own origin a prop's geometry may reach before the entry is not usable.</summary>
    private const float SaneReach = 3.0f;

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return "!! no bathroom palette at " + PalettePath;

        sb.AppendLine("== BATHROOM PALETTE SETUP ==");
        sb.AppendLine();

        // ── 0. RE-MEASURE FROM THE FOLDER FIRST ───────────────────────────────────────────────────────────────
        // THE STORED GEOMETRY CAN BE STALE, and for six of these it was worse than stale: measured while their mesh
        // sat 47 m from the prefab root. The origin repair moved the geometry, so every extent, depth, below-pivot
        // and mount height in the palette described a prop that no longer exists. Measuring first means the sanity
        // pass below judges the props that are actually there.
        var problems = new List<string>(8);
        var measured = RoomPropMeasure.MeasureFolder(palette.roomPropFolder, palette.entries, problems);
        palette.entries.Clear();
        palette.entries.AddRange(measured);

        sb.AppendLine($"re-measured {measured.Count} prop(s) from {palette.roomPropFolder}");
        foreach (var problem in problems)
            sb.AppendLine($"    NOTE {problem}");

        sb.AppendLine();

        var entries = palette.entries;
        var enabled = new Dictionary<RoomPropRole, List<string>>();
        var rejected = new List<string>();

        // ── 1. ENABLE WHAT IS GEOMETRICALLY SANE, AND ONLY THAT ──────────────────────────────────────────────
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e == null || string.IsNullOrEmpty(e.prefabName))
                continue;

            var reach = Mathf.Max(
                Mathf.Abs(e.minAlongRun), Mathf.Abs(e.maxAlongRun),
                Mathf.Abs(e.minDepth), Mathf.Abs(e.maxDepth), e.protrusion, e.run);

            if (e.run <= 0f || reach > SaneReach)
            {
                e.enabled = false;
                rejected.Add($"{e.prefabName} (reach {reach:F2} m, run {e.run:F2} m)");
                continue;
            }

            e.enabled = true;

            if (!enabled.TryGetValue(e.role, out var list))
            {
                list = new List<string>(8);
                enabled[e.role] = list;
            }

            list.Add(e.prefabName);
        }

        sb.AppendLine("usable entries per role:");
        foreach (var pair in enabled)
        {
            pair.Value.Sort(System.StringComparer.Ordinal);
            sb.AppendLine($"    {pair.Key,-10} {pair.Value.Count,2}   {string.Join(", ", pair.Value)}");
        }

        sb.AppendLine();
        sb.AppendLine($"disabled as broken ({rejected.Count}):");
        foreach (var name in rejected)
            sb.AppendLine($"    {name}");

        // ── 2. THE NAMED PIECES ───────────────────────────────────────────────────────────────────────────────
        // One row per piece the room must contain, `Role:Prefixes:min-max`. The towel rail is the only piece
        // allowed more than one, which is the second half of what was asked for.
        palette.preferredGroups =
            "Sanitary:Toilet; " +
            "Bathing:BathTub; " +
            "Bathing:ShowerSystem; " +
            "Washing:BathroomVanity; " +
            "Accessory:Towel:1-2";

        // THE OPTIONAL PASS IS SWITCHED OFF, and that is the point rather than a side effect. Optional roles are
        // placed once per free stretch per wall, so `Washing` there put a SECOND wash basin on the next wall —
        // measured `basin=2` on 14 of 32 bathrooms — and `Accessory` put a rail the named group had already
        // accounted for. Every piece this room wants is named above, so nothing is left for a free choice to
        // spend, and "one of each, one or two towel rails" becomes true rather than approximate.
        palette.optionalRoles = string.Empty;

        // ── 3. THE TISSUE HOLDER BESIDE THE TOILET, AND THE BASIN ON THE VANITY ───────────────────────────────
        palette.attachments = new List<RoomPropPaletteAttachment>
        {
            new()
            {
                role = "Accessory",
                prefixes = "Tissue",
                anchorRole = "Sanitary",
                gap = 0.10f,
                reach = 1.00f,
            },
        };

        var basin = ShortestOf(enabled, "WashBasin");
        var vanityTop = 0.89f;

        palette.children = new List<RoomPropPaletteChild>();
        if (basin != null)
        {
            palette.children.Add(new RoomPropPaletteChild
            {
                // PREFIX, so all seven vanities take a basin without seven rules.
                parentPrefab = "BathroomVanity",
                prefabName = basin,
                height = vanityTop,
            });
        }

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        // ── READ BACK, because a successful write and a correct asset are two different claims ────────────────
        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        sb.AppendLine();
        sb.AppendLine("read back:");
        sb.AppendLine($"    preferredGroups : {reread.preferredGroups}");
        sb.AppendLine($"    groups parsed   : {reread.BuildPreferredGroups().Count}");
        sb.AppendLine($"    attachments     : {reread.BuildAttachments().Count}");
        sb.AppendLine($"    children        : {reread.children.Count}");
        sb.AppendLine($"    basin chosen    : {basin ?? "(none usable)"} at height {vanityTop:F2}");
        sb.AppendLine($"    enabled entries : {CountEnabled(reread)} of {reread.entries.Count}");

        Directory.CreateDirectory(Path.Combine(Directory.GetCurrentDirectory(), "artifacts"));
        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "bathroom-palette-setup.txt");
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log($"[ConfigureBathroomPalette] wrote {outPath}");
        return sb.ToString();
    }

    /// <summary>The shortest usable prefab whose name starts with a prefix, or null.</summary>
    /// <remarks>
    ///     SHORTEST IS THE RIGHT PICK FOR A BASIN THAT SITS ON SOMETHING. A counter-top basin is shallow; a pedestal
    ///     basin is a floor-to-rim column and would stand on the vanity top with its own base in the air. The pack
    ///     holds both under one name, so the choice is made from measured height rather than from the name.
    /// </remarks>
    private static string ShortestOf(Dictionary<RoomPropRole, List<string>> enabled, string prefix)
    {
        var best = (string)null;
        var bestHeight = float.MaxValue;

        foreach (var pair in enabled)
        foreach (var name in pair.Value)
        {
            if (!name.StartsWith(prefix, System.StringComparison.Ordinal))
                continue;

            var prefab = FindPrefab(name);
            if (prefab == null)
                continue;

            var height = HeightOf(prefab);
            if (height <= 0f || height >= bestHeight)
                continue;

            bestHeight = height;
            best = name;
        }

        return best;
    }

    private static GameObject FindPrefab(string name)
    {
        var guids = AssetDatabase.FindAssets($"{name} t:GameObject", new[]
        {
            "Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom",
        });

        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (Path.GetFileNameWithoutExtension(path) == name)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        return null;
    }

    private static float HeightOf(GameObject prefab)
    {
        var renderers = prefab.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return 0f;

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return bounds.size.y;
    }

    private static int CountEnabled(RoomPropPalette palette)
    {
        var count = 0;
        for (var i = 0; i < palette.entries.Count; i++)
            if (palette.entries[i] != null && palette.entries[i].enabled)
                count++;

        return count;
    }
}
