#if UNITY_EDITOR
// UmaClothingAssetStages.cs
// BuildOverlay -> BuildRecipe -> BuildItem. The stages that turn a slot into an equippable item.
//
// Traps encoded here:
//
//  * OverlayDataAsset.textureList.Length MUST equal material.channels.Length, and the count is only
//    correct AFTER reading material.material - UMAMaterial.SetupSRP REWRITES the channel array for the
//    active pipeline (5 -> 3 under URP for UMA SSS Material). Hardcoding 5 indexes out of range in the
//    atlas pass. textureList[0] must also be non-null: GetAlphaMask falls back to it.
//  * UMAEditorUtilities.CreateRecipe sets NEITHER wardrobeSlot NOR compatibleRaces. Without
//    compatibleRaces the recipe is unreachable by SetSlot(slotName, recipeName) AND its packed JSON keeps
//    race="", because PackRecipeV3 only writes a race when one is set.
//  * SetSlot(slotName, recipeName) matches on the asset FILE NAME, not DisplayValue.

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
    // ------------------------------------------------------------------ BuildOverlay

    /// <summary>Builds the <c>OverlayDataAsset</c> that carries the garment's texture.</summary>
    public sealed class UmaBuildOverlayStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.BuildOverlay;

        public void Execute(UmaContentContext context)
        {
            context.Section("BuildOverlay");

            var slot = context.Slot;
            if (slot == null || slot.material == null)
            {
                context.Fail("no slot, or slot has no UMAMaterial, so channel count is unknown.");
                return;
            }

            // Reading .material forces UMAMaterial.SetupSRP(), which rewrites channels for the active
            // pipeline. The count is only meaningful AFTER this line.
            var unityMaterial = slot.material.material;
            var channelCount = slot.material.channels.Length;

            if (unityMaterial == null || channelCount == 0)
            {
                context.Fail("UMAMaterial has no Unity material or no channels.");
                return;
            }

            // ONE TEXTURE PER CHANNEL. This used to assign a single texture to every slot, which put the
            // albedo into the normal map and the metallic map too. See UmaOverlayTextures for why a channel
            // needs BOTH its type and its property name to be identified.
            //
            // IMPORT THE SOURCE MESH'S OWN TEXTURES FIRST. Measured: the Meshy T-shirt shipped a 2.7 MB albedo beside
            // its FBX and the overlay was built from three 4x4 placeholders, which is why every render of it read as
            // blank fabric. Nothing had ever copied them into Material/, which is the only place Resolve looks.
            var notes = new List<string>();
            var sourceNotes = UmaOverlayTextures.ImportSourceTextures(context);
            for (var i = 0; i < sourceNotes.Count; i++) context.Line(sourceNotes[i]);

            var textures = UmaOverlayTextures.Resolve(context, slot.material, notes);

            if (textures == null || textures.Length == 0)
            {
                context.Fail("no textures resolved for the overlay.");
                return;
            }

            var umaFolder = context.ItemFolder + "/" + UmaContentPipelineRegistry.UmaSubfolderName(context.ItemName);
            var overlayPath = umaFolder + "/" + context.ItemName + "_Overlay.asset";

            var overlay = AssetDatabase.LoadAssetAtPath<OverlayDataAsset>(overlayPath);
            if (overlay == null)
            {
                overlay = ScriptableObject.CreateInstance<OverlayDataAsset>();
                AssetDatabase.CreateAsset(overlay, overlayPath);
            }

            overlay.overlayName = context.ItemName;
            // nameHash is [NonSerialized] and only recomputed OnAfterDeserialize, so set it for this session.
            overlay.nameHash = UMAUtils.StringToHash(overlay.overlayName);
            overlay.material = slot.material;
            overlay.materialName = slot.material.name;
            overlay.overlayType = OverlayDataAsset.OverlayType.Normal;
            overlay.rect = new Rect(0f, 0f, 0f, 0f);

            overlay.textureList = textures;
            overlay.overlayBlend = new OverlayDataAsset.OverlayBlend[textures.Length];
            overlay.tags = new string[0];

            EditorUtility.SetDirty(overlay);
            UmaScopedSave.Save(context, overlay);

            context.Overlay = overlay;
            context.Line("overlay=" + overlayPath + " channels=" + textures.Length);
            for (var i = 0; i < notes.Count; i++)
                context.Line(notes[i]);
        }
    }

    // ------------------------------------------------------------------ BuildRecipe

    /// <summary>Builds the wardrobe recipe that makes the slot wearable.</summary>
    public sealed class UmaBuildRecipeStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.BuildRecipe;

        public void Execute(UmaContentContext context)
        {
            context.Section("BuildRecipe");

            var slot = context.Slot;
            var overlay = context.Overlay;
            if (slot == null || overlay == null)
            {
                context.Fail("missing slot or overlay.");
                return;
            }

            var umaFolder = context.ItemFolder + "/" + UmaContentPipelineRegistry.UmaSubfolderName(context.ItemName);
            var recipePath = umaFolder + "/" + context.ItemName + "_Recipe.asset";

            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(recipePath);
            if (recipe == null)
            {
                recipe = UMAEditorUtilities.CreateRecipe(
                    recipePath, slot, overlay, slot.slotName, addToGlobalLibrary: false);

                if (recipe == null)
                {
                    context.Fail("UMAEditorUtilities.CreateRecipe returned null.");
                    return;
                }
            }

            // BAKE THE TINT INTO THE RECIPE. CreateRecipe produces an overlay with NO colour, and an overlay
            // with no colour name binds to nothing - see UmaContentPipelineRegistry.TintColourNameFor for the
            // measured reason. This rebuilds the packed payload with a named shared colour, leaving the asset
            // itself (and its GUID) in place.
            BakeTint(recipe, slot, overlay, context);

            // None of these are set by CreateRecipe. Without compatibleRaces the recipe is unreachable by
            // SetSlot(slotName, recipeName) and its packed JSON keeps race="".
            recipe.wardrobeSlot = context.Category;
            var compatibleRaces = ResolveCompatibleRaces(slot, context);
            recipe.compatibleRaces = compatibleRaces;
            // Hides is scoped to the races the recipe actually claims. Hiding another race's body slot is
            // harmless at runtime (the slot is not in that avatar's recipe) but it is misleading in the
            // inspector and hides the fact that the garment is single-race.
            recipe.Hides = ResolveHides(context.Category, compatibleRaces, context);
            recipe.HideTags = ResolveHideTags(context.Category, context);
            recipe.suppressWardrobeSlots = new List<string>();
            recipe.DisplayValue = context.ItemName;

            EditorUtility.SetDirty(recipe);
            UmaScopedSave.Save(context, recipe);

            context.Recipe = recipe;
            context.Line("recipe=" + recipePath);
            context.Line("wardrobeSlot=" + recipe.wardrobeSlot +
                         " compatibleRaces=" + string.Join(",", recipe.compatibleRaces));
            context.Line("hides=" + (recipe.Hides.Count > 0 ? string.Join(",", recipe.Hides) : "(none)"));
            context.Line("tint=" + UmaContentPipelineRegistry.TintColourNameFor(context.ItemName) + " " +
                         context.TintColour.ToString("F3") +
                         (context.TintColour == Color.white ? "  (white = no tint)" : string.Empty));
        }

        /// <summary>
        ///     Rebuilds the recipe's packed payload so its overlay carries a NAMED shared colour.
        ///     <para>
        ///     This is the whole of colour-as-data. <c>UMAPackedRecipeBase</c> stores a colour for an overlay
        ///     only when the overlay's <c>colorData</c> matches an entry of <c>recipe.sharedColors</c> by NAME
        ///     and by equality; that index is what is written to disk, and on load it becomes
        ///     <c>overlayData.colorData</c>, which <c>UMAGeneratorPro</c> reads as
        ///     <c>baseColor = overlay0.colorData.color</c>. With the diffuse channel typed
        ///     <c>TintedTexture</c>, <c>TextureProcessPro</c> then applies it as
        ///     <c>material.color = fragment.baseColor</c>.
        ///     </para>
        ///     <para>
        ///     The SAME <see cref="OverlayColorData" /> instance is used for the overlay and for
        ///     <c>sharedColors</c>, because the packer's match is an equality test and one instance cannot
        ///     fail to equal itself.
        ///     </para>
        /// </summary>
        private static void BakeTint(UMAWardrobeRecipe recipe, SlotDataAsset slot, OverlayDataAsset overlay,
            UmaContentContext context)
        {
            var colourData = new OverlayColorData(3);
            colourData.name = UmaContentPipelineRegistry.TintColourNameFor(context.ItemName);
            colourData.color = context.TintColour;

            var umaRecipe = new UMAData.UMARecipe();
            umaRecipe.ClearDna();

            var slotData = new SlotData(slot);
            if (overlay != null)
            {
                var overlayData = new OverlayData(overlay);
                overlayData.colorData = colourData;
                slotData.AddOverlay(overlayData);
            }

            umaRecipe.SetSlot(0, slotData);
            umaRecipe.sharedColors = new[] { colourData };

            recipe.Save(umaRecipe, UMAContextBase.Instance);
        }

        /// <summary>
        ///     A race is compatible only if the slot's (already aligned) bindposes match that race's own for
        ///     every bone they share. Measured: a torso garment aligned to HumanMale disagrees with
        ///     HumanFemale on all 19 bones, so claiming both would produce 19 duplicate bones on the female -
        ///     each one a bone nothing animates.
        ///     <para>
        ///     This does NOT cross-check the mesh itself, only the skeleton. A garment cut from the male body
        ///     will also fit the male body better geometrically; that is the artist's call, and the safe
        ///     default here is to claim only what the skeleton proves.
        ///     </para>
        /// </summary>
        private static List<string> ResolveCompatibleRaces(SlotDataAsset slot, UmaContentContext context)
        {
            var compatible = new List<string>();
            var data = slot.meshData;

            for (var r = 0; r < UmaContentPipelineRegistry.PlayableRaces.Length; r++)
            {
                var race = UmaContentPipelineRegistry.PlayableRaces[r];
                if (!UmaRaceSkeleton.TryLoad(race, out var skeleton, out _))
                    continue;

                var mismatches = 0;
                var compared = 0;

                for (var i = 0; i < data.boneNameHashes.Length && i < data.bindPoses.Length; i++)
                {
                    if (!skeleton.BindPosesByBoneHash.TryGetValue(data.boneNameHashes[i], out var pose))
                        continue;

                    compared++;
                    if (UmaRaceSkeleton.MaxElementDelta(data.bindPoses[i], pose) >
                        UmaRaceSkeleton.BindPoseTolerance)
                    {
                        mismatches++;
                    }
                }

                if (mismatches == 0 && compared > 0)
                {
                    compatible.Add(race);
                    context.Line("compatible with " + race + " (" + compared + " bone(s) compared, all match)");
                }
                else
                {
                    context.Line("NOT compatible with " + race + ": " + mismatches + " of " + compared +
                                 " bone(s) disagree");
                }
            }

            if (compatible.Count == 0)
            {
                // Alignment should have made the source race match. If nothing does, say so and fall back
                // rather than shipping a recipe no race can resolve.
                context.Line("WARNING no race matched; falling back to SourceRace=" + context.SourceRace);
                compatible.Add(context.SourceRace);
            }

            return compatible;
        }

        /// <summary>
        ///     Resolves <c>Hides</c> to the race's ACTUAL base-recipe slot names. Hardcoding them would hide
        ///     nothing, silently, because the male and female base recipes name their slots differently.
        ///     The item name is passed through because the hide is PER ITEM - see <c>ItemsKeepingFeet</c>.
        ///     <para>
        ///     A slot the item's body-hide MASK covers is skipped: the mask hides individual triangles and
        ///     leaves the rest of the slot visible, which is what keeps a pair of shorts' shins. BuildRecipe
        ///     rewrites Hides on every run, so the skip has to happen here and not in stage ordering.
        ///     </para>
        /// </summary>
        private static List<string> ResolveHides(
            string wardrobeSlot,
            List<string> compatibleRaces,
            UmaContentContext context)
        {
            var hides = new List<string>();
            var fragments = UmaContentPipelineRegistry.BodySlotFragmentsToHide(wardrobeSlot, context.ItemName);
            if (fragments.Count == 0)
                return hides;

            var mask = TryReadMask(context);
            var skipped = new HashSet<string>();
            for (var r = 0; r < compatibleRaces.Count; r++)
                AddRaceHides(compatibleRaces[r], fragments, mask, hides, skipped, context);

            if (hides.Count == 0 && skipped.Count == 0)
                context.Line("WARNING no base-recipe slot matched " + string.Join("/", fragments) +
                             "; the body will show through.");

            return hides;
        }

        private static void AddRaceHides(
            string race,
            IReadOnlyList<string> fragments,
            UmaBodyHideMask mask,
            List<string> hides,
            HashSet<string> skipped,
            UmaContentContext context)
        {
            if (!UmaRaceSkeleton.TryLoad(race, out var skeleton, out _))
                return;

            for (var f = 0; f < fragments.Count; f++)
            {
                var matches = skeleton.FindBodySlots(fragments[f]);
                for (var m = 0; m < matches.Count; m++)
                    AddHide(matches[m], mask, hides, skipped, context);
            }
        }

        private static void AddHide(
            string slotName,
            UmaBodyHideMask mask,
            List<string> hides,
            HashSet<string> skipped,
            UmaContentContext context)
        {
            if (mask != null && mask.Covers(slotName))
            {
                if (skipped.Add(slotName))
                    context.Line("body hide: skip whole-slot " + slotName + " (the mask covers it)");
                return;
            }

            if (!hides.Contains(slotName))
                hides.Add(slotName);
        }

        /// <summary>
        ///     Reads the item's mask for <see cref="ResolveHides" />. A missing file is normal - it means "no mask".
        ///     A malformed one is reported and treated as absent; the BuildBodyHide stage will fail on it with a
        ///     precise parse error, and this method must not fail a recipe build that has not reached that stage.
        /// </summary>
        private static UmaBodyHideMask TryReadMask(UmaContentContext context)
        {
            if (string.IsNullOrEmpty(context.ItemFolder))
                return null;

            var relative = UmaBodyHideMask.RelativePath(context.ItemFolder, context.ItemName);
            var absolute = UmaFolderUtility.ToAbsolute(relative);
            if (!File.Exists(absolute))
                return null;

            if (UmaBodyHideMask.TryRead(absolute, out var mask, out var error))
                return mask;

            context.Line("WARNING could not read " + relative + ": " + error + "; keeping whole-slot hides.");
            return null;
        }

        /// <summary>
        ///     Resolves <c>HideTags</c> - see <see cref="UmaContentPipelineRegistry.BodyTagsToHide" /> for the three
        ///     separate hiding mechanisms and the measurement that identified this one as the missing piece.
        /// </summary>
        private static List<string> ResolveHideTags(string wardrobeSlot, UmaContentContext context)
        {
            var tags = new List<string>();
            var wanted = UmaContentPipelineRegistry.BodyTagsToHide(wardrobeSlot, context.ItemName);
            for (var i = 0; i < wanted.Count; i++)
            {
                tags.Add(wanted[i]);
            }

            if (tags.Count > 0)
            {
                context.Line("hide tags: " + string.Join(",", tags) +
                             " (the body region this garment covers is not drawn inside it)");
            }

            return tags;
        }
    }

    // ------------------------------------------------------------------ BuildItem

    /// <summary>Builds the <c>ItemDefinition</c> and the <c>ArmorData</c> for a garment.</summary>
    public sealed class UmaBuildItemStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.BuildItem;

        public void Execute(UmaContentContext context)
        {
            context.Section("BuildItem");

            var recipe = context.Recipe;
            if (recipe == null)
            {
                context.Fail("missing recipe.");
                return;
            }

            var dataFolder = context.ItemFolder + "/Data";
            UmaFolderUtility.EnsureFolder(dataFolder);

            var itemPath = dataFolder + "/" + context.ItemName + ".asset";
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(itemPath);
            var created = false;
            if (item == null)
            {
                item = ScriptableObject.CreateInstance<ItemDefinition>();
                AssetDatabase.CreateAsset(item, itemPath);
                created = true;
            }

            item.itemId = UmaContentPipelineRegistry.BuildId(
                UmaContentPipelineRegistry.ItemIdPrefix, context.Category, context.ItemName);
            item.displayName = context.ItemName;
            item.itemType = ItemType.Generic;
            item.weight = 1f;
            item.stackable = false;
            item.maxStack = 1;
            // New items only: a rebuild must keep a price someone has set.
            if (created) item.economyValue = ItemDefinition.DefaultEconomyValue;

            // Both are set on purpose: the asset reference is preferred, and the NAME is the fallback path
            // EquipmentSystem.TryApplyWardrobeRecipeName uses when the reference is missing.
            item.appearanceWardrobeRecipe = recipe;
            item.appearanceWardrobeRecipeName = recipe.name;
            item.appearanceWardrobeSlotOverride = context.Category;

            // A NULLABLE SLOT, NOT default(EquipmentSlot). PrimaryWeapon is 0, so the default a failed lookup
            // leaves behind is the primary-weapon hand, not a neutral value - and writing it into the
            // ArmorData made every Cape or Tattoo claim that slot. There is no EquipmentSlot.None, so an
            // unmapped - or ambiguous, such as "Hands", which BOTH hands map to - wardrobe slot writes NO
            // slot, and the field keeps ArmorData's own initial value, exactly as UmaVariantFactory does.
            EquipmentSlot? equipSlot = UmaContentPipelineRegistry.TryGetEquipmentSlot(context.Category);
            if (equipSlot.HasValue)
            {
                item.enforceSpecificEquipSlot = true;
                item.forcedEquipSlot = equipSlot.Value;
            }
            else
            {
                item.enforceSpecificEquipSlot = false;
                context.Line("NOTE wardrobe slot '" + context.Category +
                             "' has no single EquipmentSlot; leaving the equip slot unforced.");
            }

            EditorUtility.SetDirty(item);

            var armor = EnsureArmorData(dataFolder, context, equipSlot);
            item.equippedArmorData = armor;

            EditorUtility.SetDirty(item);
            UmaScopedSave.Save(context, item, armor);

            context.Item = item;
            context.Line("item=" + itemPath + " itemId=" + item.itemId);
            context.Line("armor=" + (armor != null ? AssetDatabase.GetAssetPath(armor) : "(none)"));
        }

        private static ArmorData EnsureArmorData(
            string dataFolder,
            UmaContentContext context,
            EquipmentSlot? equipSlot)
        {
            var armorPath = dataFolder + "/" + context.ItemName + "_Armor.asset";
            var armor = AssetDatabase.LoadAssetAtPath<ArmorData>(armorPath);
            if (armor == null)
            {
                armor = ScriptableObject.CreateInstance<ArmorData>();
                AssetDatabase.CreateAsset(armor, armorPath);
            }

            armor.armorId = UmaContentPipelineRegistry.BuildId(
                UmaContentPipelineRegistry.ArmorIdPrefix, context.Category, context.ItemName);
            armor.displayName = context.ItemName;
            if (equipSlot.HasValue)
                armor.equipSlot = equipSlot.Value;
            EditorUtility.SetDirty(armor);
            return armor;
        }
    }
}
#endif
