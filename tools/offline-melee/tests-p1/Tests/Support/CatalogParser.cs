using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Zombera.OfflineMelee.P1.Tests
{
    /// <summary>One catalog row as recovered from the delivered P1 source.</summary>
    public sealed class CatalogRow
    {
        public string StyleName;
        public int StyleValue;
        public string StateName;
        public string ClipPath;
        public float ClipSeconds;
        public string MeleeClassName;
        public float StaminaCost;
        public float[] HitFractions;
        public bool RequiresNewState;
    }

    /// <summary>
    ///     Small source parser. CombatSwingCatalog needs UnityEngine, so the tests read the row data
    ///     straight out of the P1 source instead of linking the file; the shapes asserted below are the
    ///     exact call shapes make-diff delivers.
    /// </summary>
    public static class CatalogParser
    {
        private const RegexOptions Options = RegexOptions.Singleline | RegexOptions.CultureInvariant;

        public static List<CatalogRow> Parse()
        {
            var main = File.ReadAllText(LiveData.CatalogPath);
            var melee = File.ReadAllText(LiveData.CatalogMeleePath);
            var styles = LiveData.ParseStyles();
            var constants = ParseConstants(main + "\n" + melee);
            var byStyle = new Dictionary<string, CatalogRow>(StringComparer.Ordinal);

            foreach (Match match in Regex.Matches(main,
                         "(?<![A-Za-z_])Row\\(\\s*CombatAttackStyle\\.(\\w+),\\s*\"([^\"]*)\",\\s*(?:\"([^\"]*)\"|string\\.Empty),\\s*\"([^\"]*)\",\\s*([0-9.]+)f,",
                         Options))
            {
                var row = new CatalogRow
                {
                    StyleName = match.Groups[1].Value,
                    StateName = match.Groups[2].Value,
                    ClipPath = match.Groups[4].Value,
                    ClipSeconds = ParseFloat(match.Groups[5].Value),
                    RequiresNewState = false
                };
                byStyle[row.StyleName] = row;
            }

            foreach (Match match in Regex.Matches(melee,
                         "MeleeRow\\(CombatAttackStyle\\.(\\w+),\\s*MeleeClass\\.(\\w+),\\s*\"([^\"]*)\",\\s*\"([^\"]*)\",\\s*([0-9.]+f|[A-Za-z_]\\w*),\\s*(true|false)\\)",
                         Options))
            {
                var row = new CatalogRow
                {
                    StyleName = match.Groups[1].Value,
                    MeleeClassName = match.Groups[2].Value,
                    StateName = match.Groups[3].Value,
                    ClipPath = match.Groups[4].Value,
                    ClipSeconds = ParseSecondsToken(match.Groups[5].Value, constants),
                    RequiresNewState = match.Groups[6].Value == "true"
                };
                byStyle[row.StyleName] = row;
            }

            foreach (Match match in Regex.Matches(melee,
                         "case CombatAttackStyle\\.(\\w+):\\s*RowData\\(row,\\s*MeleeClass\\.(\\w+),\\s*([0-9.]+)f,\\s*([0-9.f,\\s]+)\\);\\s*break;",
                         Options))
            {
                if (!byStyle.TryGetValue(match.Groups[1].Value, out var row)) continue;
                row.MeleeClassName = match.Groups[2].Value;
                row.StaminaCost = ParseFloat(match.Groups[3].Value);
                row.HitFractions = Regex.Matches(match.Groups[4].Value, "([0-9]+\\.[0-9]+)f")
                    .Select(m => ParseFloat(m.Groups[1].Value)).ToArray();
            }

            var rows = new List<CatalogRow>();
            foreach (var pair in byStyle)
            {
                if (!styles.TryGetValue(pair.Key, out var value))
                    throw new InvalidOperationException("catalog style not in CombatAttackStyle: " + pair.Key);
                pair.Value.StyleValue = value;
                rows.Add(pair.Value);
            }

            return rows.OrderBy(r => r.StyleValue).ToList();
        }

        private static Dictionary<string, float> ParseConstants(string text)
        {
            var constants = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (Match match in Regex.Matches(text, "public const float (\\w+) = ([0-9.]+)f;"))
                constants[match.Groups[1].Value] = ParseFloat(match.Groups[2].Value);
            return constants;
        }

        private static float ParseSecondsToken(string token, Dictionary<string, float> constants)
        {
            if (char.IsDigit(token[0])) return ParseFloat(token.TrimEnd('f'));
            if (constants.TryGetValue(token, out var value)) return value;
            throw new InvalidOperationException("unresolved clip-seconds constant: " + token);
        }

        private static float ParseFloat(string value)
        {
            return float.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }
}
