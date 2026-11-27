using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record StaticFileResult(bool Ok, int StatusCode, string? Error, string? Mime, string? FilePath, string? ETag);

public sealed class BuildingLibraryService
{
    private const long MaxLayoutBytes = 512L * 1024L;
    private static readonly Regex IdRx = new("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.Compiled);
    private static readonly Dictionary<string, string> StaticMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "application/javascript; charset=utf-8",
        [".mjs"] = "application/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".txt"] = "text/plain; charset=utf-8",
        [".mtl"] = "text/plain; charset=utf-8",
        [".obj"] = "text/plain; charset=utf-8"
    };

    private readonly HubOptions _options;

    public BuildingLibraryService(HubOptions options) => _options = options;

    private string LibraryRoot => Path.Combine(_options.Config.RepoRoot, "artifacts", "offline-world", "building-library");
    private string LayoutsRoot => Path.Combine(LibraryRoot, "layouts");
    private string ModelsRoot => Path.Combine(LibraryRoot, "models");
    private string CustomRoot => Path.Combine(_options.HubDataDir, "custom-buildings");

    public bool IsValidId(string? id) => !string.IsNullOrWhiteSpace(id) && IdRx.IsMatch(id);

    public object GetCatalog()
    {
        var items = new List<object>();
        int cleanCount = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var catalogPath = Path.Combine(LibraryRoot, "catalog.json");
        if (File.Exists(catalogPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(catalogPath, Encoding.UTF8));
                if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in models.EnumerateObject().OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        if (!IsValidId(prop.Name)) continue;
                        var m = prop.Value;
                        var (isClean, ov, sh, rf, pr, checksText) = ReadChecks(m);
                        if (isClean) cleanCount++;
                        var objRel = m.TryGetProperty("obj", out var op) ? (op.GetString() ?? "") : "";
                        var hasObj = !string.IsNullOrWhiteSpace(objRel) && File.Exists(Path.Combine(LibraryRoot, objRel));
                        var name = m.TryGetProperty("name", out var np) ? (np.GetString() ?? prop.Name) : prop.Name;
                        var source = m.TryGetProperty("source", out var sp) ? (sp.GetString() ?? "") : "";
                        items.Add(new
                        {
                            id = prop.Name,
                            name,
                            clean = isClean,
                            overlaps = ov,
                            shell = sh,
                            roofs = rf,
                            partReuse = pr,
                            checksText,
                            hasObj,
                            isCustom = false,
                            source
                        });
                        seen.Add(prop.Name);
                    }
                }
            }
            catch { /* degrade to partial/custom list */ }
        }

        int customCount = AppendCustomCatalogItems(items, seen);
        return new
        {
            ok = true,
            available = items.Count > 0,
            count = items.Count,
            cleanCount,
            customCount,
            items
        };
    }

    public (int StatusCode, object Body) ReadLayout(string? id)
    {
        if (!IsValidId(id)) return (400, new { ok = false, error = "buildings: invalid id" });

        var customPath = Path.Combine(CustomRoot, id + ".json");
        if (IsSafeChildPath(customPath, CustomRoot) && File.Exists(customPath))
        {
            return ReadLayoutFile(customPath, id!, isCustom: true);
        }

        var libPath = Path.Combine(LayoutsRoot, id + ".json");
        if (IsSafeChildPath(libPath, LayoutsRoot) && File.Exists(libPath))
        {
            return ReadLayoutFile(libPath, id!, isCustom: false);
        }

        return (404, new { ok = false, error = "buildings: layout not found" });
    }

    public StaticFileResult ResolveObjFile(string? id)
    {
        if (!IsValidId(id)) return new(false, 400, "buildings: invalid id", null, null, null);
        var path = Path.Combine(ModelsRoot, id + ".obj");
        if (!IsSafeChildPath(path, ModelsRoot) || !File.Exists(path))
        {
            return new(false, 404, "buildings: assembled OBJ not found", null, null, null);
        }
        return new(true, 200, null, "text/plain; charset=utf-8", path, ComputeFileETag(path));
    }

    public StaticFileResult ResolveMtlFile()
    {
        var path = Path.Combine(ModelsRoot, "kit-materials.mtl");
        if (!IsSafeChildPath(path, ModelsRoot) || !File.Exists(path))
        {
            return new(false, 404, "buildings: kit-materials.mtl not found", null, null, null);
        }
        return new(true, 200, null, "text/plain; charset=utf-8", path, ComputeFileETag(path));
    }

    public StaticFileResult ResolveUmaCivilianGlb(string? variant)
    {
        var key = (variant ?? "").Trim().ToLowerInvariant();
        if (key is not ("male" or "male.glb" or "female" or "female.glb"))
        {
            return new(false, 400, "buildings: unknown UMA civilian variant", null, null, null);
        }
        var root = Path.Combine(_options.Config.RepoRoot, "artifacts", "master-body-export");
        var prefer = key.StartsWith("female", StringComparison.Ordinal) ? "UMA_Human_Female_Body.glb" : "UMA_Human_Male_Body.glb";
        var path = Path.Combine(root, prefer);
        if (!File.Exists(path)) path = Path.Combine(root, "UMA_Human_Male_Body.glb");
        if (!IsSafeChildPath(path, root) || !File.Exists(path))
        {
            return new(false, 404, "buildings: UMA civilian GLB not found", null, null, null);
        }
        return new(true, 200, null, "model/gltf-binary", path, ComputeFileETag(path));
    }

    public (int StatusCode, object Body) SaveCustomLayout(string? rawId, string? displayName, JsonElement layout, string actor)
    {
        var id = SanitizeId(rawId);
        if (!IsValidId(id)) return (400, new { ok = false, error = "custom layout id must be lowercase letters/digits/hyphens" });
        if (layout.ValueKind != JsonValueKind.Object) return (400, new { ok = false, error = "layout must be a JSON object" });

        var json = JsonSerializer.Serialize(layout, new JsonSerializerOptions { WriteIndented = true });
        if (Encoding.UTF8.GetByteCount(json) > MaxLayoutBytes)
        {
            return (413, new { ok = false, error = "layout exceeds 512 KB bound" });
        }

        Directory.CreateDirectory(CustomRoot);
        var target = Path.Combine(CustomRoot, id + ".json");
        if (!IsSafeChildPath(target, CustomRoot)) return (400, new { ok = false, error = "invalid custom layout path" });

        File.WriteAllText(target, json + "\n", new UTF8Encoding(false));
        var metaPath = Path.Combine(CustomRoot, id + ".meta.json");
        var meta = new
        {
            id,
            name = string.IsNullOrWhiteSpace(displayName) ? id : displayName.Trim(),
            savedBy = actor,
            savedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
        };
        File.WriteAllText(metaPath, JsonSerializer.Serialize(meta) + "\n", new UTF8Encoding(false));
        return (200, new { ok = true, id, name = meta.name, savedUtc = meta.savedUtc });
    }

    public (int StatusCode, object Body) DeleteCustomLayout(string? id)
    {
        if (!IsValidId(id)) return (400, new { ok = false, error = "invalid custom layout id" });
        var target = Path.Combine(CustomRoot, id + ".json");
        var metaPath = Path.Combine(CustomRoot, id + ".meta.json");
        if (!IsSafeChildPath(target, CustomRoot) || !File.Exists(target))
        {
            return (404, new { ok = false, error = "custom layout not found" });
        }
        File.Delete(target);
        if (File.Exists(metaPath)) File.Delete(metaPath);
        return (200, new { ok = true, id });
    }

    public StaticFileResult ResolveStaticViewerFile(string folderName, string? relPath)
    {
        if (folderName is not ("asset-viewer" or "building-viewer"))
        {
            return new(false, 404, "unknown viewer", null, null, null);
        }
        var root = Path.Combine(_options.Config.RepoRoot, "scripts", "orch", folderName);
        var cleanRel = string.IsNullOrWhiteSpace(relPath) ? "index.html" : relPath.TrimStart('/', '\\');
        var full = Path.Combine(root, cleanRel.Replace('/', Path.DirectorySeparatorChar));
        if (!IsSafeChildPath(full, root) || !File.Exists(full))
        {
            return new(false, 404, "viewer asset not found", null, null, null);
        }
        var ext = Path.GetExtension(full);
        if (!StaticMimes.TryGetValue(ext, out var mime))
        {
            return new(false, 403, "unsupported file type", null, null, null);
        }
        return new(true, 200, null, mime, full, ComputeFileETag(full));
    }

    private int AppendCustomCatalogItems(List<object> items, HashSet<string> seen)
    {
        if (!Directory.Exists(CustomRoot)) return 0;
        int added = 0;
        foreach (var file in Directory.GetFiles(CustomRoot, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (file.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase)) continue;
            var id = Path.GetFileNameWithoutExtension(file);
            if (!IsValidId(id)) continue;
            string name = id;
            string savedBy = "";
            var metaFile = Path.Combine(CustomRoot, id + ".meta.json");
            if (File.Exists(metaFile))
            {
                try
                {
                    using var mdoc = JsonDocument.Parse(File.ReadAllText(metaFile, Encoding.UTF8));
                    if (mdoc.RootElement.TryGetProperty("name", out var np)) name = np.GetString() ?? id;
                    if (mdoc.RootElement.TryGetProperty("savedBy", out var sp)) savedBy = sp.GetString() ?? "";
                }
                catch { }
            }
            items.Insert(0, new
            {
                id,
                name,
                clean = true,
                overlaps = 0,
                shell = 0,
                roofs = 0,
                partReuse = 0,
                checksText = "",
                hasObj = seen.Contains(id) && File.Exists(Path.Combine(ModelsRoot, id + ".obj")),
                isCustom = true,
                source = string.IsNullOrEmpty(savedBy) ? "custom layout" : $"custom ({savedBy})"
            });
            added++;
        }
        return added;
    }

    private static (bool Clean, int Ov, int Sh, int Rf, int Pr, string Text) ReadChecks(JsonElement m)
    {
        if (!m.TryGetProperty("checks", out var c)) return (true, 0, 0, 0, 0, "");
        if (c.ValueKind == JsonValueKind.String)
        {
            var txt = c.GetString() ?? "";
            var clean = !txt.Contains("FAIL", StringComparison.OrdinalIgnoreCase) && !txt.Contains("flagged", StringComparison.OrdinalIgnoreCase);
            return (clean, clean ? 0 : 1, 0, 0, 0, txt);
        }
        if (c.ValueKind != JsonValueKind.Object) return (true, 0, 0, 0, 0, "");
        int ov = ReadInt(c, "check_overlaps");
        int sh = ReadInt(c, "check_layout_shell");
        int rf = ReadInt(c, "check_layout_roofs");
        int pr = ReadInt(c, "check_part_reuse");
        return (ov == 0 && sh == 0 && rf == 0, ov, sh, rf, pr, "");
    }

    private static int ReadInt(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

    private static (int StatusCode, object Body) ReadLayoutFile(string filePath, string id, bool isCustom)
    {
        try
        {
            var fi = new FileInfo(filePath);
            if (fi.Length > MaxLayoutBytes) return (413, new { ok = false, error = "layout file too large" });
            using var doc = JsonDocument.Parse(File.ReadAllText(filePath, Encoding.UTF8));
            return (200, new { ok = true, id, isCustom, layout = doc.RootElement.Clone() });
        }
        catch { return (500, new { ok = false, error = "invalid layout JSON" }); }
    }

    private static string SanitizeId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var clean = Regex.Replace(raw.Trim().ToLowerInvariant(), @"[^a-z0-9-]+", "-").Trim('-');
        return clean.Length <= 64 ? clean : clean[..64].TrimEnd('-');
    }

    private static string ComputeFileETag(string path)
    {
        var fi = new FileInfo(path);
        var raw = $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}";
        return "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16].ToLowerInvariant() + "\"";
    }

    private static bool IsSafeChildPath(string path, string rootDir)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
            if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }
        catch { return false; }
    }
}
