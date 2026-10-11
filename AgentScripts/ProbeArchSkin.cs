using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;
using Zombera.World.City;

/// <summary>
///     Verifies that the <c>Arch_*</c> / <c>ArchHeader_*</c> kit takes the INTERIOR wall skin, not the
///     exterior/default one.
/// </summary>
/// <remarks>
///     The test is DIFFERENTIAL, because the arch's material identity is not knowable from here without
///     re-deriving which weighted skin the generator picked. The same building is generated twice with
///     the same seed — once with no SkinTable, once with the Residential table — and the arch materials
///     are compared:
///
///       * unchanged  -> the arch is still falling through the classifier and keeping the kit material;
///       * changed    -> the rule fired.
///
///     And "changed to WHAT" is answered by also sampling an <c>IntWall_*</c> wall and an exterior
///     <c>Wall_*</c> panel from the skinned run: an arch that lands on the same material as the interior
///     wall, and not on the exterior panel's, is the actual acceptance condition.
/// </remarks>
public static class ProbeArchSkin
{
    private const string SkinTablePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Skins/BuildingSkinTable.asset";

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        var table = AssetDatabase.LoadAssetAtPath<BuildingSkinTable>(SkinTablePath);
        Sb.AppendLine("skinTable=" + SkinTablePath);
        Sb.AppendLine("skinTableLoaded=" + (table != null));
        if (table == null)
        {
            Sb.AppendLine("RESULT=UNVERIFIABLE  (no BuildingSkinTable asset — the rule cannot be exercised)");
            Write();
            return;
        }

        Sb.AppendLine("zones=" + string.Join(", ", table.zones.ConvertAll(z => z.zoneName).ToArray()));
        Sb.AppendLine();

        var specs = new[] { (5, 3), (4, 6), (4, 5), (6, 5) };
        var total = 0;
        var matched = 0;
        var changed = 0;

        foreach (var (w, d) in specs)
        {
            var plainPath = Generate(w, d, skinTable: null, label: "plain");
            var skinnedPath = Generate(w, d, skinTable: table, label: "skinned");

            var plain = Load(plainPath);
            var skinned = Load(skinnedPath);
            if (plain == null || skinned == null)
            {
                Sb.AppendLine("---- " + w + "x" + d + "  GENERATION FAILED ----");
                Sb.AppendLine();
                Delete(plainPath, skinnedPath);
                continue;
            }

            Sb.AppendLine("---- " + w + "x" + d + " ----");
            Report(plain, skinned, ref total, ref matched, ref changed);
            Sb.AppendLine();

            Delete(plainPath, skinnedPath);
        }

