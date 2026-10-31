// Pure freshness rules for baked house chunks: deterministic source hashing plus the ordered reason a plan
// needs re-baking. No UnityEditor and no UnityEngine.Object use, so the offline plan tests can link it directly.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Zombera.Interiors
{
    public static class HouseChunkFreshness
    {
        private const string HexDigits = "0123456789abcdef";

        /// <summary>SHA-256 (lowercase hex) of the entries joined by a newline; the caller supplies sort order.</summary>
        public static string Combine(IReadOnlyList<string> sortedEntries)
        {
            var count = sortedEntries?.Count ?? 0;
            var joined = new StringBuilder();
            for (var i = 0; i < count; i++)
            {
                if (i > 0) joined.Append('\n');
                joined.Append(sortedEntries[i] ?? string.Empty);
            }

            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(joined.ToString()));
            var hex = new StringBuilder(bytes.Length * 2);
            for (var i = 0; i < bytes.Length; i++)
            {
                hex.Append(HexDigits[(bytes[i] >> 4) & 0xF]);
                hex.Append(HexDigits[bytes[i] & 0xF]);
            }

            return hex.ToString();
        }

        /// <summary>False for a null/empty path and for a ".cs" script (any case); true for every other path.</summary>
        public static bool IsHashedDependency(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            return !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Null when the plan is current, otherwise the first reason it must be re-baked, in this order.</summary>
        public static string Evaluate(
            bool planExists,
            bool hasChunks,
            string storedHash,
            int storedVersion,
            string currentHash,
            int currentVersion)
        {
            if (!planExists) return "no plan";
            if (!hasChunks) return "no chunks";
            if (string.IsNullOrEmpty(storedHash)) return "never stamped";
            if (storedVersion != currentVersion) return "baker version " + storedVersion + "->" + currentVersion;
            if (!string.Equals(storedHash, currentHash, StringComparison.Ordinal)) return "source changed";
            return null;
        }

        /// <summary>
        ///     The runtime chunk test: a plan counts as chunked when its roof or any storey slot is non-null.
        ///     The accessor keeps this pure while the editor side supplies Unity object presence.
        /// </summary>
        public static bool HasChunks(bool hasRoofChunk, int storeyCount, Func<int, bool> hasStoreyChunk)
        {
            if (hasRoofChunk) return true;
            if (hasStoreyChunk == null) return false;

            for (var i = 0; i < storeyCount; i++)
                if (hasStoreyChunk(i)) return true;
            return false;
        }
    }
}
