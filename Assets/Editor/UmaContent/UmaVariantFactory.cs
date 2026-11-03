#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Inventory;

namespace Zombera.Editor
{
    /// <summary>
    ///     Makes a COLOUR VARIANT of an existing garment: its own recipe and its own inventory item, sharing
    ///     the original's slot, overlay and mesh.
    ///     <para>
    ///     This is the whole point of the colour work. A variant adds NO mesh - the recipe references the same
    ///     <c>SlotDataAsset</c>, so a 2753-vertex garment is stored once no matter how many colours exist -
    ///     and NO texture, because the colour is a UMA shared tint on a white mask rather than a baked
    ///     albedo. What a variant actually costs is one recipe, one <c>ItemDefinition</c>, one
    ///     <c>ArmorData</c> and one icon.
    ///     </para>
    ///     <para>
    ///     Measured for comparison: before this, each item carried its own 287 KB slot holding the same mesh,
    ///     and a colour would have meant either a new slot or a new albedo texture per colour.
    ///     </para>
    /// </summary>
    public static class UmaVariantFactory
    {
        /// <summary>What a variant run did, for the caller to report.</summary>
        public sealed class Result
        {
            public bool Ok;
            public string Error;
            public string RecipePath;
            public string ItemPath;
            public string IconPath;
            public string SharedSlotPath;
            public readonly List<string> Notes = new List<string>();
        }

        /// <summary>
        ///     Creates <paramref name="variantName" /> as a colour variant of the garment in
        ///     <paramref name="itemFolder" />. <paramref name="itemName" /> is the SHAPE's name - the folder's
        ///     item - and the variant is named after both.
        /// </summary>
        public static Result Create(
            string itemFolder, string itemName, string variantName, Color colour, string sourceRace,
            string category, SlotDataAsset slot, bool captureIcon = true)
        {
            var result = new Result();

            if (slot == null) { result.Error = "no slot to share."; return result; }
            if (string.IsNullOrWhiteSpace(variantName)) { result.Error = "no variant name."; return result; }

            var umaFolder = itemFolder + "/" + UmaContentPipelineRegistry.UmaSubfolderName(itemName);
            var variantItemName = itemName + "_" + variantName;

            result.SharedSlotPath = AssetDatabase.GetAssetPath(slot);

            // The overlay is shared too - a variant differs only by the colour applied to it.
            var overlay = AssetDatabase.LoadAssetAtPath<OverlayDataAsset>(
                umaFolder + "/" + itemName + "_Overlay.asset");
            if (overlay == null) { result.Error = "no overlay at " + umaFolder; return result; }

            var recipePath = umaFolder + "/" + variantItemName + "_Recipe.asset";
            var recipe = BuildRecipe(recipePath, slot, overlay, variantItemName, colour, out var recipeError);
            if (recipe == null) { result.Error = recipeError; return result; }
            result.RecipePath = recipePath;

            recipe.wardrobeSlot = category;
            recipe.compatibleRaces = new List<string> { sourceRace };
            recipe.suppressWardrobeSlots = new List<string>();
            recipe.DisplayValue = variantItemName;
            EditorUtility.SetDirty(recipe);
            UmaScopedSave.Save(recipe);

            // REGISTER BEFORE RENDERING. SetSlot(slotName, recipeName) resolves the recipe BY NAME through the
            // indexer's raceRecipes, so an unregistered recipe dresses nothing - measured, the first variant
            // icon came back as a NUDE avatar from an otherwise correct recipe that shared the right slot.
            // EvilAddAsset is needed as well as ForceSave: the latter only persists what the former added.
            var indexer = UMAAssetIndexer.Instance;
            if (indexer == null)
            {
                result.Error = "UMAAssetIndexer.Instance is null; the variant could not be registered.";
                return result;
            }

            indexer.EvilAddAsset(typeof(UMAWardrobeRecipe), recipe);
            indexer.ForceSave();
            result.Notes.Add("indexed recipe '" + recipe.name + "'");

            var item = BuildItem(itemFolder, itemName, variantItemName, variantName, category, recipe,
                out var itemError);
            if (item == null) { result.Error = itemError; return result; }
            result.ItemPath = AssetDatabase.GetAssetPath(item);

            RegisterForSaves(item, result);

            if (captureIcon)
            {
                var iconFolder = itemFolder + "/Icons";
                UmaFolderUtility.EnsureFolder(iconFolder);
                var iconPath = iconFolder + "/" + variantItemName + ".png";

                // THREE OUTCOMES, AND ALL THREE MUST SAY SOMETHING. A capture that returned true but left no
                // imported Sprite recorded nothing at all - the item kept a null inventoryIcon while the run still
                // reported it created, so the manifest and the assets disagreed with no diagnostic. The shape's own
                // icon goes through UmaIconCaptureStage, which fails on exactly this; a variant never reaches it.
                if (UmaDressedAvatar.CaptureIcon(recipe, sourceRace, slot, category, iconPath, out var iconError))
                {
                    var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(iconPath);
                    if (sprite != null)
                    {
                        item.inventoryIcon = sprite;
                        EditorUtility.SetDirty(item);
                        UmaScopedSave.Save(item);
                        result.IconPath = iconPath;
                    }
                    else
                    {
                        result.Error = "icon was written but did not import as a Sprite: " + iconPath;
                        result.Notes.Add(result.Error);
                    }
                }
                else
                {
                    result.Error = "icon not captured: " + iconError;
                    result.Notes.Add(result.Error);
                }
            }

            // OK REQUIRES THE ICON THAT WAS REQUESTED. The recipe, item and armor exist either way, but an item
            // whose inventoryIcon is null is not the variant the caller asked for, so it is reported as a failure
            // rather than counted as created.
            result.Ok = !captureIcon || result.IconPath != null;
            return result;
        }

