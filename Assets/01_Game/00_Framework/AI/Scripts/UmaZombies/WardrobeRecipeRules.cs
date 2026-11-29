// WardrobeRecipeRules.cs
// ONE source of truth for which baked wardrobe recipes may be worn, shared by the editor bake and the
// runtime outfit table so the two can never drift apart.
//
// The rules used to live inside PlayerOutfitPoolBuilder; they live here so the player pool, the crowd bake,
// the baked-body outfit table and the offline pick proof read the SAME arrays and comparisons.
//
// Names are matched after the "_Recipe" asset suffix is removed. A prefix covers a whole family
// (Meshy_*, Shirt_Shell*, T-shirt*), while the exact list drops the unsuffixed fit references that sit
// beside a real M/F pair - those often render nothing, which is how a civilian ends up barefoot.
//
// PAIR RULE: a backpack asset already contains its harness, so it must never be worn with a separate
// straps item; the exported fit reference split one mesh into two items and drawing both shows it twice.
//
// This file is deliberately PURE (no UnityEditor, no UnityEngine) so the offline harness can compile it
// directly and prove the crowd picks and the runtime outfit lookups without the editor.

using System;
using System.Collections.Generic;

namespace Zombera.AI
{
    /// <summary>Shared deny-list, pair rule and race-suffix rules for baked wardrobe recipes.</summary>
    public static class WardrobeRecipeRules
    {
        private const string RecipeAssetSuffix = "_Recipe";
        private const string BackpackPrefix = "Backpack";
        private const string BackpackStrapsPrefix = "Backpack_Straps";
        private const string CamoBootsPrefix = "Camo_Boots";
        private const string ThongsPrefix = "Black_Thongs";
        private const string MaleSuffix = "_M";
        private const string FemaleSuffix = "_F";
        private const string FemaleRaceFragment = "Female";

        /// <summary>
        ///     The garments a new player may start in, as base names (no race suffix). An allow list so police,
        ///     SWAT, military armour and firefighter gear stay loot-only while all shipped civilian tops, jackets,
        ///     trousers, shorts, footwear and packs are available at spawn.
        /// </summary>
        public static readonly string[] PlayerStartAllowedBaseNames =
        {
            "White_Shirt",
            "Button_Up_Shirt",
            "Long_shirt",
            "Singlet_Shirt",
            "Denim_Jacket",
            "Brown_Leather_Jacket",
            "Plaid_Jacket",
            "High_Collared_Jacket",
            "Hi_Vis_Jacket",
            "Camo_Pants",
            "Suit_Pants",
            "Leather_Pants",
            "Hi_Vis_Pants",
            "Denim_Shorts",
            "Gym_Shorts",
            "Black_Canvas_Shoes",
            "Black_Dress_Shoes",
            "Brown_Cowboy_Boots",
            "Red_Joggers",
            "Camo_Boots",
            "Backpack",
            "Backpack_Straps"
        };

        private static readonly string[] ValidFootwearPrefixes =
        {
            "Black_Canvas_Shoes",
            "Black_Dress_Shoes",
            "Black_Thongs",
            "Brown_Cowboy_Boots",
            "Camo_Boots",
            "Red_Joggers",
            "Swat Boots"
        };

        /// <summary>Name families that are legacy, control or test fits and must never be picked.</summary>
        public static readonly string[] DeniedNamePrefixes =
        {
            "Meshy_",
            "Shirt_Shell",
            "T-Shirt",
            "T-shirt",
            "TestShirt",
            "Hoodie_RoundTrip",
            "MaleHoodie_Control",
            "MaleHoodie_RT"
        };

        /// <summary>Exact unsuffixed fit references and temporarily broken items; matched after "_Recipe".</summary>
        public static readonly string[] DeniedExactNames =
        {
            "Backpack",
            "Black_Thongs_F", // TEMPORARY: renders bare feet; remove at the garment Unity re-export phase.
            "Black_Thongs_M", // TEMPORARY: renders bare feet; remove at the garment Unity re-export phase.
            "Boots",
            "Camo_Hat",
            "Camo_Pants",
            "Pants_Shell",
            "Police_Shirt_M", // TEMPORARY: renders shards when worn; remove once the garments chat reports it fixed.
            "Shirt_White",
            "Straps"
        };

        // CROWD ONLY - TEMPORARY. Black_Thongs renders as bare feet until garments fixes its straps.
        // The player pool now drops it too (DeniedExactNames); remove both sets at the garment Unity re-export phase.
        public static readonly string[] CrowdTemporarilyDenied =
        {
            "Black_Thongs_M",
            "Black_Thongs_F"
        };

        /// <summary>Strips the "_Recipe" asset suffix so a recipe name can be compared as an item name.</summary>
        public static string ToItemName(string recipeName)
        {
            if (string.IsNullOrEmpty(recipeName)) return string.Empty;

            return recipeName.EndsWith(RecipeAssetSuffix, StringComparison.OrdinalIgnoreCase)
                ? recipeName.Substring(0, recipeName.Length - RecipeAssetSuffix.Length)
                : recipeName;
        }

