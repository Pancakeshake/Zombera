// GodotCharacterCreatorBridge.cs — JSON-serializable CharacterAppearanceProfile and live
// G7 Character Creator -> playable UMA rig (GodotCharacterRigPool + GodotGarmentLibrary) bridge.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class CharacterAppearanceProfile
    {
        public string Name { get; set; } = "Alex Mercer";
        public string Gender { get; set; } = "Male";
        public string OutfitPreset { get; set; } = "Field Parka";
        public int JacketIdx { get; set; }
        public int PantsIdx { get; set; }
        public int SkinTintIdx { get; set; } = 1;
        public int HairTintIdx { get; set; }
        public string SkinTintHex { get; set; } = "#e0b594";
        public string HairTintHex { get; set; } = "#1f1a17";
        public string ClothingTintHex { get; set; } = "#3d4d40";
        public float[] BodyDna { get; set; } = { 0.50f, 0.52f, 0.54f, 0.50f, 0.50f, 0.50f, 0.48f, 0.50f, 0.55f };
    }

    public static class GodotCharacterCreatorBridge
    {
        private static readonly string[] OutfitPresets =
            { "Field Parka", "Tactical Vest", "Flannel Overcoat", "Biker Leather" };

        private static readonly string[] ClothingPaletteHex =
            { "#3d4d40", "#333842", "#752e2e", "#524233" };

        private static readonly string[] HairPaletteHex =
            { "#1f1a17", "#52331f", "#ad8f57", "#853824", "#8f949e" };

        private static readonly string[] SkinPaletteHex =
            { "#f0cfb6", "#e0b594", "#c6926c", "#9c6b49", "#694630" };

        public static CharacterAppearanceProfile FromDraft(GodotSurvivorDraft draft)
        {
            draft ??= new GodotSurvivorDraft();
            var jIdx = Math.Abs(draft.JacketIdx) % OutfitPresets.Length;
            var pIdx = Math.Abs(draft.PantsIdx) % 3;
            var sIdx = Math.Abs(draft.SkinTintIdx) % SkinPaletteHex.Length;
            var hIdx = Math.Abs(draft.HairTintIdx) % HairPaletteHex.Length;

            return new CharacterAppearanceProfile
            {
                Name = string.IsNullOrWhiteSpace(draft.Name) ? "Alex Mercer" : draft.Name.Trim(),
                Gender = draft.IsFemale ? "Female" : "Male",
                OutfitPreset = OutfitPresets[jIdx],
                JacketIdx = jIdx,
                PantsIdx = pIdx,
                SkinTintIdx = sIdx,
                HairTintIdx = hIdx,
                SkinTintHex = SkinPaletteHex[sIdx],
                HairTintHex = string.IsNullOrWhiteSpace(draft.HairColorHex) ? HairPaletteHex[hIdx] : draft.HairColorHex.Trim(),
                ClothingTintHex = string.IsNullOrWhiteSpace(draft.JacketColorHex) ? ClothingPaletteHex[jIdx] : draft.JacketColorHex.Trim(),
                BodyDna = draft.BodyDna != null ? (float[])draft.BodyDna.Clone() : new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f }
            };
        }

        public static GodotSurvivorDraft ToDraft(CharacterAppearanceProfile profile, GodotSurvivorDraft existing = null)
        {
            profile ??= new CharacterAppearanceProfile();
            var d = existing ?? new GodotSurvivorDraft();
            var jIdx = ResolveOutfitIndex(profile.OutfitPreset, profile.JacketIdx);

            d.Name = string.IsNullOrWhiteSpace(profile.Name) ? d.Name : profile.Name.Trim();
            d.IsFemale = string.Equals(profile.Gender, "Female", StringComparison.OrdinalIgnoreCase);
            d.PortraitFile = d.IsFemale ? "portrait_02.jpg" : "portrait_01.jpg";
            d.JacketIdx = jIdx;
            d.PantsIdx = Math.Clamp(profile.PantsIdx, 0, 2);
            d.SkinTintIdx = Math.Clamp(profile.SkinTintIdx, 0, SkinPaletteHex.Length - 1);
            d.HairTintIdx = Math.Clamp(profile.HairTintIdx, 0, HairPaletteHex.Length - 1);
            if (profile.BodyDna != null && profile.BodyDna.Length >= 3)
                d.BodyDna = (float[])profile.BodyDna.Clone();
            return d;
        }

        public static CharacterAppearanceProfile Normalize(CharacterAppearanceProfile profile)
        {
            profile ??= new CharacterAppearanceProfile();
            var jIdx = ResolveOutfitIndex(profile.OutfitPreset, profile.JacketIdx);
            var sIdx = ResolvePaletteIndex(SkinPaletteHex, profile.SkinTintHex, profile.SkinTintIdx);
            var hIdx = ResolvePaletteIndex(HairPaletteHex, profile.HairTintHex, profile.HairTintIdx);
            var isFemale = string.Equals(profile.Gender, "Female", StringComparison.OrdinalIgnoreCase);

            return new CharacterAppearanceProfile
            {
                Name = string.IsNullOrWhiteSpace(profile.Name) ? "Alex Mercer" : profile.Name.Trim(),
                Gender = isFemale ? "Female" : "Male",
                OutfitPreset = OutfitPresets[jIdx],
                JacketIdx = jIdx,
                PantsIdx = Math.Clamp(profile.PantsIdx, 0, 2),
                SkinTintIdx = sIdx,
                HairTintIdx = hIdx,
                SkinTintHex = NormalizeHex(profile.SkinTintHex, SkinPaletteHex[sIdx]),
                HairTintHex = NormalizeHex(profile.HairTintHex, HairPaletteHex[hIdx]),
                ClothingTintHex = NormalizeHex(profile.ClothingTintHex, ClothingPaletteHex[jIdx]),
                BodyDna = profile.BodyDna != null && profile.BodyDna.Length >= 3
                    ? (float[])profile.BodyDna.Clone()
                    : new[] { 0.50f, 0.52f, 0.54f, 0.50f, 0.50f, 0.50f, 0.48f, 0.50f, 0.55f }
            };
        }

        public static CharacterAppearanceProfile ApplyDraftToLiveRig(
            GodotSurvivorDraft draft,
            IGodotActorSystem actors,
            GodotNewWorldConfig worldConfig,
            GodotCrimsonUiController crimsonUi) =>
            ApplyToLiveRig(FromDraft(draft), actors, worldConfig, crimsonUi);

        public static CharacterAppearanceProfile ApplyToLiveRig(
            CharacterAppearanceProfile profile,
            IGodotActorSystem actors,
            GodotNewWorldConfig worldConfig,
            GodotCrimsonUiController crimsonUi)
        {
            var normalized = Normalize(profile);
            var existingDraft = worldConfig?.Household != null && worldConfig.Household.Count > 0
                ? worldConfig.Household[0]
                : new GodotSurvivorDraft();
            var draft = ToDraft(normalized, existingDraft);

            if (worldConfig != null)
            {
                if (worldConfig.Household.Count == 0) worldConfig.Household.Add(draft);
                else worldConfig.Household[0] = draft;
            }

            if (actors is GodotRealActorSystem realActors)
                realActors.ApplyAppearanceProfile(normalized, draft);

            crimsonUi?.UpdateLeadSurvivorProfile(draft);
            return normalized;
        }

        public static CharacterAppearanceProfile CaptureActiveProfile(
            IGodotActorSystem actors, GodotNewWorldConfig worldConfig)
        {
            if (actors is GodotRealActorSystem realActors && realActors.ActiveAppearanceProfile != null)
                return Normalize(realActors.ActiveAppearanceProfile);
            if (worldConfig?.Household != null && worldConfig.Household.Count > 0)
                return FromDraft(worldConfig.Household[0]);
            return new CharacterAppearanceProfile();
        }

        public static Color ParseHexOrDefault(string hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            try { return Color.FromHtml(hex.Trim()); }
            catch { return fallback; }
        }

        private static int ResolveOutfitIndex(string presetName, int fallbackIdx)
        {
            if (!string.IsNullOrWhiteSpace(presetName))
            {
                for (var i = 0; i < OutfitPresets.Length; i++)
                    if (OutfitPresets[i].Equals(presetName.Trim(), StringComparison.OrdinalIgnoreCase)
                        || OutfitPresets[i].Contains(presetName.Trim(), StringComparison.OrdinalIgnoreCase))
                        return i;
            }
            return Math.Abs(fallbackIdx) % OutfitPresets.Length;
        }

        private static int ResolvePaletteIndex(string[] palette, string hex, int fallbackIdx)
        {
            if (!string.IsNullOrWhiteSpace(hex))
            {
                var norm = NormalizeHex(hex, "");
                for (var i = 0; i < palette.Length; i++)
                    if (palette[i].Equals(norm, StringComparison.OrdinalIgnoreCase))
                        return i;
            }
            return Math.Clamp(fallbackIdx, 0, palette.Length - 1);
        }

        private static string NormalizeHex(string raw, string fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            var t = raw.Trim();
            if (!t.StartsWith("#", StringComparison.Ordinal)) t = "#" + t;
            return t.Length == 7 || t.Length == 9 ? t.ToLowerInvariant() : fallback;
        }
    }
}
