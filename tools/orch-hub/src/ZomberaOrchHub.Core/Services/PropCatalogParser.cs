using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Services;

internal static class PropCatalogParser
{
    public static PropRecord? ParseGameReadyProp(
        string jsonPath,
        string fallbackCategory,
        string fallbackSubcategory,
        Dictionary<string, IReadOnlyList<PropSharedMatSlot>> dryrunMaps)
    {
        using var doc = WorldSeedParser.TryParseFile(jsonPath, 1024L * 1024L);
        if (doc is null) return null;

        var root = doc.RootElement;
        var dir = Path.GetDirectoryName(jsonPath) ?? "";
        var dirFiles = ListDirFileNames(dir);
        var assetName = WorldSeedParser.GetStr(root, "asset_name");
        if (string.IsNullOrWhiteSpace(assetName)) assetName = Path.GetFileNameWithoutExtension(jsonPath);

        string cat = fallbackCategory, sub = fallbackSubcategory;
        if (root.TryGetProperty("published", out var pub) && pub.ValueKind == JsonValueKind.Object)
        {
            var pc = WorldSeedParser.GetStr(pub, "category");
            var ps = WorldSeedParser.GetStr(pub, "subcategory");
            if (!string.IsNullOrWhiteSpace(pc)) cat = pc;
            if (!string.IsNullOrWhiteSpace(ps)) sub = ps;
        }

        string srcRel = "";
        if (root.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.Object)
            srcRel = WorldSeedParser.GetStr(src, "relpath");

        int srcTris = 0, finalTris = 0;
        if (root.TryGetProperty("tris", out var tr) && tr.ValueKind == JsonValueKind.Object)
        {
            srcTris = WorldSeedParser.GetInt(tr, "source");
            finalTris = WorldSeedParser.GetInt(tr, "final");
        }
        double redPct = srcTris > 0 ? Math.Round((1.0 - (double)finalTris / srcTris) * 100.0, 1) : 0.0;

        var (sizeM, maxDimM, diagM) = ParseBounds(root);
        int budget1000 = maxDimM > 0.001 ? Math.Max(1, (int)Math.Round(maxDimM * 1000.0)) : 0;
        int diagBudget = diagM > 0.001 ? Math.Max(1, (int)Math.Round(diagM * 1000.0)) : 0;
        double trisPerM = maxDimM > 0.001 ? Math.Round(finalTris / maxDimM, 1) : 0.0;
        double ratio = budget1000 > 0 ? Math.Round((double)finalTris / budget1000, 2) : 0.0;
        string ruleStatus = Classify1000Rule(budget1000, ratio);

        var (lodStatus, lodLevels) = DetectLods(root, dirFiles, assetName, finalTris);
        var (sharedStatus, texPolicy, sharedMats) = DetectSharedMaterials(root, dir, dirFiles, assetName, dryrunMaps);
        var flags = ExtractStringArray(root, "flags");
        var texFiles = ExtractTextureFiles(root);

        string? previewPath = dirFiles.Contains("preview.png") ? Path.Combine(dir, "preview.png") : null;
        var fbxName = root.TryGetProperty("outputs", out var outs) && outs.ValueKind == JsonValueKind.Object
            ? WorldSeedParser.GetStr(outs, "fbx")
            : $"SM_{assetName}.fbx";
        string? fbxPath = !string.IsNullOrWhiteSpace(fbxName) && dirFiles.Contains(fbxName) ? Path.Combine(dir, fbxName) : null;

        var id = MakeSlug($"{cat}-{sub}-{assetName}");
        return new PropRecord(
            Id: id,
            AssetName: assetName,
            Category: cat,
            Subcategory: sub,
            Stage: "game-ready",
            Tool: WorldSeedParser.GetStr(root, "tool"),
            Status: WorldSeedParser.GetStr(root, "status"),
            SourceRelpath: srcRel,
            PublishTime: WorldSeedParser.GetStr(root, "publish_time"),
            SourceTris: srcTris,
            FinalTris: finalTris,
            ReductionPct: redPct,
            SizeM: sizeM,
            MaxDimM: Math.Round(maxDimM, 3),
            DiagonalM: Math.Round(diagM, 3),
            Rule1000Budget: budget1000,
            Diag1000Budget: diagBudget,
            TrisPerMeter: trisPerM,
            Rule1000Ratio: ratio,
            Rule1000Status: ruleStatus,
            LodStatus: lodStatus,
            LodLevels: lodLevels,
            Lod1Target: (int)Math.Round(finalTris * 0.5),
            Lod2Target: (int)Math.Round(finalTris * 0.2),
            SharedMatStatus: sharedStatus,
            TexturePolicy: texPolicy,
            SharedMaterials: sharedMats,
            Flags: flags,
            TextureFiles: texFiles,
            PreviewPath: previewPath,
            FbxPath: fbxPath,
            PropDir: dir);
    }

