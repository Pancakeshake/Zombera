using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Services;

public sealed record PromptRecentImageDto(
    string Key,
    string Name,
    string Source,
    string Url,
    string DiskPath,
    string UpdatedUtc);

public sealed partial class PromptContextService
{
    private readonly ConcurrentDictionary<string, string> _artifactImageMap = new(StringComparer.OrdinalIgnoreCase);

    public PromptRecentImageDto[] GetRecentImages(int limit = 20)
    {
        limit = Math.Clamp(limit, 4, 40);
        var repo = _options.Config.RepoRoot;
        var stateRoot = _options.Config.StateRoot;
        var found = new List<(DateTime Ts, PromptRecentImageDto Dto)>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(DateTime ts, PromptRecentImageDto dto)
        {
            if (seenUrls.Add(dto.Url)) found.Add((ts, dto));
        }

        // 1. Recent chat/uploaded captures in stateRoot/media/chat/meta/*.json
        var metaDir = Path.Combine(stateRoot, "media", "chat", "meta");
        var blobDir = Path.Combine(stateRoot, "media", "chat", "blobs");
        if (Directory.Exists(metaDir))
        {
            foreach (var mf in Directory.EnumerateFiles(metaDir, "*.json").OrderByDescending(File.GetLastWriteTimeUtc).Take(20))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(mf, Encoding.UTF8));
                    var r = doc.RootElement;
                    var id = Path.GetFileNameWithoutExtension(mf);
                    var ext = r.TryGetProperty("ext", out var eEl) ? (eEl.GetString() ?? "png") : "png";
                    var alt = r.TryGetProperty("alt", out var aEl) ? (aEl.GetString() ?? "") : "";
                    var blob = Path.Combine(blobDir, $"{id}.{ext}");
                    if (!File.Exists(blob)) continue;
                    var rel = ToRepoRelativeOrFull(repo, blob);
                    var fi = new FileInfo(blob);
                    TryAdd(fi.LastWriteTimeUtc, new(
                        Key: id,
                        Name: string.IsNullOrWhiteSpace(alt) ? $"capture-{id[..Math.Min(8, id.Length)]}.{ext}" : alt,
                        Source: "Upload / Chat",
                        Url: $"/media/{id}",
                        DiskPath: rel,
                        UpdatedUtc: fi.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
                }
                catch { }
            }
        }

        // 2. Recent highlights.json captures
        var hlPath = Path.Combine(stateRoot, "usage", "highlights.json");
        if (File.Exists(hlPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(hlPath, Encoding.UTF8));
                var arrEl = doc.RootElement.TryGetProperty("highlights", out var h1) ? h1
                    : (doc.RootElement.TryGetProperty("items", out var h2) ? h2 : default);
                if (arrEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var it in arrEl.EnumerateArray().Take(20))
                    {
                        if (!it.TryGetProperty("images", out var imgs) || imgs.ValueKind != JsonValueKind.Array) continue;
                        var utcStr = it.TryGetProperty("utc", out var uEl) ? (uEl.GetString() ?? "") : "";
                        var ts = DateTime.TryParse(utcStr, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var parsed)
                            ? parsed : DateTime.UtcNow.AddHours(-1);
                        var thread = it.TryGetProperty("thread", out var tEl) ? (tEl.GetString() ?? "Highlight") : "Highlight";
                        foreach (var im in imgs.EnumerateArray())
                        {
                            var id = im.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                            if (id.Length != 64) continue;
                            var alt = im.TryGetProperty("alt", out var aEl) ? (aEl.GetString() ?? "") : "";
                            var blobPng = Path.Combine(blobDir, id + ".png");
                            var blobJpg = Path.Combine(blobDir, id + ".jpg");
                            var disk = File.Exists(blobPng) ? ToRepoRelativeOrFull(repo, blobPng)
                                : (File.Exists(blobJpg) ? ToRepoRelativeOrFull(repo, blobJpg) : $"artifacts/orch/media/chat/blobs/{id}.png");
                            TryAdd(ts, new(
                                Key: id,
                                Name: string.IsNullOrWhiteSpace(alt) ? $"{thread}-{id[..6]}.png" : alt,
                                Source: $"Highlight · {thread}",
                                Url: $"/media/{id}",
                                DiskPath: disk,
                                UpdatedUtc: ts.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
                        }
                    }
                }
            }
            catch { }
        }

        // 3. Recent road-regression screenshots
        var regDir = Path.Combine(repo, "artifacts", "orch", "road-regression");
        if (Directory.Exists(regDir))
        {
            foreach (var pf in Directory.EnumerateFiles(regDir, "*.png", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).Take(12))
            {
                try
                {
                    var fi = new FileInfo(pf);
                    var key = "art-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pf)))[..16].ToLowerInvariant();
                    _artifactImageMap[key] = pf;
                    var folder = Path.GetFileName(Path.GetDirectoryName(pf) ?? "");
                    TryAdd(fi.LastWriteTimeUtc, new(
                        Key: key,
                        Name: Path.GetFileName(pf),
                        Source: string.IsNullOrWhiteSpace(folder) ? "Road QA" : $"Road QA · {folder}",
                        Url: $"/api/prompt-context/recent-image?key={key}",
                        DiskPath: ToRepoRelativeOrFull(repo, pf),
                        UpdatedUtc: fi.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
                }
                catch { }
            }
        }

        return found.OrderByDescending(x => x.Ts).Take(limit).Select(x => x.Dto).ToArray();
    }

    public (bool Ok, byte[]? Bytes, string Mime) ReadRecentArtifactImage(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return (false, null, "application/octet-stream");
        if (!_artifactImageMap.TryGetValue(key.Trim(), out var fullPath))
        {
            GetRecentImages(24);
            if (!_artifactImageMap.TryGetValue(key.Trim(), out fullPath))
                return (false, null, "application/octet-stream");
        }
        if (!File.Exists(fullPath)) return (false, null, "application/octet-stream");
        var ext = Path.GetExtension(fullPath).ToLowerInvariant();
        var mime = ext switch { ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp", _ => "image/png" };
        return (true, File.ReadAllBytes(fullPath), mime);
    }

    private static string ToRepoRelativeOrFull(string repo, string fullPath)
    {
        var normRepo = Path.GetFullPath(repo).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var normFull = Path.GetFullPath(fullPath);
        return normFull.StartsWith(normRepo, StringComparison.OrdinalIgnoreCase)
            ? normFull[normRepo.Length..].Replace('\\', '/')
            : normFull.Replace('\\', '/');
    }
}
