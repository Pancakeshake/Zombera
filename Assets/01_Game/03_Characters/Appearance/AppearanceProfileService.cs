#region

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UMA;
using UMA.CharacterSystem;
using Zombera.Core;

#endregion

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Service for applying and capturing character appearance profiles via UMA.
    /// </summary>
    public static class AppearanceProfileService
    {
        private const string DefaultCatalogPath = "CharacterAppearanceCatalog";

        // Latches after the first "this avatar has no DNA" warning so a slider drag cannot spam the console with one
        // line per event. The condition is a hard failure, not a per-frame one, so once is enough to notice it.
        private static bool _warnedAboutEmptyDna;

        public static CharacterAppearanceProfile GenerateRandomProfile(string raceName = "HumanMale")
        {
            var catalog = Resources.Load<CharacterAppearanceCatalog>(DefaultCatalogPath);
            var profile = CharacterAppearanceProfile.CreateDefault();
            profile.raceName = raceName;

            // Randomize height (0.4 to 0.6 for "standard" variety)
            profile.bodyValues.Add(new CharacterDnaEntry("height", UnityEngine.Random.Range(0.4f, 0.6f)));

            profile.skinColor = CharacterCreatorUtility.PickRandomPresetSkinTone();
            profile.hairColor = CharacterCreatorUtility.EvaluateTone(
                UnityEngine.Random.Range(0.15f, 0.55f),
                CharacterCreatorStyle.HairToneDark,
                CharacterCreatorStyle.HairToneLight);
            profile.eyeColor = CharacterCreatorUtility.EvaluateTone(
                UnityEngine.Random.Range(0.30f, 0.70f),
                CharacterCreatorStyle.EyeToneDark,
                CharacterCreatorStyle.EyeToneLight);

            // Wardrobe randomization from catalog
            if (catalog != null)
            {
                // Hair
                var hairOptions = catalog.GetWardrobeOptions(raceName, "Hair");
                if (hairOptions.Count > 0)
                {
                    var randomHair = hairOptions[UnityEngine.Random.Range(0, hairOptions.Count)];
                    if (!string.IsNullOrEmpty(randomHair.recipeName))
                        profile.wardrobeSelection.SetRecipe("Hair", randomHair.recipeName);
                }

                // Beard (if male)
                if (raceName.Contains("Male"))
                {
                    var beardOptions = catalog.GetWardrobeOptions(raceName, "Beard");
                    if (beardOptions.Count > 0)
                    {
                        var randomBeard = beardOptions[UnityEngine.Random.Range(0, beardOptions.Count)];
                        if (!string.IsNullOrEmpty(randomBeard.recipeName))
                            profile.wardrobeSelection.SetRecipe("Beard", randomBeard.recipeName);
                    }
                }
            }

            profile.Sanitize();
            return profile;
        }

        public static AppearanceProfileOperationReport TryApplyProfile(
            GameObject avatarRoot,
            CharacterAppearanceProfile profile,
            bool rebuildCharacter = true,
            bool forceRebuildWhenUnchanged = false)
        {
            var report = new AppearanceProfileOperationReport();
            if (avatarRoot == null)
            {
                Debug.LogError("[AppearanceProfileService] Cannot apply profile: avatarRoot is null.");
                report.AddWarning("Preview avatar root is null; profile apply skipped.");
                return report;
            }

            var avatar = avatarRoot.GetComponentInChildren<DynamicCharacterAvatar>();
            if (avatar == null)
            {
                Debug.LogError($"[AppearanceProfileService] No DynamicCharacterAvatar found on {avatarRoot.name}. Cannot apply UMA profile.");
                report.AddError($"No DynamicCharacterAvatar found on {avatarRoot.name}. Cannot apply UMA profile.");
                return report;
            }

            var safeProfile = profile ?? CharacterAppearanceProfile.CreateDefault();
            safeProfile.Sanitize();

            bool changed = false;

            // WHAT KIND OF CHANGE THIS IS DECIDES HOW THE CHARACTER IS REBUILT, and that choice is the whole of
            // whether dragging a slider feels smooth:
            //
            //   structural - race, wardrobe, or the first build. The recipe has to be re-resolved out of the UMA
            //                library, so this is the only case that needs a full BuildCharacter().
            //   DNA        - a body slider. Dirty() only ORs an isShapeDirty flag, and the generator then refits the
            //                existing character in place. Because it is a flag, many slider events landing between two
            //                generator passes collapse into ONE refit - which is what keeps a drag cheap.
            //   colour     - skin / hair / eyes. Only the overlay texture is rebuilt; the mesh is left alone.
            bool structuralChange = false;
            bool dnaChanged = false;
            bool colorChanged = false;

            // 0. INITIALISE THE AVATAR BEFORE ANYTHING ELSE TOUCHES THE RECIPE.
            //
            // AN UNINITIALISED AVATAR HAS NO DNA TO WRITE TO, AND EVERY WRITE BELOW IS SILENTLY LOST.
            //
            // umaData is created by UMAAvatarBase.Initialize(), which UMA only reaches through InitializeAvatar() -
            // and that call sits behind a ONE-SHOT StartGuard inside InitialStartup(). An avatar whose Start() never
            // ran therefore has umaData == null, so GetDNA() comes back empty, every TryGetValue below misses, and the
            // apply reports "DNA '<name>' not found" for each control while changing nothing. That is the whole of
            // "the sliders do nothing until I toggle gender": the toggle is what finally built the character.
            //
            // THIS MUST HAPPEN BEFORE THE RACE IS SET. Initialize() is also what resolves avatar.context, and
            // ChangeRace() loads the race's base recipe - including instantiating its DNA bases. Loading that recipe
            // with a null context yields a DNA base WITH NO NAMES AND NO VALUES, which GetDNA() then reports as an
            // empty dictionary (measured: allDna == 1, definedDna == 1, db.Count == 0). The character builds and looks
            // correct, and no slider can move it - which is the state this code used to leave the preview in.
            //
            // Initialize() is public, idempotent, and is exactly how UMA's own Load() guards itself.
            if (avatar.umaData == null)
            {
                avatar.Initialize();
                structuralChange = true;
            }

            // THE UMA LIBRARY MUST BE BOUND BEFORE ChangeRace() RUNS.
            //
            // ChangeRace -> PerformRaceChange -> LoadFromRecipeString -> ImportSettings -> umaRecipe.AddDna(dna).
            // That DNA is unpacked by UMAPackedRecipeBase.UnPackDNA, which resolves every entry through
            // UMADna.GetType(packedDna.dnaType). With the library unbound the race's DNA cannot be resolved, so
            // GetAllDna() hands back a NULL entry and AddDna(null) throws NullReferenceException - which aborts the
            // ENTIRE race change and leaves the avatar with no DNA at all, after which every slider write is
            // discarded. Binding is cheap and idempotent, and it has to happen on this side of the race change.
            //
            // Guarded on the setup condition rather than run every call: binding on a DNA-only drag would put the
            // cost straight back into the path this file works to keep smooth.
            if (avatar.activeRace == null || avatar.umaData == null)
            {
                UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
                UmaAnimationControllerUtility.EnsureAnimationController(avatar);
            }

            // 1. Race
            if (avatar.activeRace == null || !string.Equals(avatar.activeRace.name, safeProfile.raceName, StringComparison.OrdinalIgnoreCase))
            {
                var indexer = UMAAssetIndexer.Instance;
                if (indexer != null && indexer.HasRace(safeProfile.raceName) == null)
                {
                    report.AddError($"Race '{safeProfile.raceName}' not found in UMA library index. Application aborted to prevent NRE.");
                    return report;
                }

                avatar.ChangeRace(safeProfile.raceName);
                changed = true;
                structuralChange = true;
            }

            // 2. DNA
            //
            // A SERIALIZED List<UMADnaBase> DEGRADES INTO A PLACEHOLDER. UMADnaBase is not abstract and its Count is a
            // virtual auto-property that always returns 0, so when a recipe's DNA is written by its declared type the
            // derived data is lost and what loads back is a bare UMADnaBase which reports Count 0. GetDNA() iterates
            // exactly Count entries, so it hands back an EMPTY dictionary: every write below misses, the apply
            // finishes in a fraction of a millisecond and no slider can move the character.
            //
            // Reload the DNA from the race's base recipe. UMARecipeBase.Load -> UnpackRecipeVersion2 CLEARS the
            // recipe's DNA and repopulates it from the recipe's packedDna, which is the one path that produces real,
            // named DNA. Repairing it also removes the crash: the next race change caches this DNA, and packing a real
            // type yields a dnaType that UMADna.GetType can resolve, instead of "UMADnaBase" which resolves to null
            // and ends in AddDna(null) throwing.
            if (!HasUsableDna(avatar) && TryReloadDnaFromRace(avatar))
            {
                report.AddWarning($"UMA DNA for race '{safeProfile.raceName}' was a placeholder; reloaded it from the race's base recipe.");
                changed = true;
                structuralChange = true;
            }

            var dna = avatar.GetDNA();
            if (dna == null || dna.Count == 0)
            {
                // Initialised but never built - bind the library and ask for the one real build that produces DNA.
                UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
                UmaAnimationControllerUtility.EnsureAnimationController(avatar);
                avatar.BuildCharacter();
                dna = avatar.GetDNA();
                structuralChange = true;
            }

            if (dna == null || dna.Count == 0)
            {
                report.AddWarning("The avatar has no DNA to write to; the character could not be built.");

                // SURFACE IT, ONCE. Not every caller logs the report, so this failure is otherwise completely silent:
                // the apply returns in well under a millisecond and nothing visibly happens.
                if (!_warnedAboutEmptyDna)
                {
                    _warnedAboutEmptyDna = true;
                    Debug.LogWarning(
                        $"[AppearanceProfileService] '{avatar.name}' has no UMA DNA to write to - body sliders cannot affect it.",
                        avatar);
                }
            }

            if (dna != null)
            {
                foreach (var entry in safeProfile.bodyValues)
                {
                    if (dna.TryGetValue(entry.dnaName, out var setter))
                    {
                        if (!Mathf.Approximately(setter.Value, entry.dnaValue))
                        {
                            setter.Set(entry.dnaValue);
                            changed = true;
                            dnaChanged = true;
                        }
                    }
                    else
                    {
                        report.AddWarning($"DNA '{entry.dnaName}' not found on race '{safeProfile.raceName}'.");
                    }
                }
            }

            // 3. Colors
            colorChanged |= ApplyUmaColor(avatar, "Skin", safeProfile.skinColor);
            colorChanged |= ApplyUmaColor(avatar, "Hair", safeProfile.hairColor);
            colorChanged |= ApplyUmaColor(avatar, "Eyes", safeProfile.eyeColor);
            changed |= colorChanged;

            // 4. Wardrobe
            // Instead of clearing all slots, we rely on SetSlot to replace existing ones.
            // If the profile specifies an empty recipe for a slot, we should ClearSlot.
            foreach (var entry in safeProfile.wardrobeSelection.entries)
            {
                if (!string.IsNullOrEmpty(entry.recipeName))
                {
                    avatar.SetSlot(entry.slotName, entry.recipeName);
                    changed = true;
                    structuralChange = true;
                }
                else
                {
                    avatar.ClearSlot(entry.slotName);
                    changed = true;
                    structuralChange = true;
                }
            }

            if ((changed || forceRebuildWhenUnchanged) && rebuildCharacter)
            {
                if (structuralChange || avatar.umaData == null || forceRebuildWhenUnchanged)
                {
                    // THE LIBRARY AND THE ANIMATOR ARE ONLY RE-ESTABLISHED FOR A STRUCTURAL CHANGE. Rebinding the UMA
                    // library resolves recipes and the animation controller is about the rig; neither is affected by a
                    // DNA value or a colour, and doing both per drag event is most of what made dragging feel heavy.
                    UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
                    UmaAnimationControllerUtility.EnsureAnimationController(avatar);
                    avatar.BuildCharacter();
                }
                else
                {
                    // DNA AND COLOUR ONLY - refit in place instead of rebuilding the character. This is the path a
                    // slider drag takes: no recipe re-resolution, no wardrobe reload, no library rebind, and the
                    // dirty flags coalesce so a burst of drag events costs one generator pass rather than one each.
                    avatar.ForceUpdate(dnaChanged, colorChanged, false);
                }
            }

            return report;
        }

        /// <summary>
        ///     True when the recipe holds at least one DNA entry that actually carries values.
        /// </summary>
        /// <remarks>
        ///     A bare <c>UMADnaBase</c> - what Unity's serializer leaves behind when a <c>List&lt;UMADnaBase&gt;</c> is
        ///     written by its declared type - reports <c>Count == 0</c>, and <c>GetDNA()</c> iterates exactly
        ///     <c>Count</c> entries. So a list full of placeholders is indistinguishable from no DNA at all.
        /// </remarks>
        private static bool HasUsableDna(DynamicCharacterAvatar avatar)
        {
            var data = avatar != null ? avatar.umaData : null;
            if (data == null || data.umaRecipe == null) return false;

            var dna = data.umaRecipe.GetDefinedDna();
            if (dna == null || dna.Length == 0) return false;

            for (var i = 0; i < dna.Length; i++)
            {
                if (dna[i] != null && dna[i].Count > 0) return true;
            }

            return false;
        }

        /// <summary>
        ///     Rebuilds the recipe's DNA by unpacking the race's base recipe over it.
        /// </summary>
        private static bool TryReloadDnaFromRace(DynamicCharacterAvatar avatar)
        {
            var data = avatar != null ? avatar.umaData : null;
            var race = avatar != null ? avatar.activeRace : null;
            if (data == null || data.umaRecipe == null || race == null || race.racedata == null) return false;

            var baseRecipe = race.racedata.baseRaceRecipe;
            if (baseRecipe == null) return false;

            baseRecipe.Load(data.umaRecipe, avatar.context);
            return HasUsableDna(avatar);
        }

        private static bool ApplyUmaColor(DynamicCharacterAvatar avatar, string name, Color color)
        {
            var existingColor = avatar.GetColor(name);
            if (existingColor != null && existingColor.color == color) return false;

            avatar.SetColor(name, color);
            return true;
        }

        public static AppearanceProfileOperationReport TryCaptureProfile(
            GameObject avatarRoot,
            out CharacterAppearanceProfile profile)
        {
            var report = new AppearanceProfileOperationReport();
            profile = CharacterAppearanceProfile.CreateDefault();

            if (avatarRoot == null)
            {
                report.AddWarning("Preview avatar root is null; using default appearance profile.");
                profile.Sanitize();
                return report;
            }

            var avatar = avatarRoot.GetComponentInChildren<DynamicCharacterAvatar>();
            if (avatar == null)
            {
                report.AddError($"No DynamicCharacterAvatar found on {avatarRoot.name}. Cannot capture UMA profile.");
                profile.Sanitize();
                return report;
            }

            // 1. Race
            profile.raceName = avatar.activeRace != null ? avatar.activeRace.name : string.Empty;

            // 2. DNA
            var dna = avatar.GetDNA();
            if (dna != null)
            {
                profile.bodyValues.Clear();
                foreach (var kvp in dna)
                    profile.bodyValues.Add(new CharacterDnaEntry(kvp.Key, kvp.Value.Value));
            }

            // 3. Colors
            profile.skinColor = GetUmaColor(avatar, "Skin", profile.skinColor);
            profile.hairColor = GetUmaColor(avatar, "Hair", profile.hairColor);
            profile.eyeColor = GetUmaColor(avatar, "Eyes", profile.eyeColor);

            // 4. Wardrobe
            profile.wardrobeSelection.entries.Clear();
            var wardrobe = avatar.WardrobeRecipes;
            foreach (var kvp in wardrobe)
                profile.wardrobeSelection.SetRecipe(kvp.Key, kvp.Value.name);

            profile.Sanitize();
            return report;
        }

        private static Color GetUmaColor(DynamicCharacterAvatar avatar, string name, Color fallback)
        {
            var umaColor = avatar.GetColor(name);
            return umaColor != null ? umaColor.color : fallback;
        }

        public static AppearanceProfileOperationReport ValidateRoundTrip(
            GameObject avatarRoot,
            CharacterAppearanceProfile sourceProfile,
            out CharacterAppearanceProfile capturedProfile)
        {
            var report = new AppearanceProfileOperationReport();
            capturedProfile = CharacterAppearanceProfile.CreateDefault();

            var applyReport = TryApplyProfile(avatarRoot, sourceProfile);
            report.Merge(applyReport);

            var captureReport = TryCaptureProfile(avatarRoot, out capturedProfile);
            report.Merge(captureReport);

            return report;
        }
    }

    /// <summary>
    ///     Collects warnings/errors for appearance apply/capture operations.
    /// </summary>
    [Serializable]
    public sealed class AppearanceProfileOperationReport
    {
        private readonly List<string> _errors = new();
        private readonly List<string> _warnings = new();

        public IReadOnlyList<string> Errors => _errors;
        public IReadOnlyList<string> Warnings => _warnings;

        public bool Success => _errors.Count == 0;
        public bool HasWarnings => _warnings.Count > 0;

        public void AddError(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            _errors.Add(message.Trim());
        }

        public void AddWarning(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            _warnings.Add(message.Trim());
        }

        public void Merge(AppearanceProfileOperationReport other)
        {
            if (other == null) return;

            foreach (var error in other._errors)
                _errors.Add(error);

            foreach (var warning in other._warnings)
                _warnings.Add(warning);
        }

        public string ToMultilineString()
        {
            var builder = new StringBuilder();

            if (_errors.Count > 0)
            {
                builder.AppendLine("Errors:");
                foreach (var error in _errors)
                    builder.AppendLine("- " + error);
            }

            if (_warnings.Count > 0)
            {
                if (builder.Length > 0) builder.AppendLine();

                builder.AppendLine("Warnings:");
                foreach (var warning in _warnings)
                    builder.AppendLine("- " + warning);
            }

            return builder.Length == 0 ? "No issues." : builder.ToString().TrimEnd();
        }
    }
}