    public static IReadOnlyList<PropSharedMatSlot> ParseLibraryMapFile(string path)
    {
        var list = new List<PropSharedMatSlot>();
        using var doc = WorldSeedParser.TryParseFile(path, 512L * 1024L);
        if (doc is null || !doc.RootElement.TryGetProperty("materials", out var mats) || mats.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var m in mats.EnumerateArray())
        {
            list.Add(new PropSharedMatSlot(
                Source: WorldSeedParser.GetStr(m, "source"),
                Slot: WorldSeedParser.GetStr(m, "slot"),
                Group: WorldSeedParser.GetStr(m, "group"),
                Id: WorldSeedParser.GetStr(m, "id"),
                Tint: WorldSeedParser.GetStr(m, "tint"),
                TintRgb: ParseIntArray(m, "tint_rgb"),
                DeltaEAfter: Math.Round(WorldSeedParser.GetDouble(m, "dE_after"), 2),
                Close: WorldSeedParser.GetBool(m, "close"),
                KeptOriginal: WorldSeedParser.GetBool(m, "kept_original"),
                Surface: WorldSeedParser.GetStr(m, "surface"),
                CannotCarry: WorldSeedParser.GetStr(m, "cannot_carry"),
                Textured: WorldSeedParser.GetBool(m, "textured")));
        }
        return list;
    }

    public static List<SharedMaterialSlotInfo> ParseSharedSlots(string sslDir)
    {
        var list = new List<SharedMaterialSlotInfo>();
        AppendSlotsFromArrayFile(list, Path.Combine(sslDir, "slots.json"), sslDir, "core");
        AppendSlotsFromObjectFile(list, Path.Combine(sslDir, "slots-vehicle.json"), sslDir, "vehicle");
        return list;
    }

