using System;

namespace Zombera.Characters.Modular
{
    public enum ModularGender : byte
    {
        Male = 0,
        Female = 1
    }

    /// <summary>
    ///     Bitmask of anatomical regions hidden beneath worn garments by <c>Zombera/ModularCharacter</c>.
    ///     Bit <c>k</c> corresponds to 1-based zone index <c>k + 1</c> encoded in <c>BodyZoneMask_*.png</c>.
    /// </summary>
    [Flags]
    public enum BodyHideZone : uint
    {
        None = 0,
        Scalp = 1u << 0,
        Neck = 1u << 1,
        Chest = 1u << 2,
        Abdomen = 1u << 3,
        Back = 1u << 4,
        Pelvis = 1u << 5,
        UpperArmLeft = 1u << 6,
        UpperArmRight = 1u << 7,
        ForearmLeft = 1u << 8,
        ForearmRight = 1u << 9,
        HandLeft = 1u << 10,
        HandRight = 1u << 11,
        ThighLeft = 1u << 12,
        ThighRight = 1u << 13,
        CalfLeft = 1u << 14,
        CalfRight = 1u << 15,
        FootLeft = 1u << 16,
        FootRight = 1u << 17,

        UpperArms = UpperArmLeft | UpperArmRight,
        Forearms = ForearmLeft | ForearmRight,
        Hands = HandLeft | HandRight,
        Thighs = ThighLeft | ThighRight,
        Calves = CalfLeft | CalfRight,
        Feet = FootLeft | FootRight,
        Torso = Chest | Abdomen | Back,
        FullShirt = Torso | UpperArms,
        LongSleeveShirt = Torso | UpperArms | Forearms,
        FullPants = Pelvis | Thighs | Calves,
        Shorts = Pelvis | Thighs
    }

    /// <summary>
    ///     The five severable limb/head zones authored on the modular Male/Female base bodies.
    ///     Bit <c>k</c> corresponds to 1-based sever ID <c>k + 1</c> encoded in mesh <c>UV1.x</c>.
    /// </summary>
    [Flags]
    public enum DismemberZone : byte
    {
        None = 0,
        Head = 1 << 0,
        LeftArm = 1 << 1,
        RightArm = 1 << 2,
        LeftLeg = 1 << 3,
        RightLeg = 1 << 4,
        All = Head | LeftArm | RightArm | LeftLeg | RightLeg
    }

    public enum ModularWardrobeSlot : byte
    {
        Hair = 0,
        Beard = 1,
        Helmet = 2,
        Face = 3,
        Chest = 4,
        OuterChest = 5,
        Hands = 6,
        Legs = 7,
        Feet = 8,
        Back = 9,
        Waist = 10
    }

    /// <summary>
    ///     Pure conversion rules between legacy UMA appearance profile keys and modular rig values.
    /// </summary>
    public static class ModularRigRules
    {
        public const float MinHeightScale = 0.92f;
        public const float MaxHeightScale = 1.08f;

        public static readonly string[] CuratedMorphNames =
        {
            "upperMuscle",
            "lowerMuscle",
            "belly",
            "waist",
            "shoulderWidth",
            "hipWidth",
            "headSize",
            "jawSize",
            "noseSize",
            "cheekSize"
        };

        /// <summary>Maps any legacy UMA race name (e.g. "HumanFemaleDCS", "Human Male") to a gender.</summary>
        public static ModularGender ResolveGender(string raceName)
        {
            if (string.IsNullOrWhiteSpace(raceName)) return ModularGender.Male;
            return raceName.IndexOf("Female", StringComparison.OrdinalIgnoreCase) >= 0
                ? ModularGender.Female
                : ModularGender.Male;
        }

        /// <summary>Returns the canonical save-compatible race name for a modular gender.</summary>
        public static string GetCanonicalRaceName(ModularGender gender)
        {
            return gender == ModularGender.Female ? "HumanFemale" : "HumanMale";
        }

        /// <summary>
        ///     Strips legacy UMA suffixes (<c>_M_Recipe</c>, <c>_F_Recipe</c>, <c>_M</c>, <c>_F</c>)
        ///     to recover the canonical race-neutral garment ID.
        /// </summary>
        public static string NormalizeGarmentId(string rawId)
        {
            if (string.IsNullOrWhiteSpace(rawId)) return string.Empty;

            var s = rawId.Trim();
            s = TrimSuffix(s, "_M_Recipe");
            s = TrimSuffix(s, "_F_Recipe");
            s = TrimSuffix(s, "_Recipe");
            s = TrimSuffix(s, "_M");
            s = TrimSuffix(s, "_F");
            return s;
        }

