#region

using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Core;

#endregion

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     The Presets tab: saving the character as it stands and loading a saved one back.
    /// </summary>
    /// <remarks>
    ///     THIS REPLACED A RANDOMIZE BUTTON. Randomising is still available from the top bar, where it belongs - it acts
    ///     on the character rather than being a preset - and the tab it left behind is the one place a player expects
    ///     their own saved characters to live.
    ///     <para>
    ///         PROFILES ARE FILES, NOT PREFERENCES. See <see cref="CharacterAppearanceProfileStore" />: a saved character
    ///         should be a document the player can keep, read and copy, which a <c>PlayerPrefs</c> blob is not.
    ///     </para>
    /// </remarks>
    public sealed partial class CharacterCreatorCustomizationController
    {
        private Button _saveProfileButton;

        private RectTransform _profileListRoot;

        private readonly List<Button> _profileButtons = new();

        /// <summary>Builds the SAVE button and the list that shows what has been saved, then fills the list.</summary>
        private void EnsurePresetProfileUi()
        {
            if (_presetsTabRoot == null) return;

            _saveProfileButton = FindChildComponent<Button>(_presetsTabRoot, "SaveProfileButton");
            if (_saveProfileButton == null)
            {
                _saveProfileButton = CreateActionButton(_presetsTabRoot, "SaveProfileButton", "SAVE PROFILE",
                    SaveCurrentProfileAsPreset);
                _saveProfileButton.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
            }

            _profileListRoot = FindChildRectTransform(_presetsTabRoot, "ProfileList");
            if (_profileListRoot == null)
            {
                _profileListRoot = CreateRectTransform("ProfileList", _presetsTabRoot);

                var layout = _profileListRoot.gameObject.AddComponent<VerticalLayoutGroup>();
                layout.spacing = 4f;
                layout.childControlHeight = true;
                layout.childControlWidth = true;
                layout.childForceExpandHeight = false;
                layout.childForceExpandWidth = true;
            }

            RefreshProfileList();
        }

        /// <summary>Stores the character exactly as it stands under the next free default name.</summary>
        private void SaveCurrentProfileAsPreset()
        {
            var name = NextProfileName();
            if (!CharacterAppearanceProfileStore.Save(name, CaptureProfileJson()))
            {
                SetStatus("Could not save '" + name + "'.");
                return;
            }

            RefreshProfileList();
            SetStatus("Saved '" + name + "'.");
        }

        /// <summary>Rebuilds the list of saved profiles, one button each, newest name first free.</summary>
        private void RefreshProfileList()
        {
            if (_profileListRoot == null) return;

            for (var i = 0; i < _profileButtons.Count; i++)
            {
                if (_profileButtons[i] != null) DestroyObject(_profileButtons[i].gameObject);
            }

            _profileButtons.Clear();

            var saved = CharacterAppearanceProfileStore.LoadAll();
            for (var i = 0; i < saved.Count; i++)
            {
                // The closure captures the entry, not the loop variable: `i` would have moved on by the time the button
                // is pressed, and every row would load the last profile.
                var entry = saved[i];
                var button = CreateActionButton(_profileListRoot, "SavedProfile_" + i, entry.Name,
                    () => ApplySavedPreset(entry.Json));

                button.gameObject.AddComponent<LayoutElement>().preferredHeight = 30f;
                _profileButtons.Add(button);
            }

            SetStatus(saved.Count == 0
                ? "No saved profiles yet - SAVE PROFILE keeps the character as it is now."
                : saved.Count + " saved profile(s). Select one to load it.");
        }

        /// <summary>Replaces the current appearance with a profile read back from disk.</summary>
        private void ApplySavedPreset(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                SetStatus("That saved profile is empty.");
                return;
            }

            CharacterAppearanceProfile profile;
            try
            {
                profile = CharacterAppearanceProfile.Deserialize(json);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CharacterCreatorCustomizationController] Saved profile could not be read: "
                                 + e.Message, this);
                SetStatus("That saved profile could not be read.");
                return;
            }

            if (profile == null)
            {
                SetStatus("That saved profile could not be read.");
                return;
            }

            _currentProfile = profile;
            _currentProfile.Sanitize();

            RefreshRaceOptions();
            RefreshWardrobeOptions();
            ApplyCurrentProfileToPreview(true, true);
            SyncUiFromCurrentProfile();
            SetStatus("Loaded a saved profile.");
        }

        /// <summary>The first "Profile N" that is not already taken.</summary>
        private static string NextProfileName()
        {
            var existing = CharacterAppearanceProfileStore.LoadAll();

            for (var candidate = 1; candidate <= existing.Count + 1; candidate++)
            {
                var name = "Profile " + candidate;
                var taken = false;

                for (var i = 0; i < existing.Count; i++)
                {
                    if (string.Equals(existing[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        taken = true;
                        break;
                    }
                }

                if (!taken) return name;
            }

            return "Profile " + (existing.Count + 1);
        }

        /// <summary>
        ///     Destroys a UI object in either mode.
        /// </summary>
        /// <remarks>
        ///     THIS CONTROLLER RUNS IN EDIT MODE TOO, where <c>Destroy</c> is deferred and never runs outside play - so a
        ///     plain <c>Destroy</c> would leave the old rows behind and the list would grow a duplicate set on every
        ///     refresh.
        /// </remarks>
        private static void DestroyObject(GameObject target)
        {
            if (target == null) return;

            if (Application.isPlaying) UnityEngine.Object.Destroy(target);
            else UnityEngine.Object.DestroyImmediate(target);
        }
    }
}
