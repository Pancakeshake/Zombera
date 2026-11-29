#region

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Characters.Modular;

#endregion

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Synchronous service for applying and capturing character appearance profiles via
    ///     <see cref="ModularCharacterRig" /> while preserving the existing pure-JSON save and co-op schema.
    /// </summary>
    public static class AppearanceProfileService
    {
        private const string DefaultCatalogPath = "CharacterAppearanceCatalog";
        private static readonly List<ModularGarmentDefinition> SlotScratch = new(8);

        public static CharacterAppearanceProfile GenerateRandomProfile(string raceName = "HumanMale")
        {
            var gender = ModularRigRules.ResolveGender(raceName);
            var profile = CharacterAppearanceProfile.CreateDefault();
            profile.raceName = string.IsNullOrWhiteSpace(raceName)
                ? ModularRigRules.GetCanonicalRaceName(gender)
                : raceName;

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

            ApplyRandomHairAndBeard(profile, gender);

            profile.Sanitize();
            return profile;
        }

        public static AppearanceProfileOperationReport TryApplyProfile(
            GameObject avatarRoot,
            CharacterAppearanceProfile profile,
            bool rebuildCharacter = true,
            bool forceRebuildWhenUnchanged = false)
        {
            _ = rebuildCharacter;
            var report = new AppearanceProfileOperationReport();
            if (avatarRoot == null)
            {
                Debug.LogError("[AppearanceProfileService] Cannot apply profile: avatarRoot is null.");
                report.AddWarning("Preview avatar root is null; profile apply skipped.");
                return report;
            }

            var safeProfile = profile ?? CharacterAppearanceProfile.CreateDefault();
            safeProfile.Sanitize();

            var gender = ModularRigRules.ResolveGender(safeProfile.raceName);
            var modularCatalog = ModularCharacterCatalog.LoadDefault();
            var rig = ModularCharacterRig.EnsureRigForGender(avatarRoot, gender, modularCatalog);
            if (rig == null)
            {
                var msg = $"No ModularCharacterRig found or creatable on {avatarRoot.name}. Cannot apply appearance profile.";
                Debug.LogError("[AppearanceProfileService] " + msg);
                report.AddError(msg);
                return report;
            }

            rig.ApplyProfile(safeProfile, modularCatalog, clearExistingWardrobe: forceRebuildWhenUnchanged);
            return report;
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

            var rig = avatarRoot.GetComponentInChildren<ModularCharacterRig>(true);
            if (rig == null)
            {
                report.AddError($"No ModularCharacterRig found on {avatarRoot.name}. Cannot capture profile.");
                profile.Sanitize();
                return report;
            }

            profile = rig.CaptureProfile();
            return report;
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

        private static void ApplyRandomHairAndBeard(CharacterAppearanceProfile profile, ModularGender gender)
        {
            var modularCatalog = ModularCharacterCatalog.LoadDefault();
            if (modularCatalog != null)
            {
                modularCatalog.GetGarmentsForSlot(ModularWardrobeSlot.Hair, SlotScratch);
                if (SlotScratch.Count > 0)
                {
                    var picked = PickForGender(SlotScratch, gender);
                    if (picked != null)
                        profile.wardrobeSelection.SetRecipe("Hair", picked.GarmentId);
                }

                if (gender == ModularGender.Male)
                {
                    modularCatalog.GetGarmentsForSlot(ModularWardrobeSlot.Beard, SlotScratch);
                    if (SlotScratch.Count > 0)
                    {
                        var picked = PickForGender(SlotScratch, gender);
                        if (picked != null)
                            profile.wardrobeSelection.SetRecipe("Beard", picked.GarmentId);
                    }
                }

                return;
            }

            var legacyCatalog = Resources.Load<CharacterAppearanceCatalog>(DefaultCatalogPath);
            if (legacyCatalog == null) return;

            var hairOptions = legacyCatalog.GetWardrobeOptions(profile.raceName, "Hair");
            if (hairOptions.Count > 0)
            {
                var randomHair = hairOptions[UnityEngine.Random.Range(0, hairOptions.Count)];
                if (!string.IsNullOrEmpty(randomHair.recipeName))
                    profile.wardrobeSelection.SetRecipe("Hair", randomHair.recipeName);
            }

            if (gender == ModularGender.Male)
            {
                var beardOptions = legacyCatalog.GetWardrobeOptions(profile.raceName, "Beard");
                if (beardOptions.Count > 0)
                {
                    var randomBeard = beardOptions[UnityEngine.Random.Range(0, beardOptions.Count)];
                    if (!string.IsNullOrEmpty(randomBeard.recipeName))
                        profile.wardrobeSelection.SetRecipe("Beard", randomBeard.recipeName);
                }
            }
        }

        private static ModularGarmentDefinition PickForGender(
            List<ModularGarmentDefinition> options,
            ModularGender gender)
        {
            var start = UnityEngine.Random.Range(0, options.Count);
            for (var i = 0; i < options.Count; i++)
            {
                var candidate = options[(start + i) % options.Count];
                if (candidate != null && candidate.GetPrefab(gender) != null)
                    return candidate;
            }

            return null;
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
