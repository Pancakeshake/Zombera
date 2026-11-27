// Catalog enum/discovery decoding, split out of RecipeCatalog to keep every file under 500 lines.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    public sealed partial class RecipeCatalog
    {
        private static CraftCategory ReadCategory(Dictionary<string, object> obj, string prefix, List<string> errors)
        {
            var text = ReadString(obj, "category", null, prefix, errors);
            if (string.IsNullOrEmpty(text))
            {
                return CraftCategory.Misc;
            }

            switch (text)
            {
                case "Tools": return CraftCategory.Tools;
                case "Weapons": return CraftCategory.Weapons;
                case "Supplies": return CraftCategory.Supplies;
                case "Food": return CraftCategory.Food;
                case "Ammo": return CraftCategory.Ammo;
                case "Misc": return CraftCategory.Misc;
                case "Medical": return CraftCategory.Medical;
                default:
                    errors.Add(prefix + "unknown category '" + text + "'");
                    return CraftCategory.Misc;
            }
        }

        private static QualityMode ReadQualityMode(Dictionary<string, object> obj, string prefix, List<string> errors)
        {
            var text = ReadString(obj, "qualityMode", null, prefix, errors);
            if (string.IsNullOrEmpty(text))
            {
                return QualityMode.None;
            }

            switch (text)
            {
                case "None": return QualityMode.None;
                case "Rolled": return QualityMode.Rolled;
                case "InheritLowest": return QualityMode.InheritLowest;
                case "RollCappedByLowest": return QualityMode.RollCappedByLowest;
                default:
                    errors.Add(prefix + "unknown qualityMode '" + text + "'");
                    return QualityMode.None;
            }
        }

        private static DiscoveryArg ReadDiscovery(Dictionary<string, object> obj, string prefix, List<string> errors)
        {
            var text = ReadString(obj, "discovery", null, prefix, errors);
            if (string.IsNullOrEmpty(text))
            {
                return DiscoveryArg.Starter;
            }

            switch (text)
            {
                case "Starter": return DiscoveryArg.Starter;
                case "Experiment": return DiscoveryArg.Experiment;
                case "Level": return DiscoveryArg.Level;
            }

            if (text.StartsWith("Book:", StringComparison.Ordinal))
            {
                return DiscoveryArg.Book(text.Substring(5));
            }

            if (text.StartsWith("Teach:", StringComparison.Ordinal))
            {
                return DiscoveryArg.Teach(text.Substring(6));
            }

            errors.Add(prefix + "unknown discovery '" + text + "'");
            return DiscoveryArg.Starter;
        }
    }
}