    public static List<PaletteTintInfo> ParsePalette(string sslDir)
    {
        var list = new List<PaletteTintInfo>();
        using var doc = WorldSeedParser.TryParseFile(Path.Combine(sslDir, "palette.json"), 512L * 1024L);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var rgb = ParseIntArray(el, "rgb") ?? [128, 128, 128];
            list.Add(new PaletteTintInfo(
                Name: WorldSeedParser.GetStr(el, "name"),
                Rgb: rgb,
                Source: WorldSeedParser.GetStr(el, "source"),
                Uses: WorldSeedParser.GetInt(el, "uses")));
        }
        return list;
    }

    private static void AppendSlotsFromArrayFile(List<SharedMaterialSlotInfo> list, string path, string sslDir, string sourceSet)
    {
        using var doc = WorldSeedParser.TryParseFile(path, 1024L * 1024L);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array) return;
        foreach (var el in doc.RootElement.EnumerateArray())
            list.Add(ReadSlotElement(el, sslDir, sourceSet));
    }

    private static void AppendSlotsFromObjectFile(List<SharedMaterialSlotInfo> list, string path, string sslDir, string sourceSet)
    {
        using var doc = WorldSeedParser.TryParseFile(path, 1024L * 1024L);
        if (doc is null || !doc.RootElement.TryGetProperty("slots", out var arr) || arr.ValueKind != JsonValueKind.Array) return;
        foreach (var el in arr.EnumerateArray())
            list.Add(ReadSlotElement(el, sslDir, sourceSet));
    }

    private static SharedMaterialSlotInfo ReadSlotElement(JsonElement el, string sslDir, string sourceSet)
    {
        int? slice = el.TryGetProperty("slice", out var sl) && sl.ValueKind == JsonValueKind.Number && sl.TryGetInt32(out var sv) ? sv : null;
        string? albedo = null, normal = null, mask = null;
        if (el.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Object)
        {
            albedo = ExistingRel(sslDir, WorldSeedParser.GetStr(files, "albedo"));
            normal = ExistingRel(sslDir, WorldSeedParser.GetStr(files, "normal"));
            mask = ExistingRel(sslDir, WorldSeedParser.GetStr(files, "mask"));
        }
        double metal = 0, tint = 0, sp5 = 0, sp95 = 0, lum = 0;
        if (el.TryGetProperty("stats", out var st) && st.ValueKind == JsonValueKind.Object)
        {
            metal = WorldSeedParser.GetDouble(st, "metalShare");
            tint = WorldSeedParser.GetDouble(st, "tintShare");
            sp5 = WorldSeedParser.GetDouble(st, "smoothP5");
            sp95 = WorldSeedParser.GetDouble(st, "smoothP95");
            lum = WorldSeedParser.GetDouble(st, "albedoLumMedian");
        }
        return new SharedMaterialSlotInfo(
            Slice: slice,
            Slot: WorldSeedParser.GetStr(el, "slot"),
            Group: WorldSeedParser.GetStr(el, "group"),
            Id: WorldSeedParser.GetStr(el, "id"),
            SourceSet: sourceSet,
            TileMetres: WorldSeedParser.GetDouble(el, "tileMetres"),
            Tints: ExtractStringArray(el, "tints"),
            MetalShare: metal,
            TintShare: tint,
            SmoothP5: sp5,
            SmoothP95: sp95,
            AlbedoLumMedian: lum,
            AlbedoPath: albedo,
            NormalPath: normal,
            MaskPath: mask);
    }

    private static (double[] SizeM, double MaxDim, double Diag) ParseBounds(JsonElement root)
    {
        double dx = 0, dy = 0, dz = 0, diag = 0;
        if (root.TryGetProperty("bbox_m", out var b) && b.ValueKind == JsonValueKind.Object)
        {
            if (b.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Array && sz.GetArrayLength() >= 3)
            {
                dx = sz[0].GetDouble(); dy = sz[1].GetDouble(); dz = sz[2].GetDouble();
            }
            diag = WorldSeedParser.GetDouble(b, "diagonal_m");
        }
        if (diag <= 0 && (dx > 0 || dy > 0 || dz > 0)) diag = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        var maxDim = Math.Max(dx, Math.Max(dy, dz));
        return ([Math.Round(dx, 3), Math.Round(dy, 3), Math.Round(dz, 3)], maxDim, diag);
    }

    private static string Classify1000Rule(int budget, double ratio)
    {
        if (budget <= 0) return "unknown";
        if (ratio <= 1.0) return "pass";
        if (ratio <= 1.5) return "stretch";
        return "over";
    }

    private static HashSet<string> ListDirFileNames(string dir)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(dir)) return set;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir))
                set.Add(Path.GetFileName(f));
        }
        catch { }
        return set;
    }

    private static (string Status, IReadOnlyList<PropLodLevel> Levels) DetectLods(
        JsonElement root, HashSet<string> dirFiles, string assetName, int finalTris)
    {
        var levels = new List<PropLodLevel> { new("LOD0", finalTris, $"SM_{assetName}.fbx") };
        if (root.TryGetProperty("lods", out var lodsEl) && lodsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in lodsEl.EnumerateArray())
            {
                var lvl = WorldSeedParser.GetStr(item, "level");
                var t = WorldSeedParser.GetInt(item, "tris");
                var f = WorldSeedParser.GetStr(item, "file");
                if (!string.IsNullOrEmpty(lvl) && !lvl.Equals("LOD0", StringComparison.OrdinalIgnoreCase))
                    levels.Add(new(lvl.ToUpperInvariant(), t, f));
            }
        }
        else if (dirFiles.Count > 0)
        {
            for (int i = 1; i <= 3; i++)
            {
                var fName = $"SM_{assetName}_LOD{i}.fbx";
                if (dirFiles.Contains(fName))
                    levels.Add(new($"LOD{i}", 0, fName));
            }
        }
        string status = levels.Count >= 3 ? "ok" : levels.Count == 2 ? "partial" : "missing";
        return (status, levels);
    }

    private static (string Status, string Policy, IReadOnlyList<PropSharedMatSlot> Mats) DetectSharedMaterials(
        JsonElement root, string dir, HashSet<string> dirFiles, string assetName, Dictionary<string, IReadOnlyList<PropSharedMatSlot>> dryrunMaps)
    {
        string policy = "";
        if (root.TryGetProperty("provenance", out var prov) && prov.ValueKind == JsonValueKind.Object)
            policy = WorldSeedParser.GetStr(prov, "texture_policy");

        if (dirFiles.Contains("library-map.json"))
        {
            var mats = ParseLibraryMapFile(Path.Combine(dir, "library-map.json"));
            return ("converted", string.IsNullOrEmpty(policy) ? "shared_surface_library" : policy, mats);
        }

        if (policy.Contains("shared", StringComparison.OrdinalIgnoreCase))
            return ("converted", policy, Array.Empty<PropSharedMatSlot>());

        if (dryrunMaps.TryGetValue(assetName, out var dryMats) && dryMats.Count > 0)
            return ("mapped", string.IsNullOrEmpty(policy) ? "legacy_four_atlas" : policy, dryMats);

        return ("unconverted", string.IsNullOrEmpty(policy) ? "legacy_four_atlas" : policy, Array.Empty<PropSharedMatSlot>());
    }

    private static IReadOnlyList<string> ExtractStringArray(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
        var list = new List<string>();
        foreach (var item in arr.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                list.Add(item.GetString()!);
        return list;
    }

    private static IReadOnlyList<string> ExtractTextureFiles(JsonElement root)
    {
        var list = new List<string>();
        if (root.TryGetProperty("textures", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var f = WorldSeedParser.GetStr(item, "file");
                if (!string.IsNullOrEmpty(f)) list.Add(f);
            }
        }
        return list;
    }

    private static int[]? ParseIntArray(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() < 3) return null;
        return [arr[0].GetInt32(), arr[1].GetInt32(), arr[2].GetInt32()];
    }

    private static string? ExistingRel(string root, string rel)
    {
        if (string.IsNullOrWhiteSpace(rel)) return null;
        var full = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
        return File.Exists(full) ? full : null;
    }

    public static string MakeSlug(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.ToLowerInvariant())
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '-');
        return sb.ToString().Trim('-');
    }
}
