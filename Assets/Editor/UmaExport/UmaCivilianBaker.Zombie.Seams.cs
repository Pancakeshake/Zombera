#if UNITY_EDITOR
// UmaCivilianBaker.Zombie.Seams.cs
// The three baker seams for the baked UMA zombie look (design §2.1, §3.1-§3.3).
//
// EVERY SEAM RUNS FOR A CIVILIAN AND A LEGACY BAKE. Each implementation therefore returns
// immediately unless request.IsZombie. The one exception is deliberate and documented in the
// brief: DecoratePrefab stamps BakedBodyId on EVERY baked body, because the death->turn path
// reads that id back from a civilian. Nothing else here touches a non-zombie request.

using System;
using System.Collections.Generic;
using System.Globalization;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.AI;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        // Template zombie prefab (Zombie Type1.prefab) and its controller (Zombie_Default.controller).
        private const string ZombieTemplateGuid = "159d3a1ccfbc58d4fa06369335a4efa7";
        private const string ZombieControllerGuid = "80d48d4618673b04fa85821c60b60fe7";

        // Optional template components, copied only when the template carries them. CombatSwingAnimator is the
        // combat lab's F7 component (plays the swing combat announces); harmless until it lands.
        private static readonly string[] ZombieOptionalCopyTypes = { "Zombera.Combat.CombatSwingAnimator" };

        private const string MaleRace = "HumanMale";
        private const string SkinPatchesOverlay = "Skin Patches";
        private const string SkinPatchesFaceOverlay = "Skin patches Face";
        private const string FaceOldOverlay = "M_Face_Old";
        private const string MaleHeadSlot = "M_Highpoly Head";

        private static readonly string[] _maleBodySlots = { "MaleTorso", "MaleLegs", "MaleHands", "MaleFeet" };
        private static readonly string[] _maleHeadSlots = { MaleHeadSlot };
        private static readonly string[] _maleHeadOverlays = { SkinPatchesFaceOverlay, FaceOldOverlay };

        // ------------------------------------------------------------------ seam 1: profile

        /// <summary>
        ///     Zombie only: replaces the civilian skin/hair/iris with the seeded zombie look BEFORE the
        ///     profile is applied, so every base skin overlay is tinted through UMA's normal colour path.
        /// </summary>
        static partial void ModifyProfile(CivilianBakeRequest request, CharacterAppearanceProfile profile)
        {
            if (!request.IsZombie || profile == null) return;

            var look = ZombieLook(request);
            profile.skinColor = UmaZombieLook.Skin(profile.skinColor, request.Seed, look, request.RaceName);
            profile.hairColor = UmaZombieLook.Hair(profile.hairColor, look);
            profile.eyeColor = UmaZombieLook.Iris(look);
        }

        // ------------------------------------------------------------------ seam 2: recipe

        /// <summary>
        ///     Zombie only: rewrites the shared colours that are not driven by the profile (garments,
        ///     lips, the unnamed eye base) and adds the male decay overlays. Runs immediately before
        ///     GenerateSingleUMA, which is what bakes all of this into the atlas for free.
        /// </summary>
        static partial void ModifyRecipe(
            CivilianBakeRequest request, DynamicCharacterAvatar avatar, UMAData umaData)
        {
            if (!request.IsZombie || umaData == null || umaData.umaRecipe == null) return;

            var look = ZombieLook(request);
            ApplyZombieSharedColors(request, umaData.umaRecipe.sharedColors, look);

            if (look.addDecayOverlaysMale && string.Equals(request.RaceName, MaleRace, StringComparison.OrdinalIgnoreCase))
                AddMaleDecayOverlays(umaData.umaRecipe);

            umaData.isTextureDirty = true;
        }

        private static void ApplyZombieSharedColors(
            CivilianBakeRequest request, OverlayColorData[] colors, UmaZombieLookParams look)
        {
            if (colors == null) return;

            var garmentIndex = 0;
            for (var i = 0; i < colors.Length; i++)
                ApplyZombieSharedColor(colors[i], i, request, look, ref garmentIndex);
        }

        private static void ApplyZombieSharedColor(
            OverlayColorData color, int index, CivilianBakeRequest request, UmaZombieLookParams look,
            ref int garmentIndex)
        {
            if (color == null || color.channelMask == null || color.channelMask.Length == 0) return;

            switch (ZombieColorRoles.Classify(color.name, index, request.RaceName))
            {
                case ZombieColorRole.Garment:
                    WriteFirstChannel(color, UmaZombieLook.Garment(color.channelMask[0], request.Seed, garmentIndex, look));
                    garmentIndex++;
                    break;
                case ZombieColorRole.Lips:
                    WriteFirstChannel(color, UmaZombieLook.Lips(look));
                    break;
                case ZombieColorRole.EyeBase:
                    WriteFirstChannel(color, UmaZombieLook.EyeBase(look));
                    break;
            }
        }

        // "Keeping alpha": the zombie look's constants are opaque, but the recipe's channel may not be.
        private static void WriteFirstChannel(OverlayColorData color, Color value)
        {
            var alpha = color.channelMask[0].a;
            color.channelMask[0] = new Color(value.r, value.g, value.b, alpha);
        }

        // ------------------------------------------------------------------ decay overlays

        private static void AddMaleDecayOverlays(UMAData.UMARecipe recipe)
        {
            if (recipe == null || recipe.slotDataList == null) return;

            // One log per missing overlay/slot PER BAKE, not one per slot it would have gone on.
            var logged = new HashSet<string>(StringComparer.Ordinal);
            AddOverlayToSlots(recipe, SkinPatchesOverlay, _maleBodySlots, logged);
            for (var i = 0; i < _maleHeadOverlays.Length; i++)
                AddOverlayToSlots(recipe, _maleHeadOverlays[i], _maleHeadSlots, logged);
        }

        private static void AddOverlayToSlots(
            UMAData.UMARecipe recipe, string overlayName, string[] slotNames, HashSet<string> logged)
        {
            var asset = TryFindOverlay(overlayName, logged);
            if (asset == null) return;

            for (var i = 0; i < slotNames.Length; i++)
            {
                var slot = FindSlot(recipe, slotNames[i]);
                if (slot == null)
                {
                    WarnOnce(logged, "slot:" + slotNames[i],
                        "[UmaCivilianBaker] zombie overlay '" + overlayName + "': slot '" + slotNames[i] +
                        "' is absent; skipped.");
                    continue;
                }

                try
                {
                    if (slot.GetOverlay(overlayName) != null) continue;
                    slot.AddOverlay(new OverlayData(asset));
                }
                catch (Exception exception)
                {
                    WarnOnce(logged, "add:" + overlayName,
                        "[UmaCivilianBaker] zombie overlay '" + overlayName + "' could not be added: " +
                        exception.Message);
                    return;
                }
            }
        }

        private static SlotData FindSlot(UMAData.UMARecipe recipe, string slotName)
        {
            var slots = recipe.slotDataList;
            for (var i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                if (slot != null && string.Equals(slot.slotName, slotName, StringComparison.Ordinal))
                    return slot;
            }

            return null;
        }

        private static OverlayDataAsset TryFindOverlay(string overlayName, HashSet<string> logged)
        {
            var indexer = UMAAssetIndexer.Instance;
            if (indexer == null)
            {
                WarnOnce(logged, "indexer",
                    "[UmaCivilianBaker] zombie overlay '" + overlayName +
                    "': UMAAssetIndexer.Instance is null; skipped.");
                return null;
            }

            OverlayDataAsset asset;
            try
            {
                asset = indexer.GetAsset<OverlayDataAsset>(overlayName);
            }
            catch (Exception exception)
            {
                WarnOnce(logged, "lookup:" + overlayName,
                    "[UmaCivilianBaker] zombie overlay '" + overlayName + "' lookup failed: " + exception.Message);
                return null;
            }

            if (asset != null) return asset;

            WarnOnce(logged, "overlay:" + overlayName,
                "[UmaCivilianBaker] zombie overlay '" + overlayName + "' is not in the UMA index; skipped.");
            return null;
        }

        private static void WarnOnce(HashSet<string> logged, string key, string message)
        {
            if (!logged.Add(key)) return;
            Debug.LogWarning(message);
        }

        // ------------------------------------------------------------------ seam 3: prefab

        /// <summary>
        ///     Stamps BakedBodyId on EVERY baked request (the death->turn path reads it), then, for a
        ///     zombie request only, copies the template zombie components onto the baked body.
        /// </summary>
        static partial void DecoratePrefab(CivilianBakeRequest request, GameObject root)
        {
            if (root == null) return;

            var bodyId = ZombieBodyId(request);
            var stamp = root.GetComponent<BakedBodyId>();
            if (stamp == null) stamp = root.AddComponent<BakedBodyId>();
            stamp.SetBodyId(bodyId);

            if (!request.IsZombie) return;

            var template = LoadAssetByGuid<GameObject>(ZombieTemplateGuid);
            var controller = LoadAssetByGuid<RuntimeAnimatorController>(ZombieControllerGuid);
            var assembled = UmaZombiePrefabAssembler.Assemble(
                root, template, controller, bodyId, ZombieOptionalCopyTypes, false, out var report);

            if (request.Tag is UmaZombieTag tag)
            {
                tag.ValidationReport = report;
                tag.Assembled = assembled;
            }

            if (!assembled)
                Debug.LogWarning("[UmaCivilianBaker] zombie assembly for " + bodyId + ": " + report);
        }

        private static string ZombieBodyId(CivilianBakeRequest request)
        {
            return request.RaceName + "_" + request.Seed.ToString(CultureInfo.InvariantCulture);
        }

        private static T LoadAssetByGuid<T>(string guid) where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(guid)) return null;

            var path = AssetDatabase.GUIDToAssetPath(guid);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<T>(path);
        }

        private static UmaZombieLookParams ZombieLook(CivilianBakeRequest request)
        {
            return request.Tag is UmaZombieTag tag && tag.Look != null ? tag.Look : new UmaZombieLookParams();
        }
    }
}
#endif
