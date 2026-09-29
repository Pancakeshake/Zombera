#region

using System;
using System.Collections.Generic;
using System.IO;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.UI.Menus.CharacterCreation;

#endregion

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Fills the appearance catalog's wardrobe options from the UMA library.
    /// </summary>
    /// <remarks>
    ///     THE CATALOG IS THE ONLY WAY THE RUNTIME CAN NAME A RECIPE. A player build has no AssetDatabase, and the
    ///     recipes live in a folder that is not a <c>Resources</c> root - so the list of styles a row can offer has to
    ///     be written into a serialized asset at build time. It was empty, which is why the Hair row could only ever
    ///     say "None" while the library held several styles.
    ///     <para>
    ///         THE NAMES ARE THE RECIPES' OWN. <c>DynamicCharacterAvatar.SetSlot(slot, recipeName)</c> resolves the
    ///         name against the library, and the capture path writes <c>UMATextRecipe.name</c> back into the profile -
    ///         so this writes exactly that, and a captured profile round-trips.
    ///     </para>
    ///     <para>
    ///         ONE ENTRY PER COMPATIBLE RACE, NOT ONE PER RECIPE. The catalog's option carries a single race tag and
    ///         <c>GetWardrobeOptions</c> compares it for equality, so a recipe the library marks compatible with both
    ///         humans cannot be expressed once - it would disappear from whichever row did not match. Emitting it per
    ///         race keeps the library's own OR-meaning.
    ///     </para>
    /// </remarks>
    public static class CharacterWardrobeOptionCollector
    {
        private const string CatalogPath = "Assets/02_Shared/ScriptableObjects/CharacterAppearanceCatalog.asset";

        /// <summary>The wardrobe slots the creator offers, in the order they are written.</summary>
        /// <remarks>
        ///     A LIST RATHER THAN A CONSTANT because the catalog is read per slot and the hair and beard controls are
        ///     two rows of the same kind. Slots the panel does not show - legs, torso, feet - are deliberately absent:
        ///     an option nothing can select is data that reads as a feature.
        /// </remarks>
        private static readonly string[] Slots = { "Hair", "Beard" };

        public static void Collect()
        {
            var full = Path.GetFullPath(CatalogPath);
            var catalog = AssetDatabase.LoadAssetAtPath<CharacterAppearanceCatalog>(CatalogPath);
            if (catalog == null)
            {
                throw new FileNotFoundException("No appearance catalog at '" + full + "'.", full);
            }

            var options = new List<CharacterWardrobeOption>();
            var paths = RecipePaths();
            var otherRaces = 0;

            foreach (var path in paths)
            {
                var recipe = AssetDatabase.LoadAssetAtPath<UMATextRecipe>(path);
                if (recipe == null) continue;

                var slot = MatchSlot(recipe.wardrobeSlot);
                if (slot == null) continue;

                var races = RaceTags(catalog, recipe);
                if (races.Count == 0)
                {
                    // DECLARED FOR A RACE THIS CREATOR CANNOT SHOW. The library carries demo and example content - a
                    // toon hairstyle, a physics-probe tail - that names its own race, and offering it here would put a
                    // style in the list that SetSlot cannot dress: the click would look like it did nothing. They are
                    // counted rather than ignored so the number in the log explains the list's length.
                    otherRaces++;
                    continue;
                }

                foreach (var race in races)
                {
                    options.Add(new CharacterWardrobeOption
                    {
                        recipeName = recipe.name,
                        displayName = DisplayNameFor(recipe),
                        slotName = slot,
                        raceTag = race
                    });
                }
            }

            if (options.Count == 0)
            {
                // NEVER WIPE ON AN EMPTY SCAN. A library that has moved, or a search that stops matching after an
                // upgrade, would otherwise silently empty the catalog and take the hair rows down with it - and the
                // symptom would look like the UI's fault.
                Debug.LogWarning("[CharacterWardrobeOptionCollector] No " + string.Join("/", Slots)
                                 + " recipes found under Assets; the catalog's " + catalog.wardrobeOptions.Count
                                 + " existing option(s) were left alone.");
                return;
            }

            options.Sort(Compare);

            catalog.wardrobeOptions = options;
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            Debug.Log("[CharacterWardrobeOptionCollector] Wrote " + options.Count + " wardrobe option(s) from "
                      + paths.Count + " recipe asset(s): " + Summarise(options) + ". Skipped " + otherRaces
                      + " recipe(s) declared for races the catalog does not list.");
        }

        /// <summary>Every recipe asset the search can see, without duplicates from the two type filters.</summary>
        /// <remarks>
        ///     TWO FILTERS, BECAUSE ONE MISSES HALF THE LIBRARY. The example content uses <c>UMAWardrobeRecipe</c> and
        ///     the contributed content uses the plainer <c>UMATextRecipe</c>, and a type filter matches the type it
        ///     names - so searching for either alone finds a different subset of the same shelf.
        /// </remarks>
        private static List<string> RecipePaths()
        {
            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string[] filters = { "t:UMAWardrobeRecipe", "t:UMATextRecipe" };
            foreach (var filter in filters)
                foreach (var guid in AssetDatabase.FindAssets(filter))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(path)) continue;
                    if (!seen.Add(path)) continue;

                    paths.Add(path);
                }

            return paths;
        }

        /// <summary>The catalog's spelling of a recipe's slot, or null when the panel has no row for it.</summary>
        private static string MatchSlot(string recipeSlot)
        {
            if (string.IsNullOrWhiteSpace(recipeSlot)) return null;

            var trimmed = recipeSlot.Trim();
            foreach (var slot in Slots)
                if (string.Equals(slot, trimmed, StringComparison.OrdinalIgnoreCase))
                    return slot;

            return null;
        }

        /// <summary>
        ///     The race tags one recipe becomes, one per race the catalog knows and the recipe declares.
        /// </summary>
        /// <remarks>
        ///     AN EMPTY DECLARATION MEANS EVERY RACE, which is what <c>GetWardrobeOptions</c> already assumes - so it
        ///     becomes a single untagged option rather than one per race.
        ///     <para>
        ///         A DECLARATION THAT MATCHES NOTHING RETURNS NOTHING, and the recipe is dropped. It is tempting to fall
        ///         back to an untagged entry so the style is "not lost", and it is wrong: the library's examples declare
        ///         their own races, and an untagged entry is offered to every race - so the fallback's effect is to put
        ///         styles in the list that cannot be worn, which reads as a click that does nothing.
        ///     </para>
        /// </remarks>
        private static List<string> RaceTags(CharacterAppearanceCatalog catalog, UMATextRecipe recipe)
        {
            var tags = new List<string>();
            var declared = recipe.compatibleRaces;

            if (declared == null || declared.Count == 0)
            {
                tags.Add(string.Empty);
                return tags;
            }

            if (catalog.races != null)
                foreach (var race in catalog.races)
                    foreach (var compatible in declared)
                        if (race != null && string.Equals(race.name, compatible, StringComparison.OrdinalIgnoreCase))
                        {
                            tags.Add(race.name);
                            break;
                        }

            return tags;
        }

        /// <summary>The style's readable name, which the library spells out for the reader.</summary>
        private static string DisplayNameFor(UMATextRecipe recipe)
        {
            return string.IsNullOrWhiteSpace(recipe.DisplayValue) ? recipe.name : recipe.DisplayValue.Trim();
        }

        private static int Compare(CharacterWardrobeOption left, CharacterWardrobeOption right)
        {
            var slot = string.Compare(left.slotName, right.slotName, StringComparison.OrdinalIgnoreCase);
            if (slot != 0) return slot;

            var race = string.Compare(left.raceTag, right.raceTag, StringComparison.OrdinalIgnoreCase);
            if (race != 0) return race;

            var name = string.Compare(left.displayName, right.displayName, StringComparison.OrdinalIgnoreCase);
            return name != 0 ? name : string.Compare(left.recipeName, right.recipeName, StringComparison.Ordinal);
        }

        private static string Summarise(List<CharacterWardrobeOption> options)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var option in options)
            {
                counts.TryGetValue(option.slotName, out var count);
                counts[option.slotName] = count + 1;
            }

            var parts = new List<string>();
            foreach (var pair in counts) parts.Add(pair.Value + " " + pair.Key);

            return string.Join(", ", parts);
        }
    }
}
