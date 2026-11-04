using System;
using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>
    ///     Pure prop-name to anchor rules. Names are case-insensitive and suffix-tolerant (a Clone marker,
    ///     Variant, a LOD token or a numeric suffix does not change the match). Decals are rejected even when
    ///     their name starts with a prop family, so <c>SM_Dumpster_Lid_Decal</c> never spawns flies.
    ///
    ///     Burning-city anchors come from data, not from a mesh-name guess: the World Builder sets
    ///     <see cref="BurningCityTag" /> on the placed prop and passes the resulting flag to the stage. The
    ///     <c>BurningCity*</c> name prefix exists only as a fallback for hand-authored test props.
    /// </summary>
    public static class AmbientVfxAnchorRules
    {
        /// <summary>Tag/flag the World Builder sets on a prop inside a burning-city footprint.</summary>
        public const string BurningCityTag = "vfx.burning_city";

        public const int MaxAnchorsPerTile = 5;
        public const int MaxGarbagePerTile = 2;
        public const int MaxVentPerTile = 2;
        public const int MaxBurningCityPerTile = 1;

        public const float GarbageSpacingMeters = 4f;
        public const float VentSpacingMeters = 6f;
        public const float BurningCitySpacingMeters = 25f;

        private const string BurningCityNamePrefix = "burningcity";

        private static readonly string[] GarbagePrefixes =
        {
            "sm_dumpster",
            "sm_trashbin",
            "sm_trashcan",
            "trashbin",
            "trashcan",
            "street_trash_bin",
            "garbage_pile"
        };

        private static readonly string[] VentPrefixes =
        {
            "sm_aircond",
            "sm_air_vent",
            "sm_hvac"
        };

        public static bool TryClassify(string propName, out AmbientVfxKind kind) =>
            TryClassify(propName, false, out kind);

        public static bool TryClassify(string propName, bool burningCity, out AmbientVfxKind kind)
        {
            var name = NormalizeName(propName);
            if (name.Length > 0 && name.IndexOf("decal", StringComparison.Ordinal) >= 0)
            {
                kind = AmbientVfxKind.Garbage;
                return false;
            }

            if (burningCity)
            {
                kind = AmbientVfxKind.BurningCity;
                return true;
            }

            if (name.Length == 0)
            {
                kind = AmbientVfxKind.Garbage;
                return false;
            }

            if (HasPrefix(name, GarbagePrefixes))
            {
                kind = AmbientVfxKind.Garbage;
                return true;
            }

            if (HasPrefix(name, VentPrefixes))
            {
                kind = AmbientVfxKind.Vent;
                return true;
            }

            if (name.StartsWith(BurningCityNamePrefix, StringComparison.Ordinal))
            {
                kind = AmbientVfxKind.BurningCity;
                return true;
            }

            kind = AmbientVfxKind.Garbage;
            return false;
        }

        /// <summary>Tag overload for a collector that has one tag string instead of a ready-made flag.</summary>
        public static bool TryClassifyTag(string propName, string tag, out AmbientVfxKind kind) =>
            TryClassify(propName, IsBurningCityTag(tag), out kind);

        public static bool IsBurningCityTag(string tag) =>
            !string.IsNullOrWhiteSpace(tag) &&
            string.Equals(tag.Trim(), BurningCityTag, StringComparison.OrdinalIgnoreCase);

        public static string KeyFor(AmbientVfxKind kind)
        {
            switch (kind)
            {
                case AmbientVfxKind.Garbage: return "ambient.flies";
                case AmbientVfxKind.Vent: return "ambient.steam";
                case AmbientVfxKind.BurningCity: return "ambient.smoke_column";
                default: return string.Empty;
            }
        }

        public static int MaxPerKind(AmbientVfxKind kind)
        {
            switch (kind)
            {
                case AmbientVfxKind.Garbage: return MaxGarbagePerTile;
                case AmbientVfxKind.Vent: return MaxVentPerTile;
                case AmbientVfxKind.BurningCity: return MaxBurningCityPerTile;
                default: return 0;
            }
        }

        public static float SpacingMeters(AmbientVfxKind kind)
        {
            switch (kind)
            {
                case AmbientVfxKind.Garbage: return GarbageSpacingMeters;
                case AmbientVfxKind.Vent: return VentSpacingMeters;
                case AmbientVfxKind.BurningCity: return BurningCitySpacingMeters;
                default: return 0f;
            }
        }

        /// <summary>Applies the tile cap, the per-kind cap and the same-kind spacing rule.</summary>
        public static bool TryPlace(AmbientVfxAnchorList list, in AmbientVfxAnchor anchor)
        {
            if (list == null || list.IsFull) return false;

            var kindCount = 0;
            var spacingSquared = SpacingMeters(anchor.Kind);
            spacingSquared *= spacingSquared;
            for (var i = 0; i < list.Count; i++)
            {
                var existing = list[i];
                if (existing.Kind != anchor.Kind) continue;
                kindCount++;
                if (SquaredXzDistance(existing.Position, anchor.Position) < spacingSquared) return false;
            }

            if (kindCount >= MaxPerKind(anchor.Kind)) return false;
            return list.Add(in anchor);
        }

        /// <summary>Lowercase prefix normal form. Public so tests and the notes can show exact matches.</summary>
        public static string NormalizeName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            var text = raw.Trim();
            text = StripClone(text);
            text = StripVariant(text);
            text = StripLod(text);
            text = StripTrailingDigits(text);
            text = TrimSeparators(text);
            return text.ToLowerInvariant();
        }

        private static bool HasPrefix(string name, string[] prefixes)
        {
            for (var i = 0; i < prefixes.Length; i++)
            {
                if (name.StartsWith(prefixes[i], StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private static string StripClone(string text)
        {
            const string clone = "(clone)";
            var guard = 0;
            while (guard++ < 8)
            {
                var index = text.IndexOf(clone, StringComparison.OrdinalIgnoreCase);
                if (index < 0) return text.Trim();
                text = (text.Substring(0, index) + text.Substring(index + clone.Length)).Trim();
            }

            return text.Trim();
        }

        private static string StripVariant(string text)
        {
            const string variant = "variant";
            var guard = 0;
            while (guard++ < 8 && text.EndsWith(variant, StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(0, text.Length - variant.Length).TrimEnd();
            }

            return text;
        }

        /// <summary>Removes a trailing LOD token such as <c>_LOD0</c>, <c> LOD2</c> or <c>_LOD_1</c>.</summary>
        private static string StripLod(string text)
        {
            var index = text.LastIndexOf("lod", StringComparison.OrdinalIgnoreCase);
            if (index <= 0) return text;
            if (!IsSeparator(text[index - 1])) return text;
            if (!IsDigitsAndSeparators(text, index + 3)) return text;
            return text.Substring(0, index - 1).TrimEnd();
        }

        private static bool IsDigitsAndSeparators(string text, int start)
        {
            for (var i = start; i < text.Length; i++)
            {
                var c = text[i];
                if (char.IsDigit(c) || c == '_' || c == '-' || char.IsWhiteSpace(c)) continue;
                return false;
            }

            return true;
        }

        private static string StripTrailingDigits(string text)
        {
            var end = text.Length;
            while (end > 0 && char.IsDigit(text[end - 1])) end--;
            return end == text.Length ? text : text.Substring(0, end);
        }

        private static string TrimSeparators(string text)
        {
            var end = text.Length;
            while (end > 0 && IsSeparator(text[end - 1])) end--;
            return end == text.Length ? text : text.Substring(0, end);
        }

        private static bool IsSeparator(char c) => c == '_' || c == '-' || c == '.' || char.IsWhiteSpace(c);

        private static float SquaredXzDistance(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
