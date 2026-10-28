#region

using System;
using System.Collections.Generic;
using UMA.CharacterSystem;
using UnityEngine;
using Zombera.AI;
using Zombera.Core;
using Zombera.UI.Menus.CharacterCreation;
using Zombera.World;

#endregion

namespace Zombera.Characters
{
    /// <summary>
    ///     Gives the freshly spawned player a random, valid outfit built from the shipped wardrobe pool.
    /// </summary>
    /// <remarks>
    ///     THE OUTFIT IS CHOSEN BEFORE THE AVATAR'S FIRST BUILD. The picked recipes are written to the
    ///     appearance profile that <c>SpawnPlayer</c> applies on the next frame (and, when the avatar's current
    ///     race already matches, to the avatar's wardrobe directly), so the normal appearance pass resolves the
    ///     race first, applies every garment, and builds the character once.
    ///
    ///     A SAVED APPEARANCE OR A CREATOR CHOICE WINS. Loading a save never randomises anything, and a garment
    ///     slot the profile already names is skipped, so a load keeps its outfit. Hair and beard are not garment
    ///     slots and are never touched.
    ///
    ///     The save already captures the whole appearance profile (including the wardrobe) on every save, so the
    ///     picked recipes need no separate persistence: a load restores them with the profile it wrote.
    /// </remarks>
    public sealed partial class PlayerSpawner
    {
        // World seed is not exposed by WorldManager; the brief allows a constant, mixed with the unit id so
        // two players in one session still differ.
        private const int PlayerOutfitSeedConstant = 0x5A4D;

        private const int MaxOutfitPicks = 6;

        private static readonly List<PlayerOutfitPoolEntry> OutfitPicks = new(MaxOutfitPicks);

        /// <summary>
        ///     Chooses the player's random outfit and returns the appearance JSON to apply on the next frame.
        ///     Called from the new-game appearance branch of <c>SpawnPlayer</c>; a load never reaches it.
        /// </summary>
        private string PreparePlayerOutfit(GameObject instance, GameObject avatarRoot)
        {
            var profileJson = CharacterSelectionState.SelectedAppearanceProfileJson;
            if (instance == null) return profileJson;
            if (IsLoadingSavedAppearance()) return profileJson;

            var avatar = avatarRoot != null
                ? avatarRoot.GetComponentInChildren<DynamicCharacterAvatar>(true)
                : instance.GetComponentInChildren<DynamicCharacterAvatar>(true);
            if (avatar == null) return profileJson;

            var pool = PlayerOutfitPool.LoadDefault();
            if (pool == null || pool.Entries.Count == 0) return profileJson;

            var profile = string.IsNullOrWhiteSpace(profileJson)
                ? null
                : CharacterAppearanceProfile.Deserialize(profileJson);

            var raceName = ResolveOutfitRace(profile, avatar);
            var occupiedSlots = CollectOccupiedSlots(profile);
            // World seed: a new world gets a new outfit; a saved game keeps its outfit through the saved profile.
            var seed = PlayerOutfitPicker.MixSeed(unchecked(PlayerOutfitSeedConstant ^ ProceduralWorldSession.WorldSeed), ResolveUnitId(instance));

            var count = PlayerOutfitPicker.Pick(pool.Entries, raceName, seed, OutfitPicks, occupiedSlots);
            if (count == 0) return profileJson;

            profile = EnsureProfile(profile, raceName);
            RecordPicksInProfile(profile, count);

            if (RaceMatchesAvatar(avatar, raceName))
                ApplyPicksToAvatar(avatar, count);

            return CharacterAppearanceProfile.Serialize(profile);
        }

        private bool IsLoadingSavedAppearance()
        {
            if (isLoadingSaveSession) return true;

            return GameManager.Instance != null && GameManager.Instance.IsLoadingSession;
        }

        private static string ResolveOutfitRace(CharacterAppearanceProfile profile, DynamicCharacterAvatar avatar)
        {
            if (profile != null && !string.IsNullOrWhiteSpace(profile.raceName)) return profile.raceName;
            if (avatar != null && avatar.activeRace != null && !string.IsNullOrWhiteSpace(avatar.activeRace.name))
                return avatar.activeRace.name;

            return "HumanMale";
        }

        private static HashSet<string> CollectOccupiedSlots(CharacterAppearanceProfile profile)
        {
            var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (profile == null || profile.wardrobeSelection == null) return occupied;

            var entries = profile.wardrobeSelection.entries;
            if (entries == null) return occupied;

            for (var i = 0; i < entries.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(entries[i].slotName)) continue;
                if (string.IsNullOrWhiteSpace(entries[i].recipeName)) continue;

                occupied.Add(entries[i].slotName);
            }

            return occupied;
        }

        private static string ResolveUnitId(GameObject instance)
        {
            var unit = instance.GetComponent<Unit>();
            return unit != null ? unit.UnitId : null;
        }

        private static CharacterAppearanceProfile EnsureProfile(CharacterAppearanceProfile profile, string raceName)
        {
            // Same fallback the appearance pass uses when no profile was authored: a random body for the race.
            return profile ?? AppearanceProfileService.GenerateRandomProfile(raceName);
        }

        private static void RecordPicksInProfile(CharacterAppearanceProfile profile, int count)
        {
            for (var i = 0; i < count; i++)
                profile.wardrobeSelection.SetRecipe(OutfitPicks[i].wardrobeSlot, OutfitPicks[i].recipeName);

            // Runtime only: the outfit belongs to this world, and the save captures it from the built avatar.
            CharacterSelectionState.SetAppearanceProfileJson(
                CharacterAppearanceProfile.Serialize(profile), false);
        }

        private static bool RaceMatchesAvatar(DynamicCharacterAvatar avatar, string raceName)
        {
            if (avatar == null || avatar.activeRace == null) return false;

            return string.Equals(avatar.activeRace.name, raceName, StringComparison.OrdinalIgnoreCase);
        }

        private static void ApplyPicksToAvatar(DynamicCharacterAvatar avatar, int count)
        {
            for (var i = 0; i < count; i++)
                avatar.SetSlot(OutfitPicks[i].wardrobeSlot, OutfitPicks[i].recipeName);
        }
    }
}
