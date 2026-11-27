using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record MediaReadResult(bool Ok, int StatusCode, string? Error, string? Mime, byte[]? Bytes);

public sealed record MediaUploadResult(
    bool Ok,
    int StatusCode,
    string? Error,
    string? Id,
    string? Mime,
    string? Ext,
    long Bytes,
    string? Alt,
    string? BlobPath);

public sealed class OrchMediaService
{
    private const long MaxUploadBytes = 4L * 1024L * 1024L;
    private const long MaxControlImageBytes = 8L * 1024L * 1024L;
    private static readonly Regex Sha256Rx = new("^[a-f0-9]{64}$", RegexOptions.Compiled);
    private static readonly Regex ChainIdRx = new(@"^seed-\d{1,6}$", RegexOptions.Compiled);
    private static readonly Regex LayoutIdRx = new("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.Compiled);
    private static readonly Dictionary<string, string> MimeToExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/png"] = "png",
        ["image/jpeg"] = "jpg",
        ["image/webp"] = "webp",
        ["image/gif"] = "gif"
    };

    private readonly HubOptions _options;

    public OrchMediaService(HubOptions options) => _options = options;

    private string ChatMediaRoot => Path.Combine(_options.Config.StateRoot, "media", "chat");
    private string BlobDir => Path.Combine(ChatMediaRoot, "blobs");
    private string MetaDir => Path.Combine(ChatMediaRoot, "meta");

    public MediaReadResult ReadChatMedia(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !Sha256Rx.IsMatch(id))
        {
            return new(false, 400, "media: invalid id", null, null);
        }