        /// <summary>
        ///     Strips the "_Recipe" asset suffix and the race "_M"/"_F" suffix, so a full recipe asset name
        ///     maps to the item it represents ("Camo_Boots_M_Recipe" -> "Camo_Boots").
        /// </summary>
        public static string ToBaseName(string itemName)
        {
            var name = ToItemName(itemName);
            if (name.Length == 0) return name;

            if (name.EndsWith(MaleSuffix, StringComparison.OrdinalIgnoreCase))
                return name.Substring(0, name.Length - MaleSuffix.Length);
            if (name.EndsWith(FemaleSuffix, StringComparison.OrdinalIgnoreCase))
                return name.Substring(0, name.Length - FemaleSuffix.Length);

            return name;
        }

        /// <summary>True when the recipe is denied for every body (player pool and crowd alike).</summary>
        public static bool IsDenied(string itemName)
        {
            var name = ToItemName(itemName);
            if (Contains(DeniedExactNames, name)) return true;

            for (var i = 0; i < DeniedNamePrefixes.Length; i++)
                if (name.StartsWith(DeniedNamePrefixes[i], StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        /// <summary>True when the recipe is denied for the CROWD only (see <see cref="CrowdTemporarilyDenied" />).</summary>
        public static bool IsCrowdTemporarilyDenied(string itemName)
        {
            return Contains(CrowdTemporarilyDenied, ToItemName(itemName));
        }

        /// <summary>True when the candidate cannot be worn beside <paramref name="already" /> (the pair rule).</summary>
        public static bool ConflictsWith(string itemName, IReadOnlyList<string> already)
        {
            if (already == null || already.Count == 0) return false;

            var candidate = ToItemName(itemName);
            for (var i = 0; i < already.Count; i++)
                if (PairConflicts(candidate, ToItemName(already[i])))
                    return true;

            return false;
        }

        /// <summary>True when the name carries the WRONG race suffix (an unsuffixed, neutral name passes).</summary>
        public static bool HasWrongRaceSuffix(string itemName, string raceName)
        {
            var name = ToItemName(itemName);
            if (name.EndsWith(MaleSuffix, StringComparison.OrdinalIgnoreCase)) return IsFemaleRace(raceName);
            if (name.EndsWith(FemaleSuffix, StringComparison.OrdinalIgnoreCase)) return !IsFemaleRace(raceName);

            return false;
        }

        /// <summary>The race-correct "_M" / "_F" suffix used by the shipped recipes.</summary>
        public static string RaceSuffix(string raceName)
        {
            return IsFemaleRace(raceName) ? FemaleSuffix : MaleSuffix;
        }

        /// <summary>The Feet name the crowd must always end up with when its pool is empty.</summary>
        public static string FeetFallbackName(string raceName)
        {
            return CamoBootsPrefix + RaceSuffix(raceName);
        }

        /// <summary>True when the item is a shipped, race-correct footwear recipe.</summary>
        public static bool IsValidFeet(string itemName, string raceName)
        {
            var name = ToItemName(itemName);
            var suffix = RaceSuffix(raceName);
            if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return false;

            for (var i = 0; i < ValidFootwearPrefixes.Length; i++)
                if (name.StartsWith(ValidFootwearPrefixes[i], StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        /// <summary>Every crowd pool filter in one predicate: deny list, crowd deny list, race suffix.</summary>
        public static bool IsAllowedForCrowd(string itemName, string raceName)
        {
            if (IsDenied(itemName)) return false;
            if (IsCrowdTemporarilyDenied(itemName)) return false;

            return !HasWrongRaceSuffix(itemName, raceName);
        }

        /// <summary>True when a new player may start in this recipe: not denied, and on the allow list.</summary>
        public static bool IsAllowedForPlayerStart(string itemName)
        {
            return !IsDenied(itemName) && Contains(PlayerStartAllowedBaseNames, ToBaseName(itemName));
        }

        private static bool IsFemaleRace(string raceName)
        {
            return !string.IsNullOrEmpty(raceName) &&
                   raceName.IndexOf(FemaleRaceFragment, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool PairConflicts(string left, string right)
        {
            return (IsBackpack(left) && IsStraps(right)) || (IsStraps(left) && IsBackpack(right));
        }

        private static bool IsStraps(string itemName)
        {
            return !string.IsNullOrEmpty(itemName) &&
                   itemName.StartsWith(BackpackStrapsPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBackpack(string itemName)
        {
            return !string.IsNullOrEmpty(itemName) &&
                   itemName.StartsWith(BackpackPrefix, StringComparison.OrdinalIgnoreCase) &&
                   !IsStraps(itemName);
        }

        private static bool Contains(string[] names, string itemName)
        {
            if (string.IsNullOrEmpty(itemName)) return false;

            for (var i = 0; i < names.Length; i++)
                if (string.Equals(names[i], itemName, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }
    }
}
