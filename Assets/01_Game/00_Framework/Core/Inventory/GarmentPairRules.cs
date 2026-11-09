using System;
using System.Text;

namespace Zombera.Inventory
{
    /// <summary>
    ///     Pure rules for the authored <c>_M</c> / <c>_F</c> garment pairs. The male asset is the one
    ///     canonical item; a female or unsuffixed id is only redirected when its <c>_m</c> sibling
    ///     actually exists, so unpaired ids (for example <c>clothes_shoulders_backpack</c>) stay put.
    /// </summary>
    public static class GarmentPairRules
    {
        private const string GarmentIdPrefix = "clothes_";
        private const string MaleSuffix = "_m";
        private const string FemaleSuffix = "_f";
        private const string RecipeSuffix = "_Recipe";

        /// <summary>
        ///     Resolves the one canonical id for a garment pair: <c>_f</c> and unsuffixed ids map to
        ///     <c>_m</c> when that sibling exists; every other id is returned unchanged.
        /// </summary>
        public static string CanonicalId(string itemId, Func<string, bool> exists)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return itemId;
            if (!itemId.StartsWith(GarmentIdPrefix, StringComparison.OrdinalIgnoreCase)) return itemId;

            if (itemId.EndsWith("_m", StringComparison.OrdinalIgnoreCase)) return itemId;

            string sibling;
            if (itemId.EndsWith(FemaleSuffix, StringComparison.OrdinalIgnoreCase))
            {
                var stem = itemId.Substring(0, itemId.Length - FemaleSuffix.Length);
                sibling = stem + MaleSuffix;
            }
            else
            {
                sibling = itemId + MaleSuffix;
            }

            return exists != null && exists(sibling) ? sibling : itemId;
        }

        /// <summary>True when <paramref name="itemId" /> is redirected to a different canonical id.</summary>
        public static bool IsAlias(string itemId, Func<string, bool> exists)
        {
            var canonical = CanonicalId(itemId, exists);
            return !string.Equals(canonical, itemId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        ///     Turns an authored name such as <c>Camo_Hat_M</c> into the one menu name, <c>Camo Hat</c>.
        ///     One trailing <c>_M</c> / <c>_F</c> token is removed, underscores become spaces and each
        ///     word keeps its existing casing after the first letter.
        /// </summary>
        public static string CleanDisplayName(string displayName)
        {
            if (displayName == null) return null;

            var name = StripRaceSuffix(displayName.Trim());
            var cleaned = CollapseSpaces(name);
            if (cleaned.Length == 0) return cleaned;

            var characters = cleaned.ToCharArray();
            var startOfWord = true;
            for (var i = 0; i < characters.Length; i++)
            {
                if (characters[i] == ' ')
                {
                    startOfWord = true;
                    continue;
                }

                if (startOfWord && char.IsLetter(characters[i]))
                {
                    characters[i] = char.ToUpperInvariant(characters[i]);
                }

                startOfWord = false;
            }

            return new string(characters);
        }

        /// <summary><c>_F</c> for a race whose name contains "Female" (any casing), otherwise <c>_M</c>.</summary>
        public static string RaceSuffix(string raceName)
        {
            return raceName != null && raceName.IndexOf("Female", StringComparison.OrdinalIgnoreCase) >= 0
                ? "_F"
                : "_M";
        }

        /// <summary>
        ///     Swaps an authored <c>_M_Recipe</c> / <c>_F_Recipe</c> to the wearer's race. A swapped
        ///     recipe that cannot be confirmed to exist keeps the original, so a missing asset never
        ///     breaks equipping.
        /// </summary>
        public static string RecipeForRace(string recipeName, string raceName, Func<string, bool> recipeExists)
        {
            if (string.IsNullOrEmpty(recipeName) || raceName == null) return recipeName;
            if (!IsRaceRecipe(recipeName)) return recipeName;

            var stem = recipeName.Substring(0, recipeName.Length - ("_M" + RecipeSuffix).Length);
            var candidate = stem + RaceSuffix(raceName) + RecipeSuffix;
            if (string.Equals(candidate, recipeName, StringComparison.OrdinalIgnoreCase)) return candidate;
            return recipeExists != null && recipeExists(candidate) ? candidate : recipeName;
        }

        private static bool IsRaceRecipe(string recipeName)
        {
            return recipeName.EndsWith("_M" + RecipeSuffix, StringComparison.OrdinalIgnoreCase)
                   || recipeName.EndsWith("_F" + RecipeSuffix, StringComparison.OrdinalIgnoreCase);
        }

        private static string StripRaceSuffix(string name)
        {
            if (name.Length < 2) return name;

            var last = name[name.Length - 1];
            if (name[name.Length - 2] != '_' || (last != 'M' && last != 'm' && last != 'F' && last != 'f'))
            {
                return name;
            }

            return name.Substring(0, name.Length - 2);
        }

        private static string CollapseSpaces(string name)
        {
            var builder = new StringBuilder(name.Length);
            var previousWasSpace = false;
            for (var i = 0; i < name.Length; i++)
            {
                var character = name[i] == '_' ? ' ' : name[i];
                if (character == ' ')
                {
                    if (previousWasSpace) continue;
                    previousWasSpace = true;
                }
                else
                {
                    previousWasSpace = false;
                }

                builder.Append(character);
            }

            return builder.ToString().Trim();
        }
    }
}