        Sb.AppendLine("archPieces=" + total + "  changedBySkin=" + changed + "  matchedInteriorWall=" + matched);
        Sb.AppendLine(changed > 0 && matched == total && total > 0
            ? "RESULT=PASS  (every arch took the interior wall material)"
            : "RESULT=FAIL  (see per-piece rows above)");
        Write();
    }

    private static void Report(GameObject plain, GameObject skinned, ref int total, ref int matched,
        ref int changed)
    {
        var plainByArch = Snapshot(plain);
        var skinnedByArch = Snapshot(skinned);

        // Reference materials from the skinned run: what a plain interior wall took, and what the exterior
        // panel took. The arch has to agree with the first and differ from the second. Door leaves and
        // door frames are excluded from the interior reference — they are IntWall_* by name but are
        // deliberately given the KIT material by the door rule above the IntWall rule.
        var interiorRef = FirstMaterial(skinned, "IntWall_", excludeDoorPieces: true);
        var exteriorRef = FirstMaterial(skinned, "Wall_L0_");

        Sb.AppendLine("  reference  interiorWall(IntWall_*)=" + Name(interiorRef) +
                      "   exteriorPanel(Wall_L0_*)=" + Name(exteriorRef));

        var keys = new List<string>(skinnedByArch.Keys);
        keys.Sort();
        if (keys.Count == 0)
        {
            Sb.AppendLine("  (no arch pieces placed)");
            return;
        }

        var sampleLeft = 12;
        foreach (var key in keys)
        {
            total++;
            var after = skinnedByArch[key];
            plainByArch.TryGetValue(key, out var before);

            var didChange = !string.Equals(before, after, System.StringComparison.Ordinal);
            if (didChange) changed++;

            var isInterior = interiorRef != null
                             && string.Equals(after, interiorRef.name, System.StringComparison.Ordinal);
            var isExterior = exteriorRef != null
                             && string.Equals(after, exteriorRef.name, System.StringComparison.Ordinal);

            if (isInterior) matched++;

            var verdict = isInterior ? "MATCH" : isExterior ? "EXTERIOR" : "OTHER";
            if (sampleLeft-- > 0)
                Sb.AppendLine("    " + key.PadRight(26) + " plain=" + Pad(before) + " skinned=" + Pad(after) +
                              " " + verdict);
        }

        if (keys.Count > 12)
            Sb.AppendLine("    ... " + (keys.Count - 12) + " more");
    }

    /// <summary>
    ///     Material name per arch piece, keyed by the piece's own GameObject name.
    /// </summary>
    /// <remarks>
    ///     The renderer is a KIT CHILD (<c>SM_Arch</c>), not the piece — the generator names the instantiated
    ///     prefab root <c>Arch_&lt;a&gt;_&lt;b&gt;_&lt;ordinal&gt;_&lt;tile&gt;</c> and the mesh hangs below it. Keying
    ///     on the renderer's own transform name therefore finds the kit mesh, and reports every arch piece as
    ///     the same name — which is how the first run of this probe compared nothing to nothing.
    /// </remarks>
    private static Dictionary<string, string> Snapshot(GameObject go)
    {
        var map = new Dictionary<string, string>();
        if (go == null) return map;

        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            var piece = ArchPieceName(r.transform);
            if (piece == null) continue;

            var mats = r.sharedMaterials;
            map[piece] = mats == null || mats.Length == 0 || mats[0] == null ? "(null)" : mats[0].name;
        }

        return map;
    }

    /// <summary>The nearest ancestor-or-self GameObject named as an arch piece, or null.</summary>
    private static string ArchPieceName(Transform t)
    {
        for (var p = t; p != null; p = p.parent)
        {
            var n = p.name;
            if (n.StartsWith("Arch_", System.StringComparison.Ordinal) ||
                n.StartsWith("ArchHeader_", System.StringComparison.Ordinal))
                return n;
        }
        return null;
    }

    /// <summary>First material on the first renderer whose owning piece name starts with the prefix.</summary>
    private static Material FirstMaterial(GameObject go, string prefix, bool excludeDoorPieces = false)
    {
        if (go == null) return null;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            var piece = PieceName(r.transform, prefix);
            if (piece == null) continue;
            if (excludeDoorPieces &&
                (piece.IndexOf("Door", System.StringComparison.Ordinal) >= 0 ||
                 piece.IndexOf("DoorFrame", System.StringComparison.Ordinal) >= 0))
                continue;

            var mats = r.sharedMaterials;
            if (mats != null && mats.Length > 0 && mats[0] != null) return mats[0];
        }
        return null;
    }

    /// <summary>The nearest ancestor-or-self name starting with <paramref name="prefix"/>, or null.</summary>
    private static string PieceName(Transform t, string prefix)
    {
        for (var p = t; p != null; p = p.parent)
            if (p.name.StartsWith(prefix, System.StringComparison.Ordinal))
                return p.name;
        return null;
    }

    private static GameObject Load(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        AssetDatabase.Refresh();
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    private static void Delete(string a, string b)
    {
        if (!string.IsNullOrEmpty(a)) AssetDatabase.DeleteAsset(a);
        if (!string.IsNullOrEmpty(b)) AssetDatabase.DeleteAsset(b);
    }

    private static string Generate(int w, int d, BuildingSkinTable skinTable, string label)
    {
        var settings = MakeSettings(w, d, skinTable);
        var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
        if (string.IsNullOrEmpty(path))
        {
            Sb.AppendLine("  generate[" + label + "] " + w + "x" + d + " returned null");
            return null;
        }

        AssetDatabase.Refresh();
        return path;
    }

    private static string Pad(string s) =>
        string.IsNullOrEmpty(s) ? "(none)".PadRight(28) : s.PadRight(28);

    private static string Name(Material m) => m == null ? "(null)" : m.name;

    private static void Write()
    {
        File.WriteAllText("artifacts/probe-archskin.txt", Sb.ToString());
        Debug.Log("ProbeArchSkin wrote artifacts/probe-archskin.txt");
    }

    private static BuildingArchetypeLibrary Library() =>
        AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset");

    private static int OneBedroomIndex()
    {
        var lib = Library();
        if (lib == null) return 0;
        var templates = lib.GetTemplatesForLotType(CityDistrictType.Residential);
        for (var i = 0; i < templates.Length; i++)
            if (templates[i] != null && templates[i].name == "Residential_1BR") return i;
        return 0;
    }

    private static GeneratorSettings MakeSettings(int w, int d, BuildingSkinTable skinTable) => new()
    {
        BuildingCategoryOverride = CityDistrictType.Residential,
        UseManualGeneration = true,
        FloorCount = 1,
        GroundDoorCount = 1,
        FixedWidthCells = w,
        FixedDepthCells = d,
        MinRoomsPerFloor = 4,
        MaxRoomsPerFloor = 4,
        WindowChance = 0.5f,
        UseFixedRandomSeed = true,
        RandomSeed = 20260518,
        SkipRoofAndCeiling = false,
        ArchetypeLibrary = Library(),
        SelectedTemplateIndex = OneBedroomIndex(),
        GenerateProxyPrefab = false,
        SkinTable = skinTable,
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };
}
