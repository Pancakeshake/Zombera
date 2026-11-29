// NavMeshExportFile.Staleness.cs — the `navmesh-verify` half of the reader (PHASE2.md §1): exit 0 OK,
// 10 STALE, 11 CORRUPT. Kept in its own partial so each file stays under the repo's 500-line limit.
//
// The staleness inputs are the cache-version constant parsed from the live source (never a literal), the
// requested seed, the settings fingerprint and the §9 blocker-content digest. The terrain digest check is
// behind IHeightDigestSource with a fixture implementation until the real heightfield source lands.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Zombera.Sandbox.Nav
{
    internal enum NavVerifyStatus
    {
        Ok = 0,
        Stale = 10,
        Corrupt = 11
    }

    internal sealed class NavVerifyRequest
    {
        public string BinPath;

        /// <summary>The requested seed. The fixture uses 1; a different value is a STALE export.</summary>
        public int Seed;

        /// <summary>Canonical settings text; null means "accept the export's own" (`navmesh verify` default).</summary>
        public string SettingsFingerprint;

        /// <summary>Temporary fake permitted: the parser reads anything shaped like the cache source.</summary>
        public string CacheSourcePath;

        /// <summary>Blocker-content digest (§9); null means "accept the export's own".</summary>
        public string BlockerDigest;

        /// <summary>Stubbed heightfield source; null skips the digest check.</summary>
        public IHeightDigestSource Heights;
    }

    internal sealed class NavVerifyResult
    {
        public NavVerifyStatus Status;
        public NavMeshExport Export;
        public NavSidecar Sidecar;
        public List<string> Failures { get; } = new();

        public int ExitCode => (int)Status;

        public bool Ok => Status == NavVerifyStatus.Ok;
    }

    internal static partial class NavMeshExportFile
    {
        private static readonly Regex CacheVersionPattern = new(
            @"NavMeshCacheVersion\s*=\s*(\d+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>
        ///     Classifies an export against what this run expects. Corrupt short-circuits stale, because a
        ///     damaged file cannot be called merely old.
        /// </summary>
        public static NavVerifyResult Verify(NavVerifyRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            var result = new NavVerifyResult();
            var read = Read(request.BinPath);
            result.Export = read.Export;
            result.Sidecar = read.Sidecar;

            if (read.Corrupt)
            {
                result.Status = NavVerifyStatus.Corrupt;
                result.Failures.AddRange(read.Failures);
                return result;
            }

            var corrupt = new List<string>();
            var stale = new List<string>();

            var cacheVersion = TryParseCacheVersion(request.CacheSourcePath, out var cacheFailure);
            if (cacheVersion == null)
            {
                corrupt.Add(cacheFailure);
            }
            else if (cacheVersion.Value != read.Export.CacheVersion)
            {
                stale.Add("cacheVersion-mismatch(source=" + cacheVersion.Value
                                                             + ",export=" + read.Export.CacheVersion + ")");
            }

            if (request.Seed != read.Export.Seed)
            {
                stale.Add("seed-mismatch(requested=" + request.Seed + ",export=" + read.Export.Seed + ")");
            }

            var fingerprint = request.SettingsFingerprint ?? read.Export.SettingsFingerprint;
            if (!string.Equals(fingerprint, read.Export.SettingsFingerprint, StringComparison.Ordinal))
            {
                stale.Add("fingerprint-mismatch");
            }

            if (request.BlockerDigest != null
                && !string.Equals(request.BlockerDigest, read.Export.BlockerDigest, StringComparison.Ordinal))
            {
                stale.Add("blocker-digest-mismatch");
            }

            if (request.Heights != null) CheckHeightDigest(read, request.Heights, corrupt, stale);

            if (corrupt.Count > 0)
            {
                result.Status = NavVerifyStatus.Corrupt;
                result.Failures.AddRange(corrupt);
                return result;
            }

            if (stale.Count > 0)
            {
                result.Status = NavVerifyStatus.Stale;
                result.Failures.AddRange(stale);
                return result;
            }

            result.Status = NavVerifyStatus.Ok;
            return result;
        }

        /// <summary>Reads the live cache-version constant. Never a literal: the export keys on this text.</summary>
        public static int? TryParseCacheVersion(string path, out string failure)
        {
            failure = null;
            if (string.IsNullOrEmpty(path))
            {
                failure = "cache-source-missing";
                return null;
            }

            if (!File.Exists(path))
            {
                failure = "cache-source-missing(" + Path.GetFileName(path) + ")";
                return null;
            }

            try
            {
                var match = CacheVersionPattern.Match(File.ReadAllText(path));
                if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var version))
                {
                    return version;
                }
            }
            catch (IOException exception)
            {
                failure = "cache-source-unreadable(" + exception.GetType().Name + ")";
                return null;
            }

            failure = "cache-version-unreadable";
            return null;
        }

        /// <summary>The repo's real cache source, discovered by walking up from the binary and the cwd.</summary>
        public static string DefaultCacheSourcePath()
        {
            var starts = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (var start in starts)
            {
                var directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    var candidate = Path.Combine(directory.FullName,
                        NavMeshExportFormat.DefaultCacheSourceRelativePath);
                    if (File.Exists(candidate)) return candidate;
                    directory = directory.Parent;
                }
            }

            throw new FileNotFoundException("could not locate " + NavMeshExportFormat.DefaultCacheSourceRelativePath);
        }

        private static void CheckHeightDigest(
            NavReadResult read, IHeightDigestSource heights, List<string> corrupt, List<string> stale)
        {
            if (read.Sidecar.Tiles == null || read.Sidecar.Tiles.Count != read.Export.Tiles.Count)
            {
                corrupt.Add("height-digest-missing");
                return;
            }

            var worstMean = 0d;
            var worstMax = 0d;
            var points = NavMeshExportFormat.HeightDigestPoints;
            for (var tileIndex = 0; tileIndex < read.Export.Tiles.Count; tileIndex++)
            {
                var digest = read.Sidecar.Tiles[tileIndex].HeightDigest;
                if (digest == null || digest.Length != points * points)
                {
                    corrupt.Add("height-digest-missing");
                    return;
                }

                var tile = read.Export.Tiles[tileIndex];
                var sum = 0d;
                var max = 0d;
                for (var row = 0; row < points; row++)
                for (var column = 0; column < points; column++)
                {
                    var sampled = heights.SampleHeight(tile.X, tile.Z, column, row);
                    var delta = Math.Abs(sampled - digest[row * points + column]);
                    sum += delta;
                    if (delta > max) max = delta;
                }

                var mean = sum / (points * points);
                if (mean > worstMean) worstMean = mean;
                if (max > worstMax) worstMax = max;
            }

            // PHASE2.md §1: fail above 0.05 m mean / 0.25 m max.
            if (worstMean > 0.05d || worstMax > 0.25d)
            {
                stale.Add("height-digest-mismatch(mean=" + Format(worstMean) + ",max=" + Format(worstMax) + ")");
            }
        }

        private static string Format(double value)
        {
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
