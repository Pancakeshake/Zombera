// GodotTownNameResolver.cs — Deterministic real-name resolver for Step 02 / [F4] world map.
// Turns generic placeholders (City 1, Metropolis 1 West, City 3 wharf 1, spatial-84, Town 7) into
// stable, seed-dependent realistic names while keeping parent-city names consistent across districts
// and preserving names that are already real (Northport Harbor, Eastbay Docks, ...).

using System;
using System.Text;

namespace Zombera.GodotSpike
{
    public static class GodotTownNameResolver
    {
        private static readonly string[] Pool =
        {
            "Ashford", "Briarwood", "Cedar Creek", "Pinecrest", "Ravenhill", "Hollowbrook", "Millhaven",
            "Redstone", "Blackwater", "Ironridge", "Silverpine", "Oakridge", "Copperfield", "Greystone",
            "Alderford", "Northwatch", "Willowbend", "Hawkspur", "Coldwater", "Clearview", "Sunridge",
            "Driftwood", "Stonebridge", "Foxhollow", "Thornfield", "Maplewood", "Westfall", "Harborview",
            "Meadowbrook", "Birchwood", "Brookside", "Kingsport", "Dunmore", "Eastwood", "Fairhaven",
            "Glenwood", "Highridge", "Lakewood", "Mossyrock", "Newhaven", "Overlook", "Portside",
            "Quietvale", "Riverbend", "Southport", "Timberline", "Unionville", "Valebrook", "Windermere",
            "Amberton", "Brightwater", "Castlerock", "Dewbury", "Elmgrove", "Frosthollow", "Gladewater",
            "Havenwood", "Larkfield", "Marsheath", "Oakhaven", "Rosewood", "Stillwater", "Tanglewood", "Whitmore"
        };

        // Words that mark a placeholder parent; also a leading generic token means "resolve this".
        private static readonly string[] GenericPrefixes =
        {
            "city", "town", "metropolis", "village", "settlement", "smalltown", "district", "zone", "sector",
            "region", "spatial", "site", "node", "hamlet", "borough", "ward", "block", "area", "place", "outpost"
        };

        /// <summary>Full display name: resolved parent city plus any district/feature suffix.</summary>
        public static string ResolveDisplayName(string seedId, string rawName, int index)
        {
            var baseName = ResolveBase(seedId, rawName, index, out var suffix, out var isGeneric);
            if (!isGeneric) return rawName.Trim();
            return suffix.Length > 0 ? $"{baseName} {suffix}" : baseName;
        }

        /// <summary>Just the resolved parent-city name, shared across all its districts.</summary>
        public static string ResolveDistrictName(string seedId, string rawName, int index)
        {
            var baseName = ResolveBase(seedId, rawName, index, out _, out var isGeneric);
            return isGeneric ? baseName : rawName.Trim();
        }

        private static string ResolveBase(string seedId, string rawName, int index, out string suffix, out bool isGeneric)
        {
            suffix = "";
            var raw = (rawName ?? "").Trim();
            isGeneric = IsGeneric(raw);
            if (!isGeneric) return raw;

            var tokens = raw.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
            var number = "";
            var suffixParts = new StringBuilder();
            var prefixSeen = false;
            foreach (var tok in tokens)
            {
                if (IsNumber(tok)) { if (number.Length == 0) number = tok; continue; }
                if (!prefixSeen && IsGenericPrefix(tok)) { prefixSeen = true; continue; }
                var mapped = MapSuffixWord(tok);
                if (mapped.Length == 0) continue;
                if (suffixParts.Length > 0) suffixParts.Append(' ');
                suffixParts.Append(mapped);
            }
            suffix = suffixParts.ToString();

            // Keep all districts of one parent on the same pool name: hash the parent key only when a
            // parent number exists; otherwise fold in index so bare placeholders still diverge.
            var key = number.Length > 0 ? $"{FirstPrefix(tokens)}|{number}" : $"{raw.ToLowerInvariant()}|{index}";
            return Pool[(int)(Fnv1a($"{seedId}|{key}") % (uint)Pool.Length)];
        }

        private static bool IsGeneric(string raw)
        {
            if (raw.Length == 0) return true;
            foreach (var c in raw) if (char.IsDigit(c)) return true;
            var first = raw.Split(new[] { ' ', '-', '_' }, 2, StringSplitOptions.RemoveEmptyEntries);
            return first.Length > 0 && IsGenericPrefix(first[0]);
        }

        private static string FirstPrefix(string[] tokens)
        {
            foreach (var t in tokens) if (IsGenericPrefix(t)) return t.ToLowerInvariant();
            return tokens.Length > 0 ? tokens[0].ToLowerInvariant() : "x";
        }

        private static bool IsGenericPrefix(string tok)
        {
            var low = tok.ToLowerInvariant();
            foreach (var p in GenericPrefixes) if (low == p) return true;
            return false;
        }

        private static bool IsNumber(string tok)
        {
            foreach (var c in tok) if (!char.IsDigit(c)) return false;
            return tok.Length > 0;
        }

        private static string MapSuffixWord(string tok)
        {
            switch (tok.ToLowerInvariant())
            {
                case "wharf": return "Wharf";
                case "dock": case "docks": return "Docks";
                case "pier": return "Pier";
                case "marina": return "Marina";
                case "harbor": case "harbour": return "Harbor";
                case "port": return "Port";
                case "bay": return "Bay";
                case "quay": return "Quay";
                case "terminal": return "Terminal";
                default: return TitleCase(tok);
            }
        }

        private static string TitleCase(string tok) =>
            tok.Length == 0 ? tok : char.ToUpperInvariant(tok[0]) + tok.Substring(1).ToLowerInvariant();

        private static uint Fnv1a(string s)
        {
            uint hash = 2166136261u;
            foreach (var c in s) { hash ^= c; hash *= 16777619u; }
            return hash;
        }
    }
}
