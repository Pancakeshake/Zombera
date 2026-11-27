using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public delegate bool ImageResizeDelegate(string sourcePath, string destPath, int maxEdgePx, int jpegQuality);

public sealed class ImageThumbnailService
{
    private readonly HubOptions _options;
    private readonly ImageResizeDelegate? _resizer;
    private readonly SemaphoreSlim _gate = new(4, 4);
    private readonly ConcurrentDictionary<string, string> _memPath = new(StringComparer.Ordinal);

    public ImageThumbnailService(HubOptions options, ImageResizeDelegate? resizer = null)
    {
        _options = options;
        _resizer = resizer;
    }

    private string CacheDir => Path.Combine(_options.HubDataDir, "thumb-cache");

    public StaticFileResult ResolveThumbnail(StaticFileResult source, int requestedMaxEdge)
    {
        if (!source.Ok || string.IsNullOrEmpty(source.FilePath) || _resizer is null)
            return source;

        if (requestedMaxEdge <= 0 || requestedMaxEdge >= 1024)
            return source;

        // Quantize requested widths to a few canonical buckets so cache hit rate stays near 100%.
        int bucket = requestedMaxEdge switch
        {
            <= 96 => 96,
            <= 160 => 160,
            <= 256 => 256,
            _ => 384
        };
        return ResolveBucketed(source, bucket, 80, minBytes: 18_000);
    }

    public StaticFileResult ResolveTextureTile(StaticFileResult source, int requestedMaxEdge)
    {
        if (!source.Ok || string.IsNullOrEmpty(source.FilePath) || _resizer is null)
            return source;
        if (requestedMaxEdge <= 0) return source;

        int bucket = requestedMaxEdge switch
        {
            <= 256 => 256,
            <= 512 => 512,
            _ => 1024
        };
        return ResolveBucketed(source, bucket, 86, minBytes: 220_000);
    }

    private StaticFileResult ResolveBucketed(StaticFileResult source, int bucket, int quality, long minBytes)
    {
        try
        {
            var fi = new FileInfo(source.FilePath!);
            if (!fi.Exists || fi.Length <= minBytes) return source;

            var keyRaw = $"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{bucket}|q{quality}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyRaw)))[..20].ToLowerInvariant();
            var etag = $"\"th-{hash}\"";

            if (_memPath.TryGetValue(hash, out var known) && File.Exists(known))
                return new(true, 200, null, "image/jpeg", known, etag);

            Directory.CreateDirectory(CacheDir);
            var outPath = Path.Combine(CacheDir, hash + ".jpg");
            if (File.Exists(outPath))
            {
                _memPath[hash] = outPath;
                return new(true, 200, null, "image/jpeg", outPath, etag);
            }

            _gate.Wait();
            try
            {
                if (!File.Exists(outPath))
                {
                    if (!_resizer!(source.FilePath!, outPath, bucket, quality) || !File.Exists(outPath))
                        return source;
                }
            }
            finally
            {
                _gate.Release();
            }

            _memPath[hash] = outPath;
            return new(true, 200, null, "image/jpeg", outPath, etag);
        }
        catch
        {
            return source;
        }
    }
}
