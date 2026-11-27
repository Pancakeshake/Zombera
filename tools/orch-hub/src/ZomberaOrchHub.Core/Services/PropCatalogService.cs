using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record PropQueryArgs(
    string? Query,
    string? Category,
    string? Rule1000,
    string? Lod,
    string? Shared,
    string? Stage,
    string? Slot,
    string? Sort,
    int Page,
    int PageSize,
    bool ForceRefresh);

public sealed partial class PropCatalogService
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);
    private static readonly Dictionary<string, string> StaticMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "application/javascript; charset=utf-8",
        [".mjs"] = "application/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".svg"] = "image/svg+xml",
        [".fbx"] = "application/octet-stream",
        [".glb"] = "model/gltf-binary"
    };

    private readonly HubOptions _options;
    private readonly string? _condranOverride;
    private readonly string? _propConvOverride;
    private readonly string? _sharedLibWorkOverride;
    private readonly object _sync = new();
    private DateTime _cachedAtUtc = DateTime.MinValue;
    private PropCatalogSnapshot? _snapshot;

    public PropCatalogService(HubOptions options) : this(options, null, null, null) { }

    public PropCatalogService(
        HubOptions options,
        string? condranAssetsRootOverride,
        string? propConversionRootOverride,
        string? propsSharedLibRootOverride)
    {
        _options = options;
        _condranOverride = condranAssetsRootOverride;
        _propConvOverride = propConversionRootOverride;
        _sharedLibWorkOverride = propsSharedLibRootOverride;
    }

    public object QueryProps(PropQueryArgs q)
    {
        var snap = GetOrRefresh(q.ForceRefresh);
        IEnumerable<PropRecord> items = snap.Props;

        if (!string.IsNullOrWhiteSpace(q.Category) && !q.Category.Equals("all", StringComparison.OrdinalIgnoreCase))
            items = items.Where(p => p.Category.Equals(q.Category, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(q.Rule1000) && !q.Rule1000.Equals("all", StringComparison.OrdinalIgnoreCase))
            items = items.Where(p => p.Rule1000Status.Equals(q.Rule1000, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(q.Lod) && !q.Lod.Equals("all", StringComparison.OrdinalIgnoreCase))
            items = items.Where(p => p.LodStatus.Equals(q.Lod, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(q.Shared) && !q.Shared.Equals("all", StringComparison.OrdinalIgnoreCase))
            items = items.Where(p => p.SharedMatStatus.Equals(q.Shared, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(q.Stage) && !q.Stage.Equals("all", StringComparison.OrdinalIgnoreCase))
            items = items.Where(p => p.Stage.Equals(q.Stage, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(q.Slot))
            items = items.Where(p => p.SharedMaterials.Any(m => m.Slot.Equals(q.Slot, StringComparison.OrdinalIgnoreCase)));
        if (!string.IsNullOrWhiteSpace(q.Query))
        {
            var term = q.Query.Trim();
            items = items.Where(p => MatchesSearch(p, term));
        }

        var sorted = ApplySort(items, q.Sort).ToList();
        int pageSize = Math.Clamp(q.PageSize <= 0 ? 48 : q.PageSize, 12, 200);
        int totalPages = Math.Max(1, (int)Math.Ceiling(sorted.Count / (double)pageSize));
        int page = Math.Clamp(q.Page <= 0 ? 1 : q.Page, 1, totalPages);
        var slice = sorted.Skip((page - 1) * pageSize).Take(pageSize).Select(p => p.ToCardDto()).ToList();

        return new
        {
            ok = true,
            generatedUtc = snap.GeneratedUtc,
            summary = snap.SummaryDto,
            categories = snap.CategoriesDto,
            totalFiltered = sorted.Count,
            page,
            pageSize,
            totalPages,
            items = slice
        };
    }

    public (int StatusCode, object Body) GetPropDetail(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return (400, new { ok = false, error = "props: invalid id" });
        var snap = GetOrRefresh(forceRefresh: false);
        if (!snap.PropsById.TryGetValue(id, out var prop))
            return (404, new { ok = false, error = "props: item not found" });
        return (200, prop.ToDetailDto());
    }

    public StaticFileResult ResolvePropPreview(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return new(false, 400, "props: invalid id", null, null, null);
        var snap = GetOrRefresh(forceRefresh: false);
        if (!snap.PropsById.TryGetValue(id, out var prop) || string.IsNullOrEmpty(prop.PreviewPath) || !File.Exists(prop.PreviewPath))
            return new(false, 404, "props: preview not found", null, null, null);
        return new(true, 200, null, "image/png", prop.PreviewPath, ComputeETag(prop.PreviewPath));
    }

    public StaticFileResult ResolvePropFbx(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return new(false, 400, "props: invalid id", null, null, null);
        var snap = GetOrRefresh(forceRefresh: false);
        if (!snap.PropsById.TryGetValue(id, out var prop) || string.IsNullOrEmpty(prop.FbxPath) || !File.Exists(prop.FbxPath))
            return new(false, 404, "props: fbx not found", null, null, null);
        return new(true, 200, null, "application/octet-stream", prop.FbxPath, ComputeETag(prop.FbxPath));
    }

    public StaticFileResult ResolvePropTexture(string? id, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(fileName))
            return new(false, 400, "props: invalid texture request", null, null, null);
        if (fileName.Contains("..", StringComparison.Ordinal) || fileName.Contains('/') || fileName.Contains('\\'))
            return new(false, 400, "props: invalid texture filename", null, null, null);

        var snap = GetOrRefresh(forceRefresh: false);
        if (!snap.PropsById.TryGetValue(id, out var prop) || string.IsNullOrEmpty(prop.PropDir))
            return new(false, 404, "props: item not found", null, null, null);

        var direct = Path.Combine(prop.PropDir, fileName);
        var subTex = Path.Combine(prop.PropDir, "Textures", fileName);
        var chosen = File.Exists(direct) ? direct : (File.Exists(subTex) ? subTex : null);
        if (chosen is null || !IsSafeChildPath(chosen, prop.PropDir))
            return new(false, 404, "props: texture not found", null, null, null);

        var ext = Path.GetExtension(chosen);
        if (!StaticMimes.TryGetValue(ext, out var mime) || !mime.StartsWith("image/", StringComparison.Ordinal))
            return new(false, 403, "props: file type not allowed", null, null, null);
        return new(true, 200, null, mime, chosen, ComputeETag(chosen));
    }

    public object GetSharedMaterialLibrary(bool forceRefresh = false)
    {
        var snap = GetOrRefresh(forceRefresh);
        var mappedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var convCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in snap.Props)
        {
            foreach (var slot in p.SharedMaterials.Select(m => m.Slot).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (p.SharedMatStatus == "converted") convCounts[slot] = convCounts.GetValueOrDefault(slot) + 1;
                else mappedCounts[slot] = mappedCounts.GetValueOrDefault(slot) + 1;
            }
        }

        var groups = snap.SharedSlots.GroupBy(s => s.Group, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var rep = g.FirstOrDefault(s => !string.IsNullOrEmpty(s.AlbedoPath));
                return new
                {
                    name = g.Key,
                    count = g.Count(),
                    previewUrl = rep is not null
                        ? $"/api/props/shared-materials/tex/{Uri.EscapeDataString(rep.Group)}/{Uri.EscapeDataString(rep.Slot)}/albedo"
                        : ""
                };
            }).ToList();

        return new
        {
            ok = true,
            generatedUtc = snap.GeneratedUtc,
            slotCount = snap.SharedSlots.Count,
            coreSlotCount = snap.SharedSlots.Count(s => s.SourceSet == "core"),
            vehicleSlotCount = snap.SharedSlots.Count(s => s.SourceSet == "vehicle"),
            capSlots = 250,
            paletteCount = snap.Palette.Count,
            groups,
            slots = snap.SharedSlots.Select(s => s.ToDto(mappedCounts.GetValueOrDefault(s.Slot), convCounts.GetValueOrDefault(s.Slot))).ToList(),
            palette = snap.Palette.Select(t => new { name = t.Name, rgb = t.Rgb, source = t.Source, uses = t.Uses }).ToList()
        };
    }

    public StaticFileResult ResolveSharedMaterialTexture(string? group, string? slot, string? kind)
    {
        if (string.IsNullOrWhiteSpace(group) || string.IsNullOrWhiteSpace(slot) || string.IsNullOrWhiteSpace(kind))
            return new(false, 400, "shared-materials: invalid params", null, null, null);
        var snap = GetOrRefresh(forceRefresh: false);
        var key = $"{group}/{slot}";
        if (!snap.SlotsByKey.TryGetValue(key, out var info))
            return new(false, 404, "shared-materials: slot not found", null, null, null);

        string? path = kind.Trim().ToLowerInvariant() switch
        {
            "albedo" => info.AlbedoPath,
            "normal" => info.NormalPath,
            "mask" => info.MaskPath,
            _ => null
        };
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return new(false, 404, "shared-materials: texture not found", null, null, null);
        return new(true, 200, null, "image/png", path, ComputeETag(path));
    }

    public StaticFileResult ResolveStaticViewerFile(string? relPath)
    {
        var baseDir = Path.Combine(_options.Config.RepoRoot, "scripts", "orch", "prop-catalog");
        var clean = (relPath ?? "").Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrEmpty(clean)) clean = "index.html";
        if (clean.Contains("..", StringComparison.Ordinal) || clean.IndexOfAny([':', '*', '?', '"', '<', '>', '|']) >= 0)
            return new(false, 400, "prop-catalog: invalid path", null, null, null);
        var full = Path.GetFullPath(Path.Combine(baseDir, clean.Replace('/', Path.DirectorySeparatorChar)));
        if (!IsSafeChildPath(full, baseDir))
            return new(false, 400, "prop-catalog: outside root", null, null, null);
        if (!File.Exists(full))
            return new(false, 404, "prop-catalog: file not found", null, null, null);
        if (!StaticMimes.TryGetValue(Path.GetExtension(full), out var mime))
            return new(false, 403, "prop-catalog: extension blocked", null, null, null);
        return new(true, 200, null, mime, full, ComputeETag(full));
    }

    public void WarmUpInBackground()
    {
        _ = Task.Run(() =>
        {
            try { GetOrRefresh(forceRefresh: false); } catch { }
        });
    }

    private PropCatalogSnapshot GetOrRefresh(bool forceRefresh)
    {
        var current = _snapshot;
        if (!forceRefresh && current is not null && (DateTime.UtcNow - _cachedAtUtc) < CacheTtl)
            return current;

        lock (_sync)
        {
            if (!forceRefresh && _snapshot is not null && (DateTime.UtcNow - _cachedAtUtc) < CacheTtl)
                return _snapshot;
            _snapshot = ScanCatalog();
            _cachedAtUtc = DateTime.UtcNow;
            return _snapshot;
        }
    }

    private PropCatalogSnapshot ScanCatalog()
    {
        var condranRoot = ResolveDir(_condranOverride, "CONDRAN_ASSETS_ROOT", @"A:\Condran_Game_Assets");
        var propConvRoot = ResolveDir(_propConvOverride, "ORCH_PROP_CONVERSION_ROOT", @"A:\ZomberaTemp\prop-conversion");
        var sharedWorkRoot = ResolveDir(_sharedLibWorkOverride, "ORCH_PROPS_SHARED_LIB_ROOT", @"A:\ZomberaTemp\props-shared-library");

        var dryrunMaps = LoadDryrunMaps(sharedWorkRoot);
        var props = new List<PropRecord>(2600);
        var seenStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrEmpty(condranRoot))
            ScanGameReadyProps(Path.Combine(condranRoot, "Condran_Game_Ready", "Props"), dryrunMaps, props, seenStems);

        if (!string.IsNullOrEmpty(propConvRoot))
            ScanUnconvertedRenders(Path.Combine(propConvRoot, "catalog-coverage", "renders"), props, seenStems);

        var sslDir = string.IsNullOrEmpty(condranRoot) ? "" : Path.Combine(condranRoot, "Condran_Material_Texture", "Shared_Surface_Library");
        var sharedSlots = Directory.Exists(sslDir) ? PropCatalogParser.ParseSharedSlots(sslDir) : [];
        var palette = Directory.Exists(sslDir) ? PropCatalogParser.ParsePalette(sslDir) : [];

        return BuildSnapshot(props, sharedSlots, palette);
    }

    private static Dictionary<string, IReadOnlyList<PropSharedMatSlot>> LoadDryrunMaps(string? sharedWorkRoot)
    {
        var dict = new ConcurrentDictionary<string, IReadOnlyList<PropSharedMatSlot>>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(sharedWorkRoot)) return new Dictionary<string, IReadOnlyList<PropSharedMatSlot>>(StringComparer.OrdinalIgnoreCase);
        var mapDir = Path.Combine(sharedWorkRoot, "dryrun", "library-map");
        if (!Directory.Exists(mapDir)) return new Dictionary<string, IReadOnlyList<PropSharedMatSlot>>(StringComparer.OrdinalIgnoreCase);
        Parallel.ForEach(Directory.EnumerateFiles(mapDir, "*.json"), new ParallelOptions { MaxDegreeOfParallelism = 8 }, f =>
        {
            var mats = PropCatalogParser.ParseLibraryMapFile(f);
            if (mats.Count > 0) dict[Path.GetFileNameWithoutExtension(f)] = mats;
        });
        return new Dictionary<string, IReadOnlyList<PropSharedMatSlot>>(dict, StringComparer.OrdinalIgnoreCase);
    }

    private static void ScanGameReadyProps(
        string grPropsDir,
        Dictionary<string, IReadOnlyList<PropSharedMatSlot>> dryrunMaps,
        List<PropRecord> target,
        HashSet<string> seenStems)
    {
        if (!Directory.Exists(grPropsDir)) return;
        var jobs = new List<(string JsonPath, string Cat, string Sub)>(2600);
        foreach (var catDir in Directory.EnumerateDirectories(grPropsDir))
        {
            var catName = Path.GetFileName(catDir);
            foreach (var subDir in Directory.EnumerateDirectories(catDir))
            {
                var subName = Path.GetFileName(subDir);
                foreach (var propDir in Directory.EnumerateDirectories(subDir))
                {
                    var assetName = Path.GetFileName(propDir);
                    jobs.Add((Path.Combine(propDir, assetName + ".json"), catName, subName));
                }
            }
        }

        var bag = new ConcurrentBag<PropRecord>();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 8 }, job =>
        {
            var rec = PropCatalogParser.ParseGameReadyProp(job.JsonPath, job.Cat, job.Sub, dryrunMaps);
            if (rec is not null) bag.Add(rec);
        });

        foreach (var rec in bag)
        {
            target.Add(rec);
            if (!string.IsNullOrEmpty(rec.SourceRelpath))
                seenStems.Add(Path.GetFileNameWithoutExtension(rec.SourceRelpath));
        }
    }

    private static void ScanUnconvertedRenders(string rendersDir, List<PropRecord> target, HashSet<string> seenStems)
    {
        if (!Directory.Exists(rendersDir)) return;
        foreach (var fi in new DirectoryInfo(rendersDir).EnumerateFiles("*.png"))
        {
            var baseName = Path.GetFileNameWithoutExtension(fi.Name);
            var idx = baseName.IndexOf("__", StringComparison.Ordinal);
            var cat = idx > 0 ? ToTitle(baseName[..idx]) : "Uncategorized";
            var stem = idx > 0 ? baseName[(idx + 2)..] : baseName;
            if (seenStems.Contains(stem)) continue;

            target.Add(new PropRecord(
                Id: "render-" + PropCatalogParser.MakeSlug(baseName),
                AssetName: stem,
                Category: cat,
                Subcategory: "Source Render",
                Stage: "render-only",
                Tool: "blender_source_render",
                Status: "UNCONVERTED",
                SourceRelpath: $"{cat}\\{stem}.fbx",
                PublishTime: fi.LastWriteTimeUtc.ToString("o"),
                SourceTris: 0, FinalTris: 0, ReductionPct: 0,
                SizeM: [0, 0, 0], MaxDimM: 0, DiagonalM: 0,
                Rule1000Budget: 0, Diag1000Budget: 0, TrisPerMeter: 0, Rule1000Ratio: 0,
                Rule1000Status: "unknown", LodStatus: "missing", LodLevels: Array.Empty<PropLodLevel>(),
                Lod1Target: 0, Lod2Target: 0, SharedMatStatus: "unconverted", TexturePolicy: "source_unconverted",
                SharedMaterials: Array.Empty<PropSharedMatSlot>(), Flags: ["source_render"], TextureFiles: Array.Empty<string>(),
                PreviewPath: fi.FullName, FbxPath: null, PropDir: null));
        }
    }

    private static PropCatalogSnapshot BuildSnapshot(
        List<PropRecord> props,
        List<SharedMaterialSlotInfo> sharedSlots,
        List<PaletteTintInfo> palette)
    {
        var byId = new Dictionary<string, PropRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in props) byId[p.Id] = p;

        var gr = props.Where(p => p.Stage == "game-ready").ToList();
        var tpmList = gr.Where(p => p.TrisPerMeter > 0).Select(p => p.TrisPerMeter).OrderBy(x => x).ToList();
        double medianTpm = tpmList.Count > 0 ? Math.Round(tpmList[tpmList.Count / 2], 1) : 0;

        var summary = new
        {
            totalProps = props.Count,
            gameReadyCount = gr.Count,
            renderOnlyCount = props.Count - gr.Count,
            pass1000Count = gr.Count(p => p.Rule1000Status == "pass"),
            stretch1000Count = gr.Count(p => p.Rule1000Status == "stretch"),
            over1000Count = gr.Count(p => p.Rule1000Status == "over"),
            lodOkCount = gr.Count(p => p.LodStatus == "ok"),
            lodPartialCount = gr.Count(p => p.LodStatus == "partial"),
            lodMissingCount = gr.Count(p => p.LodStatus == "missing"),
            sharedConvertedCount = gr.Count(p => p.SharedMatStatus == "converted"),
            sharedMappedCount = gr.Count(p => p.SharedMatStatus == "mapped"),
            sharedUnconvertedCount = gr.Count(p => p.SharedMatStatus == "unconverted"),
            medianTrisPerMeter = medianTpm,
            totalSharedSlots = sharedSlots.Count,
            totalPaletteTints = palette.Count
        };

        var categories = props.GroupBy(p => p.Category, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var rep = g.FirstOrDefault(p => p.HasPreview);
                return (object)new
                {
                    name = g.Key,
                    count = g.Count(),
                    previewUrl = rep is not null ? $"/api/props/item/{Uri.EscapeDataString(rep.Id)}/preview" : ""
                };
            }).ToList();

        var slotsByKey = new Dictionary<string, SharedMaterialSlotInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sharedSlots) slotsByKey[$"{s.Group}/{s.Slot}"] = s;

        return new PropCatalogSnapshot(DateTime.UtcNow.ToString("o"), props, byId, sharedSlots, slotsByKey, palette, summary, categories);
    }

    private static bool MatchesSearch(PropRecord p, string term) =>
        p.AssetName.Contains(term, StringComparison.OrdinalIgnoreCase)
        || p.Category.Contains(term, StringComparison.OrdinalIgnoreCase)
        || p.Subcategory.Contains(term, StringComparison.OrdinalIgnoreCase)
        || p.SourceRelpath.Contains(term, StringComparison.OrdinalIgnoreCase)
        || p.SharedMaterials.Any(m => m.Slot.Contains(term, StringComparison.OrdinalIgnoreCase) || m.Tint.Contains(term, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<PropRecord> ApplySort(IEnumerable<PropRecord> items, string? sort) =>
        (sort ?? "name").Trim().ToLowerInvariant() switch
        {
            "tris-desc" => items.OrderByDescending(p => p.FinalTris).ThenBy(p => p.AssetName, StringComparer.OrdinalIgnoreCase),
            "tris-asc" => items.OrderBy(p => p.FinalTris).ThenBy(p => p.AssetName, StringComparer.OrdinalIgnoreCase),
            "ratio-desc" => items.OrderByDescending(p => p.Rule1000Ratio).ThenByDescending(p => p.FinalTris),
            "ratio-asc" => items.OrderBy(p => p.Rule1000Ratio <= 0 ? double.MaxValue : p.Rule1000Ratio).ThenBy(p => p.AssetName, StringComparer.OrdinalIgnoreCase),
            "size-desc" => items.OrderByDescending(p => p.MaxDimM).ThenBy(p => p.AssetName, StringComparer.OrdinalIgnoreCase),
            "newest" => items.OrderByDescending(p => p.PublishTime, StringComparer.OrdinalIgnoreCase),
            _ => items.OrderBy(p => p.AssetName, StringComparer.OrdinalIgnoreCase)
        };

    private static string? ResolveDir(string? overrideVal, string envName, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(overrideVal)) return Directory.Exists(overrideVal) ? Path.GetFullPath(overrideVal) : null;
        var env = Environment.GetEnvironmentVariable(envName);
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return Path.GetFullPath(env);
        return Directory.Exists(fallback) ? fallback : null;
    }

    private static string ToTitle(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static bool IsSafeChildPath(string fullPath, string rootDir)
    {
        var normRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(fullPath).StartsWith(normRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string ComputeETag(string path)
    {
        var info = new FileInfo(path);
        return "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{info.Length}:{info.LastWriteTimeUtc.Ticks}")))[..16] + "\"";
    }

    private sealed record PropCatalogSnapshot(
        string GeneratedUtc,
        List<PropRecord> Props,
        Dictionary<string, PropRecord> PropsById,
        List<SharedMaterialSlotInfo> SharedSlots,
        Dictionary<string, SharedMaterialSlotInfo> SlotsByKey,
        List<PaletteTintInfo> Palette,
        object SummaryDto,
        List<object> CategoriesDto);
}
