// Reads the REAL weapon assets and enum declarations. It never invents a value: every assertion
// compares the shipped data against the speciality mapping.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;

namespace Zombera.Specialities.Tests
{
    internal sealed class WeaponAssetRow
    {
        public string Name;
        public int Category;
        public int MeleeClass;
        public bool HasMeleeData;
    }

    internal static class AssetTable
    {
        private static readonly Regex WeaponDataScript = new(
            @"m_EditorClassIdentifier:[^\r\n]*\.WeaponData[ \t]*(?:\r?$)", RegexOptions.Multiline);

        private static readonly Regex Category = new(@"^[ \t]+weaponCategory:[ \t]*(-?\d+)",
            RegexOptions.Multiline);

        private static readonly Regex MeleeReference = new(
            @"^[ \t]+meleeWeaponData:[ \t]*\{fileID:[ \t]*(-?\d+),[ \t]*guid:[ \t]*([0-9a-fA-F]{32})",
            RegexOptions.Multiline);

        private static readonly Regex MeleeClassField = new(@"^[ \t]+meleeClass:[ \t]*(-?\d+)",
            RegexOptions.Multiline);

        private static readonly Regex GuidLine = new(@"guid:[ \t]*([0-9a-fA-F]{32})");

        public static List<WeaponAssetRow> ReadWeaponAssets()
        {
            var guidToPath = BuildGuidMap();
            var rows = new List<WeaponAssetRow>();
            foreach (var path in Directory.GetFiles(RepoPaths.WeaponDataRoot, "*.asset",
                         SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(path);
                if (!WeaponDataScript.IsMatch(text))
                {
                    continue;
                }

                var row = new WeaponAssetRow
                {
                    Name = Path.GetFileNameWithoutExtension(path),
                    Category = ReadNumber(Category, text)
                };
                var melee = MeleeReference.Match(text);
                if (melee.Success && melee.Groups[1].Value != "0")
                {
                    row.HasMeleeData = true;
                    row.MeleeClass = ReadMeleeClass(guidToPath, melee.Groups[2].Value);
                }

                rows.Add(row);
            }

            rows.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
            return rows;
        }

        public static Dictionary<string, int> ReadEnumValues(string relativePath, string enumName)
        {
            var path = RepoPaths.Asset(relativePath);
            var match = Regex.Match(File.ReadAllText(path), @"enum\s+" + enumName + @"\s*\{([^}]*)\}");
            if (!match.Success)
            {
                throw new InvalidOperationException("enum " + enumName + " not found in " + relativePath);
            }

            var body = Regex.Replace(match.Groups[1].Value, @"//[^\r\n]*", string.Empty);
            var values = new Dictionary<string, int>(StringComparer.Ordinal);
            var next = 0;
            foreach (var part in body.Split(','))
            {
                var trimmed = part.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                var equals = trimmed.IndexOf('=');
                if (equals < 0)
                {
                    values[trimmed] = next;
                    next++;
                    continue;
                }

                var name = trimmed.Substring(0, equals).Trim();
                var value = int.Parse(trimmed.Substring(equals + 1).Trim());
                values[name] = value;
                next = value + 1;
            }

            return values;
        }

        public static UnitStatKey SpecialityFor(WeaponAssetRow row)
        {
            var category = (WeaponCategory)row.Category;
            if (category == WeaponCategory.Melee)
            {
                return CombatSpecialityMap.MeleeSkillKey((MeleeClass)row.MeleeClass);
            }

            return CombatSpecialityMap.GunSkillKey(category);
        }

        private static Dictionary<string, string> BuildGuidMap()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var meta in Directory.GetFiles(RepoPaths.WeaponDataRoot, "*.meta",
                         SearchOption.AllDirectories))
            {
                var match = GuidLine.Match(File.ReadAllText(meta));
                if (!match.Success)
                {
                    continue;
                }

                map[match.Groups[1].Value] = meta.Substring(0, meta.Length - ".meta".Length);
            }

            return map;
        }

        private static int ReadMeleeClass(Dictionary<string, string> guidToPath, string guid)
        {
            if (!guidToPath.TryGetValue(guid, out var path))
            {
                throw new InvalidOperationException("No MeleeWeaponData asset for guid " + guid);
            }

            return ReadNumber(MeleeClassField, File.ReadAllText(path));
        }

        private static int ReadNumber(Regex pattern, string text)
        {
            var match = pattern.Match(text);
            if (!match.Success)
            {
                throw new InvalidOperationException("numeric field missing for " + pattern);
            }

            return int.Parse(match.Groups[1].Value);
        }
    }
}