        /// <summary>
        ///     A recipe for the variant, carrying the variant's colour as a NAMED shared colour.
        ///     <para>
        ///     Mirrors <c>UmaBuildRecipeStage.BakeTint</c>, and for the same measured reason: the packer only
        ///     records a colour for an overlay whose <c>colorData</c> matches an entry of
        ///     <c>recipe.sharedColors</c> by name AND equality, and an overlay with no colour binds to nothing.
        ///     One <see cref="OverlayColorData" /> instance serves both so the equality test cannot fail.
        ///     </para>
        /// </summary>
        private static UMAWardrobeRecipe BuildRecipe(
            string recipePath, SlotDataAsset slot, OverlayDataAsset overlay,
            string variantItemName, Color colour, out string error)
        {
            error = null;

            var colourData = new OverlayColorData(3);
            colourData.name = UmaContentPipelineRegistry.TintColourNameFor(variantItemName);
            colourData.color = colour;

            var umaRecipe = new UMAData.UMARecipe();
            umaRecipe.ClearDna();

            var slotData = new SlotData(slot);
            var overlayData = new OverlayData(overlay);
            overlayData.colorData = colourData;
            slotData.AddOverlay(overlayData);
            umaRecipe.SetSlot(0, slotData);
            umaRecipe.sharedColors = new[] { colourData };

            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(recipePath);
            if (recipe == null)
            {
                recipe = ScriptableObject.CreateInstance<UMAWardrobeRecipe>();
                AssetDatabase.CreateAsset(recipe, recipePath);
            }

            // THE CHECK THAT CAN FAIL, BEFORE THE CALL THAT WRITES. `recipe` is either a loaded asset or
            // CreateInstance's result, which is never null, so the old `recipe == null` after Save could not fire -
            // and a failed CreateAsset leaves an unpersisted object in memory, which then went out as a RecipePath
            // with nothing behind it. The asset actually existing on disk is the real test.
            if (AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(recipePath) == null)
            {
                error = "recipe could not be created at " + recipePath;
                return null;
            }

            recipe.Save(umaRecipe, UMAContextBase.Instance);
            EditorUtility.SetDirty(recipe);

            return recipe;
        }