        var metaPath = Path.Combine(MetaDir, id + ".json");
        if (!IsSafeChildPath(metaPath, MetaDir) || !File.Exists(metaPath))
        {
            return new(false, 404, "media: not found", null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(metaPath, Encoding.UTF8));
            var root = doc.RootElement;
            var mime = root.TryGetProperty("mime", out var mProp) ? (mProp.GetString() ?? "") : "";
            var ext = root.TryGetProperty("ext", out var eProp) ? (eProp.GetString() ?? "") : "";
            if (!MimeToExt.TryGetValue(mime, out var expectedExt) || !string.Equals(ext, expectedExt, StringComparison.OrdinalIgnoreCase))
            {
                return new(false, 404, "media: invalid metadata", null, null);
            }

            var blobPath = Path.Combine(BlobDir, $"{id}.{expectedExt}");
            if (!IsSafeChildPath(blobPath, BlobDir) || !File.Exists(blobPath))
            {
                return new(false, 404, "media: blob missing", null, null);
            }

            var bytes = File.ReadAllBytes(blobPath);
            return new(true, 200, null, mime, bytes);
        }
        catch
        {
            return new(false, 500, "media: read error", null, null);
        }
    }

    public MediaUploadResult SaveUploadedImage(string? name, string? mime, string? base64Data, string actor)
    {
        var cleanMime = (mime ?? string.Empty).Trim().ToLowerInvariant();
        if (!MimeToExt.TryGetValue(cleanMime, out var expectedExt))
        {
            return new(false, 400, "upload MIME must be PNG, JPEG, WebP or GIF", null, null, null, 0, null, null);
        }

        if (string.IsNullOrWhiteSpace(base64Data) || base64Data.Length > 6_000_000)
        {
            return new(false, 400, "upload image payload missing or too large", null, null, null, 0, null, null);
        }

        byte[] raw;
        try { raw = Convert.FromBase64String(base64Data.Trim()); }
        catch { return new(false, 400, "upload data is not valid base64", null, null, null, 0, null, null); }

        if (raw.Length == 0 || raw.Length > MaxUploadBytes)
        {
            return new(false, 413, "upload image exceeds 4 MiB limit", null, null, null, raw.Length, null, null);
        }

        var detected = DetectMagic(raw);
        if (detected is null || !string.Equals(detected.Value.Mime, cleanMime, StringComparison.OrdinalIgnoreCase))
        {
            return new(false, 400, "upload bytes do not match declared image MIME type", null, null, null, raw.Length, null, null);
        }

        var hash = Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
        Directory.CreateDirectory(BlobDir);
        Directory.CreateDirectory(MetaDir);

        var blobPath = Path.Combine(BlobDir, $"{hash}.{expectedExt}");
        var metaPath = Path.Combine(MetaDir, $"{hash}.json");
        if (!IsSafeChildPath(blobPath, BlobDir) || !IsSafeChildPath(metaPath, MetaDir))
        {
            return new(false, 400, "upload path rejected", null, null, null, raw.Length, null, null);
        }

        if (!File.Exists(blobPath))
        {
            File.WriteAllBytes(blobPath, raw);
        }

        var safeAlt = SanitizeFileName(name);
        var metaObj = new
        {
            id = hash,
            mime = cleanMime,
            ext = expectedExt,
            bytes = (long)raw.Length,
            alt = safeAlt,
            caption = $"Uploaded via Hub by {actor}",
            source = "user-upload",
            sourceKind = "upload",
            stagedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
        };
        File.WriteAllText(metaPath, JsonSerializer.Serialize(metaObj) + "\n", new UTF8Encoding(false));

        return new(true, 200, null, hash, cleanMime, expectedExt, raw.Length, safeAlt, blobPath);
    }

    public MediaReadResult ReadControlMedia(string? kind, string? id)
    {
        if (!string.Equals(kind, "chain-map", StringComparison.Ordinal))
        {
            return new(false, 400, "control-media: unsupported kind", null, null);
        }
        if (string.IsNullOrWhiteSpace(id) || !ChainIdRx.IsMatch(id))
        {
            return new(false, 400, "control-media: invalid map id", null, null);
        }

        var imgRoot = Path.Combine(_options.Config.RepoRoot, "artifacts", "offline-world", "chain", "img");
        var filePath = Path.Combine(imgRoot, $"chain-{id}.png");
        if (!IsSafeChildPath(filePath, imgRoot) || !File.Exists(filePath))
        {
            return new(false, 404, "control-media: map image not found", null, null);
        }

        var fi = new FileInfo(filePath);
        if (fi.Length <= 0 || fi.Length > MaxControlImageBytes)
        {
            return new(false, 413, "control-media: map image exceeds 8 MiB bound", null, null);
        }
        return new(true, 200, null, "image/png", File.ReadAllBytes(filePath));
    }

    public (int StatusCode, object Body) ReadControlBuildingLayout(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || !LayoutIdRx.IsMatch(id))
        {
            return (400, new { ok = false, error = "control-layout: invalid building id" });
        }

        var layoutsRoot = Path.Combine(_options.Config.RepoRoot, "artifacts", "offline-world", "building-library", "layouts");
        var filePath = Path.Combine(layoutsRoot, id + ".json");
        if (!IsSafeChildPath(filePath, layoutsRoot) || !File.Exists(filePath))
        {
            return (404, new { ok = false, error = "control-layout: building layout not found" });
        }

        try
        {
            var fi = new FileInfo(filePath);
            if (fi.Length > 262_144) return (413, new { ok = false, error = "control-layout: file too large" });
            using var doc = JsonDocument.Parse(File.ReadAllText(filePath, Encoding.UTF8));
            return (200, new { ok = true, id, layout = doc.RootElement.Clone() });
        }
        catch
        {
            return (500, new { ok = false, error = "control-layout: invalid layout JSON" });
        }
    }

    public static (string Mime, string Ext)? DetectMagic(byte[] b)
    {
        if (b.Length < 12) return null;
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 &&
            b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A)
        {
            return ("image/png", "png");
        }
        if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ("image/jpeg", "jpg");
        var head = Encoding.ASCII.GetString(b, 0, 6);
        if (head is "GIF87a" or "GIF89a") return ("image/gif", "gif");
        if (b.Length >= 16 && Encoding.ASCII.GetString(b, 0, 4) == "RIFF" && Encoding.ASCII.GetString(b, 8, 4) == "WEBP")
        {
            return ("image/webp", "webp");
        }
        return null;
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

    private static string SanitizeFileName(string? raw)
    {
        var baseName = Path.GetFileName((raw ?? "image.png").Replace('\\', '/'));
        var clean = Regex.Replace(baseName, @"[^A-Za-z0-9._ -]", "_").Trim(' ', '.');
        if (string.IsNullOrEmpty(clean) || clean is "." or "..") clean = "image.png";
        return clean.Length <= 120 ? clean : clean[..120];
    }
}