        /// <summary>
        ///     Maps a <c>CharacterAppearanceProfile</c> normalized DNA value (<c>0..1</c>, neutral <c>0.5</c>)
        ///     to a Unity BlendShape weight (<c>0..100</c>). Values below 0.5 clamp to 0 on positive-only morphs.
        /// </summary>
        public static float Dna01ToBlendShapeWeight(float dna01)
        {
            var clamped = dna01 < 0f ? 0f : (dna01 > 1f ? 1f : dna01);
            if (clamped <= 0.5f) return 0f;
            return (clamped - 0.5f) * 200f;
        }

        /// <summary>Maps a Unity BlendShape weight (<c>0..100</c>) back to normalized DNA (<c>0.5..1.0</c>).</summary>
        public static float BlendShapeWeightToDna01(float weight0To100)
        {
            var clamped = weight0To100 < 0f ? 0f : (weight0To100 > 100f ? 100f : weight0To100);
            return 0.5f + clamped / 200f;
        }

        /// <summary>Maps normalized <c>height</c> DNA (<c>0..1</c>, neutral <c>0.5</c>) to uniform root scale.</summary>
        public static float HeightDna01ToScale(float dna01)
        {
            var clamped = dna01 < 0f ? 0f : (dna01 > 1f ? 1f : dna01);
            return MinHeightScale + (MaxHeightScale - MinHeightScale) * clamped;
        }

        /// <summary>Maps uniform root scale back to normalized <c>height</c> DNA (<c>0..1</c>).</summary>
        public static float HeightScaleToDna01(float scale)
        {
            var span = MaxHeightScale - MinHeightScale;
            if (span <= 0.0001f) return 0.5f;
            var t = (scale - MinHeightScale) / span;
            return t < 0f ? 0f : (t > 1f ? 1f : t);
        }

        /// <summary>Converts a <see cref="ModularWardrobeSlot"/> to its canonical profile slot name.</summary>
        public static string ToLegacySlotName(ModularWardrobeSlot slot)
        {
            return slot switch
            {
                ModularWardrobeSlot.Hair => "Hair",
                ModularWardrobeSlot.Beard => "Beard",
                ModularWardrobeSlot.Helmet => "Helmet",
                ModularWardrobeSlot.Face => "Face",
                ModularWardrobeSlot.Chest => "Chest",
                ModularWardrobeSlot.OuterChest => "OuterChest",
                ModularWardrobeSlot.Hands => "Hands",
                ModularWardrobeSlot.Legs => "Legs",
                ModularWardrobeSlot.Feet => "Feet",
                ModularWardrobeSlot.Back => "Cape",
                ModularWardrobeSlot.Waist => "Waist",
                _ => "Chest"
            };
        }

        /// <summary>Maps legacy UMA wardrobe slot names to <see cref="ModularWardrobeSlot"/>.</summary>
        public static bool TryParseWardrobeSlot(string slotName, out ModularWardrobeSlot slot)
        {
            slot = ModularWardrobeSlot.Chest;
            if (string.IsNullOrWhiteSpace(slotName)) return false;

            switch (slotName.Trim().ToLowerInvariant())
            {
                case "hair": slot = ModularWardrobeSlot.Hair; return true;
                case "beard": slot = ModularWardrobeSlot.Beard; return true;
                case "helmet":
                case "head": slot = ModularWardrobeSlot.Helmet; return true;
                case "face": slot = ModularWardrobeSlot.Face; return true;
                case "chest":
                case "torso":
                case "body": slot = ModularWardrobeSlot.Chest; return true;
                case "outerchest":
                case "jacket":
                case "coat": slot = ModularWardrobeSlot.OuterChest; return true;
                case "hands":
                case "gloves": slot = ModularWardrobeSlot.Hands; return true;
                case "legs":
                case "pants": slot = ModularWardrobeSlot.Legs; return true;
                case "feet":
                case "boots":
                case "shoes": slot = ModularWardrobeSlot.Feet; return true;
                case "cape":
                case "back":
                case "backpack":
                case "shoulders": slot = ModularWardrobeSlot.Back; return true;
                case "waist":
                case "belt": slot = ModularWardrobeSlot.Waist; return true;
                default: return false;
            }
        }

        /// <summary>Returns the bone name where a severed limb detaches and its gore stump mounts.</summary>
        public static string GetMountBoneName(DismemberZone zone)
        {
            return zone switch
            {
                DismemberZone.Head => "Neck",
                DismemberZone.LeftArm => "LeftShoulder",
                DismemberZone.RightArm => "RightShoulder",
                DismemberZone.LeftLeg => "Hips",
                DismemberZone.RightLeg => "Hips",
                _ => "Hips"
            };
        }

        private static string TrimSuffix(string value, string suffix)
        {
            if (value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && value.Length > suffix.Length)
                return value.Substring(0, value.Length - suffix.Length);
            return value;
        }
    }
}

