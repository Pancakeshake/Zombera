// Pure freshness rules for baked building proxies: the manifest line format, the combined source+plan stamp and
// the ordered reason a proxy must be rebuilt. No UnityEditor and no UnityEngine.Object use, so the offline plan
// tests can link it directly.

using System;
using System.Globalization;

namespace Zombera.Interiors
{
    /// <summary>One `_proxy-bake-manifest.txt` line: source, proxy, stamp and proxy-baker version.</summary>
    public readonly struct ProxyManifestLine : IEquatable<ProxyManifestLine>
    {
        public string SourcePath { get; }
        public string ProxyPath { get; }
        public string Stamp { get; }
        public int Version { get; }

        public ProxyManifestLine(string sourcePath, string proxyPath, string stamp, int version)
        {
            SourcePath = sourcePath ?? string.Empty;
            ProxyPath = proxyPath ?? string.Empty;
            Stamp = stamp ?? string.Empty;
            Version = version;
        }

        public bool Equals(ProxyManifestLine other) =>
            Version == other.Version
            && string.Equals(SourcePath, other.SourcePath, StringComparison.Ordinal)
            && string.Equals(ProxyPath, other.ProxyPath, StringComparison.Ordinal)
            && string.Equals(Stamp, other.Stamp, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is ProxyManifestLine other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = SourcePath.GetHashCode();
                hash = (hash * 397) ^ ProxyPath.GetHashCode();
                hash = (hash * 397) ^ Stamp.GetHashCode();
                return (hash * 397) ^ Version;
            }
        }

        public override string ToString() => ProxyFreshness.FormatManifestLine(this);
    }

    public static class ProxyFreshness
    {
        private const char Separator = '|';
        private const int FieldCount = 4;

        /// <summary>Serializes one manifest entry. Paths may contain spaces because only '|' separates fields.</summary>
        public static string FormatManifestLine(ProxyManifestLine entry) =>
            entry.SourcePath + Separator + entry.ProxyPath + Separator + entry.Stamp + Separator
            + entry.Version.ToString(CultureInfo.InvariantCulture);

        /// <summary>Reads one manifest entry; false for a blank or malformed line (the caller skips it).</summary>
        public static bool TryParseManifestLine(string line, out ProxyManifestLine entry)
        {
            entry = default;
            if (string.IsNullOrEmpty(line)) return false;

            var parts = line.TrimEnd('\r').Split(Separator);
            if (parts.Length != FieldCount) return false;
            if (parts[0].Length == 0) return false;
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var version))
                return false;

            entry = new ProxyManifestLine(parts[0], parts[1], parts[2], version);
            return true;
        }

        /// <summary>
        ///     Source dependency hash plus the plan's own freshness stamp when the source carries a HouseIdentity.
        ///     The proxy embeds the plan and its blocker, so a plan re-bake must re-stale the proxy too.
        /// </summary>
        public static string CombineStamp(string sourceHash, string planHash, int planBakerVersion, bool hasPlan)
        {
            if (!hasPlan) return sourceHash ?? string.Empty;
            return (sourceHash ?? string.Empty) + "+" + (planHash ?? string.Empty) + "/"
                   + planBakerVersion.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Null when the proxy is current, otherwise the first reason it must be rebuilt, in this order.</summary>
        public static string Evaluate(
            bool proxyExists,
            bool inManifest,
            string storedStamp,
            int storedVersion,
            string currentStamp,
            int currentVersion)
        {
            if (!proxyExists) return "no proxy";
            if (!inManifest) return "not in manifest";
            if (storedVersion != currentVersion) return "baker version " + storedVersion + "->" + currentVersion;
            if (!string.Equals(storedStamp, currentStamp, StringComparison.Ordinal)) return "source changed";
            return null;
        }
    }
}
