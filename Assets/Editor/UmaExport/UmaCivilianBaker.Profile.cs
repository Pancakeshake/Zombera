#if UNITY_EDITOR
// UmaCivilianBaker.Profile.cs
// Race, seeded wardrobe and the per-seed profile sidecar for a crowd civilian.
//
// THE WARDROBE POOL SOURCE IS BuildWardrobePools. It is deliberately one method: it scans the shipped
// garment-pipeline recipes at bake time, filtered by race and grouped by each recipe's own wardrobeSlot, so
// changing where crowd clothing comes from is a change to one clearly named place.
//
// THE SIDECAR IS WHAT MAKES RECRUITMENT POSSIBLE LATER. It records the profile that ACTUALLY landed (captured
// from the built avatar, not the request), plus race and seed, so Phase 5 can rebuild the same person as a
// live DynamicCharacterAvatar.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        // ------------------------------------------------------------------ wardrobe

        /// <summary>
        ///     THE WARDROBE POOL SOURCE. Change this method to change where crowd clothing comes from.
        ///     <para>
        ///     Pools are built AT BAKE TIME from what exists on disk: every <c>UMAWardrobeRecipe</c> under
        ///     <see cref="UmaContentPipelineRegistry.ClothingRoot" />, filtered to the race in its
        ///     <c>compatibleRaces</c> and grouped by its own <c>wardrobeSlot</c> (one recipe per slot, as UMA
        ///     keys the wardrobe by slot). An empty slot pool is simply left empty.
        ///     </para>
        /// </summary>
        private static Dictionary<string, List<UMAWardrobeRecipe>> BuildWardrobePools(string raceName)
        {
            var pools = new Dictionary<string, List<UMAWardrobeRecipe>>(StringComparer.OrdinalIgnoreCase);
            var seenAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var guids = AssetDatabase.FindAssets(
                "t:UMAWardrobeRecipe", new[] { UmaContentPipelineRegistry.ClothingRoot });

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(path);
                if (recipe == null || recipe.disabled) continue;
                if (!IsCompatibleRace(recipe, raceName)) continue;
                if (IsControlOrTestRecipe(recipe.name, path)) continue;

                var slot = recipe.wardrobeSlot;
                if (!IsGarmentSlot(slot)) continue;

                // IDENTITY IS THE ASSET (GUID/PATH), NOT THE NAME: two different recipes ship as
                // Backpack_Recipe.asset in different folders, so a name is not unique.
                if (!seenAssets.Add(path)) continue;

                if (!pools.TryGetValue(slot, out var pool))
                {
                    pool = new List<UMAWardrobeRecipe>();
                    pools[slot] = pool;
                }

                pool.Add(recipe);
            }

            foreach (var pool in pools.Values)
                pool.Sort((left, right) => string.CompareOrdinal(left.name, right.name));

            return pools;
        }

        private static bool IsGarmentSlot(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return false;
            if (string.Equals(slot, "None", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(slot, "Hair", StringComparison.OrdinalIgnoreCase)) return false;
            return !string.Equals(slot, "Beard", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        ///     Control/test recipes are fit references, not clothing: they are used to fit an asset
        ///     against a body and must never be picked for a civilian.
        /// </summary>
        private static bool IsControlOrTestRecipe(string recipeName, string assetPath)
        {
            if (!string.IsNullOrEmpty(recipeName) &&
                recipeName.IndexOf("_Control", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            if (string.IsNullOrEmpty(assetPath)) return false;

            var relative = assetPath.Replace('\\', '/');
            var root = UmaContentPipelineRegistry.ClothingRoot.TrimEnd('/') + "/";
            if (relative.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                relative = relative.Substring(root.Length);
            else
                return false;

            var segments = relative.Split('/');
            // The last segment is the file itself; a control/test FOLDER is what excludes a recipe.
            for (var i = 0; i < segments.Length - 1; i++)
            {
                if (segments[i].IndexOf("control", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (segments[i].IndexOf("test", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            return false;
        }

        private static bool IsCompatibleRace(UMAWardrobeRecipe recipe, string raceName)
        {
            // UMA treats an empty list as "no restriction"; the pipeline recipes always declare one.
            if (recipe.compatibleRaces == null || recipe.compatibleRaces.Count == 0) return true;

            for (var i = 0; i < recipe.compatibleRaces.Count; i++)
                if (string.Equals(recipe.compatibleRaces[i], raceName, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        private static CharacterAppearanceProfile BuildCrowdProfile(
            string raceName, StringBuilder report, out List<UMAWardrobeRecipe> outfit)
        {
            outfit = new List<UMAWardrobeRecipe>();

            // Hair and beard come from CharacterAppearanceCatalog, per race, seeded (GenerateRandomProfile
            // already does exactly that: hair for both, beard only when the race name contains "Male").
            var profile = AppearanceProfileService.GenerateRandomProfile(raceName);
            profile.raceName = raceName;

            // CROWD ONLY: the garments were fitted against a narrow height band, so a crowd body outside
            // it wears them visibly wrong. The randomiser's 0.4-0.6 range is kept for the player/squad.
            ClampCrowdHeight(profile, report);

            var pools = BuildWardrobePools(raceName);
            var slots = new List<string>(pools.Keys);
            slots.Sort(StringComparer.OrdinalIgnoreCase);
            report.AppendLine("wardrobeSlotPools=" + slots.Count);

            // ONE GARMENT PER BODY SLOT. UMA keys the wardrobe by the recipe's wardrobeSlot, but two
            // recipes in different slots can still add the SAME UMA slot (Cape/Backpack_Recipe and
            // Shoulders/Backpack_Recipe both add "Backpack"), which equips the backpack twice.
            var usedAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedBodySlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var candidates = new List<UMAWardrobeRecipe>();

            for (var i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                var pool = pools[slot];
                if (pool == null || pool.Count == 0) continue;

                CollectWardrobeCandidates(pool, usedAssets, usedBodySlots, candidates);
                if (candidates.Count == 0)
                {
                    report.AppendLine("  outfit[" + slot + "]=SKIPPED (pool=" +
                                      pool.Count.ToString(CultureInfo.InvariantCulture) +
                                      ", every candidate already worn)");
                    continue;
                }

                var recipe = candidates[UnityEngine.Random.Range(0, candidates.Count)];
                var recipePath = AssetDatabase.GetAssetPath(recipe);
                if (!string.IsNullOrEmpty(recipePath)) usedAssets.Add(recipePath);
                RecordBodySlots(recipe, usedBodySlots);

                // Record under the recipe's OWN wardrobeSlot: that is the slot UMA keys the item by,
                // so a live re-apply from the sidecar cannot land it under a different slot.
                var selectionSlot = string.IsNullOrEmpty(recipe.wardrobeSlot) ? slot : recipe.wardrobeSlot;
                profile.wardrobeSelection.SetRecipe(selectionSlot, recipe.name);
                outfit.Add(recipe);
                report.AppendLine("  outfit[" + slot + "]=" + recipe.name +
                                  " (pool=" + pool.Count.ToString(CultureInfo.InvariantCulture) +
                                  ", candidates=" + candidates.Count.ToString(CultureInfo.InvariantCulture) + ")");
            }

            profile.Sanitize();
            return profile;
        }

        /// <summary>
        ///     Fills <paramref name="candidates" /> with the pool recipes that add no garment already
        ///     worn: no repeated asset, and no repeated UMA body slot.
        /// </summary>
        private static void CollectWardrobeCandidates(
            List<UMAWardrobeRecipe> pool, HashSet<string> usedAssets, HashSet<string> usedBodySlots,
            List<UMAWardrobeRecipe> candidates)
        {
            candidates.Clear();

            for (var i = 0; i < pool.Count; i++)
            {
                var recipe = pool[i];
                if (recipe == null) continue;

                var path = AssetDatabase.GetAssetPath(recipe);
                if (!string.IsNullOrEmpty(path) && usedAssets.Contains(path)) continue;
                if (AddsUsedBodySlot(recipe, usedBodySlots)) continue;

                candidates.Add(recipe);
            }
        }

        private static bool AddsUsedBodySlot(UMAWardrobeRecipe recipe, HashSet<string> usedBodySlots)
        {
            var ids = GetBodySlotIds(recipe);
            for (var i = 0; i < ids.Count; i++)
                if (usedBodySlots.Contains(ids[i])) return true;

            return false;
        }

        private static void RecordBodySlots(UMAWardrobeRecipe recipe, HashSet<string> usedBodySlots)
        {
            var ids = GetBodySlotIds(recipe);
            for (var i = 0; i < ids.Count; i++)
                usedBodySlots.Add(ids[i]);
        }

        /// <summary>
        ///     The UMA slots a wardrobe recipe actually adds, read from its packed recipe string.
        ///     <para>
        ///         Read with <see cref="JsonUtility" /> rather than <c>PackedLoad</c>: the latter resolves
        ///         a race through the UMA asset index, and this check only needs the slot ids.
        ///     </para>
        /// </summary>
        private static List<string> GetBodySlotIds(UMAWardrobeRecipe recipe)
        {
            var ids = new List<string>();
            if (recipe == null || string.IsNullOrEmpty(recipe.recipeString)) return ids;

            UMAPackedRecipeBase.UMAPackRecipe packed;
            try
            {
                packed = JsonUtility.FromJson<UMAPackedRecipeBase.UMAPackRecipe>(recipe.recipeString);
            }
            catch (Exception)
            {
                return ids;
            }

            if (packed == null) return ids;

            if (packed.slotsV3 != null && packed.slotsV3.Length > 0)
            {
                for (var i = 0; i < packed.slotsV3.Length; i++) AddBodySlotId(ids, packed.slotsV3[i]?.id);
                return ids;
            }

            if (packed.slotsV2 != null && packed.slotsV2.Length > 0)
            {
                for (var i = 0; i < packed.slotsV2.Length; i++) AddBodySlotId(ids, packed.slotsV2[i]?.id);
                return ids;
            }

            if (packed.packedSlotDataList != null)
                for (var i = 0; i < packed.packedSlotDataList.Length; i++)
                    AddBodySlotId(ids, packed.packedSlotDataList[i]?.slotID);

            return ids;
        }

        private static void AddBodySlotId(List<string> ids, string id)
        {
            if (!string.IsNullOrEmpty(id)) ids.Add(id);
        }

        /// <summary>
        ///     Re-applies the picked garments by ASSET, not by name.
        /// </summary>
        /// <remarks>
        ///     <c>SetSlot(slotName, recipeName)</c> resolves through <c>FindSlotRecipe</c> and does NOTHING
        ///     when that lookup fails - the only signal is a <c>Debug.LogWarning</c> behind
        ///     <c>Debug.isDebugBuild</c>, silent in a batch. The object overload takes <c>wardrobeSlot</c>
        ///     straight off the asset, so a stale name cannot quietly drop a garment.
        /// </remarks>
        private static void ForceApplyOutfit(
            DynamicCharacterAvatar avatar, List<UMAWardrobeRecipe> outfit, StringBuilder report)
        {
            if (avatar == null || outfit == null || outfit.Count == 0) return;

            var applied = 0;
            var changed = 0;
            for (var i = 0; i < outfit.Count; i++)
            {
                var recipe = outfit[i];
                if (recipe == null) continue;

                // The name-based apply inside TryApplyProfile may already have landed it; only touch the
                // wardrobe and rebuild when it did not, so the normal path pays no second BuildCharacter.
                if (avatar.WardrobeRecipes != null &&
                    avatar.WardrobeRecipes.TryGetValue(recipe.wardrobeSlot, out var existing) &&
                    existing == recipe)
                {
                    applied++;
                    continue;
                }

                if (avatar.SetSlot(recipe))
                {
                    applied++;
                    changed++;
                }
                else
                {
                    report.AppendLine("  outfit REFUSED race=" + avatar.activeRace?.name +
                                      " slot=" + recipe.wardrobeSlot + " recipe=" + recipe.name);
                }
            }

            report.AppendLine("garmentsApplied=" + applied.ToString(CultureInfo.InvariantCulture) + "/" +
                              outfit.Count.ToString(CultureInfo.InvariantCulture));
            if (changed > 0)
                avatar.BuildCharacter();
        }

        private static void DescribeWardrobe(DynamicCharacterAvatar avatar, StringBuilder report)
        {
            var wardrobe = avatar.WardrobeRecipes;
            report.AppendLine("wardrobeEntries=" + (wardrobe != null ? wardrobe.Count : 0));
            if (wardrobe == null) return;

            foreach (var entry in wardrobe)
                report.AppendLine("  wardrobe[" + entry.Key + "]=" +
                                  (entry.Value != null ? entry.Value.name : "(null)"));
        }

        private static void AppendOperationReport(
            StringBuilder report, string label, AppearanceProfileOperationReport operation)
        {
            if (operation == null) return;

            report.AppendLine(label + "Report success=" + operation.Success +
                              " warnings=" + operation.Warnings.Count + " errors=" + operation.Errors.Count);
            for (var i = 0; i < operation.Errors.Count; i++)
                report.AppendLine("  " + label + " error: " + operation.Errors[i]);
            for (var i = 0; i < operation.Warnings.Count; i++)
                report.AppendLine("  " + label + " warning: " + operation.Warnings[i]);
        }


        private static void WriteProfileSidecar(
            CivilianBakeRequest request, CharacterAppearanceProfile profile, StringBuilder report)
        {
            var safeProfile = profile ?? CharacterAppearanceProfile.CreateDefault();
            safeProfile.raceName = request.RaceName;

            var wardrobe = ResolveWardrobeAssets(safeProfile, report);
            var sidecar = new CivilianProfileSidecar
            {
                race = request.RaceName,
                seed = request.Seed,
                atlasSize = request.AtlasSize,
                profile = safeProfile,
                wardrobe = wardrobe
            };

            var relative = request.TargetFolder + "/" + request.PrefabName + ".profile.json";
            var absolute = Path.Combine(ProjectRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                File.WriteAllText(absolute, JsonUtility.ToJson(sidecar, true), new UTF8Encoding(false));
                AssetDatabase.ImportAsset(relative);
                report.AppendLine("profileSidecar=" + relative);
                report.AppendLine("profileSidecarWardrobe=" +
                                  safeProfile.wardrobeSelection.entries.Count.ToString(CultureInfo.InvariantCulture));
                report.AppendLine("profileSidecarWardrobeAssets=" +
                                  CountResolvedWardrobeAssets(wardrobe).ToString(CultureInfo.InvariantCulture) +
                                  "/" + wardrobe.Length.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception exception)
            {
                report.AppendLine("profileSidecar FAILED: " + exception.Message);
            }
        }

        /// <summary>
        ///     Records every wardrobe entry by ASSET as well as by name: the sidecar's profile block keeps
        ///     the UMA name, while this block carries the GUID and project path so a live rebuild can
        ///     resolve an ambiguous name (two Backpack_Recipe assets) to the asset that was actually worn.
        /// </summary>
        private static CivilianWardrobeAsset[] ResolveWardrobeAssets(
            CharacterAppearanceProfile profile, StringBuilder report)
        {
            var entries = profile?.wardrobeSelection?.entries;
            if (entries == null || entries.Count == 0) return Array.Empty<CivilianWardrobeAsset>();

            var assets = new List<CivilianWardrobeAsset>(entries.Count);
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (string.IsNullOrEmpty(entry.recipeName)) continue;

                var asset = ResolveWardrobeAsset(entry.slotName, entry.recipeName);
                assets.Add(asset);
                if (string.IsNullOrEmpty(asset.guid))
                    report.AppendLine("  wardrobeAsset UNRESOLVED slot=" + entry.slotName +
                                      " recipe=" + entry.recipeName);
            }

            return assets.ToArray();
        }

        private static CivilianWardrobeAsset ResolveWardrobeAsset(string slotName, string recipeName)
        {
            var asset = new CivilianWardrobeAsset
            {
                slotName = slotName,
                recipeName = recipeName,
                guid = string.Empty,
                path = string.Empty
            };

            // The name filter is only the starting point: the slot decides WHICH same-named asset.
            var guids = AssetDatabase.FindAssets("t:UMAWardrobeRecipe " + recipeName);
            string fallbackPath = null;
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path)) continue;
                if (!string.Equals(Path.GetFileNameWithoutExtension(path), recipeName, StringComparison.Ordinal))
                    continue;

                var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(path);
                if (recipe == null) continue;

                if (string.Equals(recipe.wardrobeSlot, slotName, StringComparison.OrdinalIgnoreCase))
                    return WithAssetIdentity(asset, path);

                if (fallbackPath == null || string.CompareOrdinal(path, fallbackPath) < 0) fallbackPath = path;
            }

            return fallbackPath != null ? WithAssetIdentity(asset, fallbackPath) : asset;
        }

        private static CivilianWardrobeAsset WithAssetIdentity(CivilianWardrobeAsset asset, string path)
        {
            asset.path = path;
            asset.guid = AssetDatabase.AssetPathToGUID(path);
            return asset;
        }

        private static int CountResolvedWardrobeAssets(CivilianWardrobeAsset[] assets)
        {
            var resolved = 0;
            for (var i = 0; i < assets.Length; i++)
                if (!string.IsNullOrEmpty(assets[i].guid)) resolved++;

            return resolved;
        }

        [Serializable]
        private sealed class CivilianProfileSidecar
        {
            public string race;
            public int seed;
            public int atlasSize;
            public CharacterAppearanceProfile profile;
            public CivilianWardrobeAsset[] wardrobe = Array.Empty<CivilianWardrobeAsset>();
        }

        [Serializable]
        private sealed class CivilianWardrobeAsset
        {
            public string slotName;
            public string recipeName;
            public string guid;
            public string path;
        }

    }
}
#endif