        /// <summary>
        ///     The variant's <c>ItemDefinition</c> and <c>ArmorData</c>, alongside the shape's own so the
        ///     inventory presents them as siblings.
        /// </summary>
        private static ItemDefinition BuildItem(
            string itemFolder, string itemName, string variantItemName, string variantName, string category,
            UMAWardrobeRecipe recipe, out string error)
        {
            error = null;

            var dataFolder = itemFolder + "/Data";
            UmaFolderUtility.EnsureFolder(dataFolder);

            var itemPath = dataFolder + "/" + variantItemName + ".asset";
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(itemPath);
            var created = false;
            if (item == null)
            {
                item = ScriptableObject.CreateInstance<ItemDefinition>();
                AssetDatabase.CreateAsset(item, itemPath);
                created = true;
            }

            item.itemId = UmaContentPipelineRegistry.BuildId(
                UmaContentPipelineRegistry.ItemIdPrefix, category, variantItemName);
            // "<Variant> <Shape>" - "Blue T-shirt" - because a variant IS the shape in a colour, and a label
            // reading just "Blue" does not say what of. The shape's own item keeps its plain name.
            item.displayName = variantName + " " + ShapeDisplayName(itemFolder, itemName);
            item.itemType = ItemType.Generic;
            item.weight = 1f;
            item.stackable = false;
            item.maxStack = 1;
            // New items only: a rebuild must keep a price someone has set.
            if (created) item.economyValue = ItemDefinition.DefaultEconomyValue;
            item.appearanceWardrobeRecipe = recipe;
            item.appearanceWardrobeRecipeName = recipe.name;
            item.appearanceWardrobeSlotOverride = category;

            // Null means "no single slot" - unmapped, or ambiguous such as "Hands". Never default(): that is
            // PrimaryWeapon = 0, which would force every glove into the primary-weapon hand.
            var equipSlot = UmaContentPipelineRegistry.TryGetEquipmentSlot(category);
            if (equipSlot.HasValue)
            {
                item.enforceSpecificEquipSlot = true;
                item.forcedEquipSlot = equipSlot.Value;
            }
            else
            {
                item.enforceSpecificEquipSlot = false;
            }

            var armor = EnsureArmor(dataFolder, variantItemName, variantName, recipe, out var armorError);
            if (armor == null) { error = armorError; return null; }

            item.equippedArmorData = armor;
            EditorUtility.SetDirty(item);
            UmaScopedSave.Save(item, armor);
            return item;
        }

        private static ArmorData EnsureArmor(
            string dataFolder, string variantItemName, string displayName, UMAWardrobeRecipe recipe,
            out string error)
        {
            error = null;

            var armorPath = dataFolder + "/" + variantItemName + "_Armor.asset";
            var armor = AssetDatabase.LoadAssetAtPath<ArmorData>(armorPath);
            if (armor == null)
            {
                armor = ScriptableObject.CreateInstance<ArmorData>();
                AssetDatabase.CreateAsset(armor, armorPath);
            }

            armor.armorId = variantItemName;
            armor.displayName = displayName;
            if (recipe != null)
            {
                var slot = UmaContentPipelineRegistry.TryGetEquipmentSlot(recipe.wardrobeSlot);
                if (slot.HasValue) armor.equipSlot = slot.Value;
            }

            EditorUtility.SetDirty(armor);
            return armor;
        }

        /// <summary>
        ///     Adds the variant to <c>ItemSaveRegistry</c>, which the save system resolves <c>itemId</c>
        ///     through. A missing entry does not error - the item simply loads back as NULL - so a variant that
        ///     skipped this would appear to work in the editor and vanish from a save.
        ///     </summary>
        private static void RegisterForSaves(ItemDefinition item, Result result)
        {
            var guids = AssetDatabase.FindAssets("t:ItemSaveRegistry");
            if (guids == null || guids.Length == 0)
            {
                result.Notes.Add("NOTE no ItemSaveRegistry asset; the variant is not registered for saves.");
                return;
            }

            for (var g = 0; g < guids.Length; g++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[g]);
                var registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(path);
                if (registry == null) continue;

                registry.items ??= new List<ItemDefinition>();

                if (registry.items.Find(i => i != null && i.itemId == item.itemId) == null)
                {
                    registry.items.Add(item);
                    EditorUtility.SetDirty(registry);
                    UmaScopedSave.Save(registry);
                    result.Notes.Add("registered in ItemSaveRegistry, entries=" + registry.items.Count);
                }

                return;
            }
        }

        /// <summary>
        ///     The SHAPE's own display name, so a variant reads "Blue T-shirt" rather than being labelled after
        ///     its asset name. Falls back to the asset name when the shape's item does not exist yet.
        /// </summary>
        private static string ShapeDisplayName(string itemFolder, string itemName)
        {
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(
                itemFolder + "/Data/" + itemName + ".asset");

            if (item != null && !string.IsNullOrWhiteSpace(item.displayName))
                return item.displayName.Trim();

            return itemName;
        }

        /// <summary>Folder a variant's assets live in, for callers that need to look before they leap.</summary>
        public static bool ShapeExists(string itemFolder, string itemName)
        {
            var umaFolder = itemFolder + "/" + UmaContentPipelineRegistry.UmaSubfolderName(itemName);
            return File.Exists(UmaFolderUtility.ToAbsolute(umaFolder + "/" + itemName + "_slot.asset"));
        }
    }
}
#endif
