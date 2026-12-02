// GodotZombieTurningModels.cs — G50/L13 owned Modular-Rig (UMA port) 8-district zombie
// wardrobe catalog + animated turning state models. Zombies are built strictly from the owned
// Base_Male/Base_Female rig + real ModularCharacters/Garments IDs — NEVER legacy Retopo/ FBXs.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Zombera.GodotSpike.ZombieTurning
{
    public enum RigGender : byte { Male, Female, Mixed }

    public enum ZombieDistrictKind : byte
    {
        Downtown = 0,
        Suburb = 1,
        Industrial = 2,
        Hospital = 3,
        Military = 4,
        Harbor = 5,
        Rural = 6,
        Highway = 7
    }

    public enum TurningPhase : byte { Dormant = 0, Twitching = 1, Rising = 2, Risen = 3 }

    public sealed record DistrictZombieArchetype(
        string Name,
        ZombieDistrictKind District,
        RigGender Gender,
        string[] DistrictUses,
        string[] GarmentSlots,
        int Hp,
        float Speed,
        float ArmorMitigation,
        bool HeadshotBypassesArmor,
        string[] LootTags,
        float OutfitR, float OutfitG, float OutfitB,
        float NecroticR, float NecroticG, float NecroticB,
        float BloodMin, float BloodMax,
        float WetnessBias)
    {
        public string[] ResolvedGarments { get; init; } = Array.Empty<string>();
        public ZombieArchetypeRole PrimaryRole { get; init; } = ZombieArchetypeRole.Civilian;
        public ZombiePostureTrait PostureTrait { get; init; } = ZombiePostureTrait.UprightShambler;
        public string Base => Gender == RigGender.Female
            ? GodotZombieTurningModels.BaseFemale
            : GodotZombieTurningModels.BaseMale;
    }

    public readonly record struct ResolvedZombieWardrobe(
        string ArchetypeName,
        ZombieDistrictKind District,
        string BaseRig,
        RigGender Gender,
        string[] Garments,
        float OutfitR, float OutfitG, float OutfitB,
        float NecroticR, float NecroticG, float NecroticB,
        float BloodAmount,
        float WetnessBias);

    // Appearance a reanimated corpse inherits verbatim from the deceased survivor.
    public readonly record struct ReanimationRecord(
        string UnitId, RigGender Gender, string Hair, string[] Garments, int PersonId);

    public readonly record struct TurningCorpseSnapshot(
        string UnitId, TurningPhase Phase, float TwitchAmplitude, float RiseProgress01,
        float InfectedProgress, bool GroanTriggered, string AudioKey, float BloodAmount = 0f);

    public static class GodotZombieTurningModels
    {
        public const string BaseMale = "Base_Male";
        public const string BaseFemale = "Base_Female";
        public const string BittenAudioKey = "Survivor.Bitten";
        public const string FeverishAudioKey = "Survivor.Feverish";
        public const string CollapseAudioKey = "Survivor.Collapse";
        public const string RiseAudioKey = "Zombie.Rise";

        private static readonly string[] CheckpointUses = { "police", "military", "checkpoint", "bunker", "armory" };
        private static readonly string[] CivilianForbidden = { "Backpack", "Tactical", "Swat", "Police", "Camo" };

        private sealed record PresetDef(
            string Name, ZombieDistrictKind District, RigGender Gender, string[] Uses, string[] Slots,
            int Hp, float Speed, float Mit, bool Bypass, string[] Loot,
            float OR, float OG, float OB, float NR, float NG, float NB,
            float BMin, float BMax, float Wet,
            ZombieArchetypeRole Role, ZombiePostureTrait Posture);

        // 8 explicit Modular-Rig district presets mapped to verified on-disk ModularCharacters/Garments IDs.
        private static readonly PresetDef[] Defs =
        {
            new("Downtown_Commuter", ZombieDistrictKind.Downtown, RigGender.Mixed,
                new[] { "downtown", "office", "retail", "bank", "commercial" },
                new[] { "Button_Up_Shirt", "High_Collared_Jacket", "Suit_Pants", "Black_Dress_Shoes", "Hair_Short" },
                72, 1.28f, 0f, true, new[] { "wallet", "keycard", "watch" },
                0.22f, 0.25f, 0.30f, 0.44f, 0.50f, 0.40f, 0.24f, 0.52f, 0.15f,
                ZombieArchetypeRole.Civilian, ZombiePostureTrait.UprightShambler),

            new("Suburb_Civilian", ZombieDistrictKind.Suburb, RigGender.Mixed,
                new[] { "suburb", "residential", "park", "house", "neighborhood" },
                new[] { "Long_shirt", "Plaid_Jacket", "Denim_Shorts", "Red_Joggers", "Black_Canvas_Shoes", "Hair_Long" },
                66, 1.34f, 0f, true, new[] { "wallet", "phone", "snack" },
                0.42f, 0.36f, 0.32f, 0.46f, 0.51f, 0.42f, 0.18f, 0.46f, 0.10f,
                ZombieArchetypeRole.Civilian, ZombiePostureTrait.UprightShambler),

            new("Industrial_Worker", ZombieDistrictKind.Industrial, RigGender.Male,
                new[] { "industrial", "warehouse", "factory", "construction", "depot" },
                new[] { "Hi_Vis_Jacket", "Hi_Vis_Pants", "Fire_Mans_Gloves", "Fire_Man_Helmet", "Camo_Boots" },
                95, 1.10f, 0.18f, true, new[] { "tools", "duct_tape", "keycard" },
                0.76f, 0.62f, 0.14f, 0.42f, 0.46f, 0.37f, 0.34f, 0.66f, 0.20f,
                ZombieArchetypeRole.Construction, ZombiePostureTrait.HeavyLumber),

            new("Hospital_Medical", ZombieDistrictKind.Hospital, RigGender.Female,
                new[] { "hospital", "clinic", "medical", "pharmacy", "triage" },
                new[] { "White_Shirt", "Suit_Pants", "Surgical_Gloves", "Black_Canvas_Shoes", "Hair_LongScrunchi" },
                62, 1.22f, 0f, true, new[] { "meds", "bandage", "syringe" },
                0.78f, 0.84f, 0.82f, 0.41f, 0.48f, 0.43f, 0.52f, 0.88f, 0.28f,
                ZombieArchetypeRole.Paramedic, ZombiePostureTrait.HunchedLunge),

            new("Military_Tactical", ZombieDistrictKind.Military, RigGender.Mixed,
                CheckpointUses,
                new[] { "Swat_Armour", "Camo_Pants", "Swat_Helmet", "Swat_Boots", "Black_Tactical_Gloves", "Police_Shirt" },
                145, 1.04f, 0.55f, true, new[] { "ammo", "sidearm", "armor_plate" },
                0.24f, 0.28f, 0.22f, 0.39f, 0.46f, 0.36f, 0.42f, 0.76f, 0.18f,
                ZombieArchetypeRole.Police, ZombiePostureTrait.UprightStalker),

            new("Harbor_Dockworker", ZombieDistrictKind.Harbor, RigGender.Male,
                new[] { "harbor", "port", "dock", "marina", "waterfront", "pier" },
                new[] { "High_Collared_Jacket", "Hi_Vis_Pants", "Rubber_Gloves", "Camo_Boots", "Beard_Full" },
                88, 1.12f, 0.10f, true, new[] { "rope", "flare", "wrench" },
                0.68f, 0.56f, 0.18f, 0.38f, 0.47f, 0.44f, 0.28f, 0.58f, 0.68f,
                ZombieArchetypeRole.Hazmat, ZombiePostureTrait.StiffShambler),

            new("Rural_Rancher", ZombieDistrictKind.Rural, RigGender.Mixed,
                new[] { "rural", "farm", "barn", "ranch", "homestead", "orchard" },
                new[] { "Plaid_Jacket", "Denim_Jacket", "Leather_Pants", "Brown_Cowboy_Boots", "Brown_Leather_Gloves", "Camo_Hat" },
                86, 1.16f, 0.06f, true, new[] { "seeds", "rope", "shells" },
                0.50f, 0.32f, 0.22f, 0.45f, 0.49f, 0.38f, 0.26f, 0.56f, 0.16f,
                ZombieArchetypeRole.Crawler, ZombiePostureTrait.ProneCrawler),

            new("Highway_Drifter", ZombieDistrictKind.Highway, RigGender.Mixed,
                new[] { "highway", "road", "gas", "motel", "diner", "truckstop", "interstate" },
                new[] { "Brown_Leather_Jacket", "Leather_Pants", "Brown_Cowboy_Boots", "Brown_Leather_Gloves", "Hair_BuzzCut" },
                82, 1.24f, 0.12f, true, new[] { "fuel_can", "knife", "canned_food" },
                0.30f, 0.22f, 0.18f, 0.44f, 0.46f, 0.39f, 0.36f, 0.72f, 0.22f,
                ZombieArchetypeRole.Runner, ZombiePostureTrait.ForwardSprint),
        };

        public static bool IsCheckpointUse(string buildingUse) =>
            !string.IsNullOrEmpty(buildingUse) &&
            CheckpointUses.Any(u => buildingUse.Contains(u, StringComparison.OrdinalIgnoreCase));

        public static bool IsCivilianDistrict(ZombieDistrictKind d) =>
            d == ZombieDistrictKind.Downtown || d == ZombieDistrictKind.Suburb;

        public static bool HasForbiddenCivilianGarment(IEnumerable<string> garments) =>
            garments.Any(g => CivilianForbidden.Any(f => g.Contains(f, StringComparison.OrdinalIgnoreCase)));

        public static DistrictZombieArchetype[] BuildDistrictPresets(IReadOnlyList<string> garmentIds)
        {
            var ids = garmentIds ?? Array.Empty<string>();
            return Defs.Select(d => new DistrictZombieArchetype(
                    d.Name, d.District, d.Gender, d.Uses, d.Slots, d.Hp, d.Speed, d.Mit, d.Bypass, d.Loot,
                    d.OR, d.OG, d.OB, d.NR, d.NG, d.NB, d.BMin, d.BMax, d.Wet)
                {
                    ResolvedGarments = ResolveGarments(d.Gender, d.Slots, ids),
                    PrimaryRole = d.Role,
                    PostureTrait = d.Posture
                })
                .ToArray();
        }

        public static ResolvedZombieWardrobe ResolveWardrobeForSeed(
            DistrictZombieArchetype arch, IReadOnlyList<string> allGarments, uint seed)
        {
            var gender = arch.Gender == RigGender.Mixed
                ? ((seed & 1u) == 0u ? RigGender.Male : RigGender.Female)
                : arch.Gender;
            var resolved = ResolveGarments(gender, arch.GarmentSlots, allGarments ?? Array.Empty<string>());
            if (resolved.Length == 0) resolved = arch.ResolvedGarments;

            var h1 = ((seed * 2654435761u) & 0xFFFFu) / 65535f;
            var h2 = (((seed ^ 0x9E3779B9u) * 2246822519u) & 0xFFFFu) / 65535f;
            var tintShift = (h1 - 0.5f) * 0.18f;
            var blood = arch.BloodMin + (arch.BloodMax - arch.BloodMin) * h2;
            return new ResolvedZombieWardrobe(
                arch.Name, arch.District, gender == RigGender.Female ? BaseFemale : BaseMale, gender, resolved,
                Math.Clamp(arch.OutfitR + tintShift, 0.05f, 0.96f),
                Math.Clamp(arch.OutfitG + tintShift * 0.8f, 0.05f, 0.96f),
                Math.Clamp(arch.OutfitB - tintShift * 0.6f, 0.05f, 0.96f),
                arch.NecroticR, arch.NecroticG, arch.NecroticB, blood, arch.WetnessBias);
        }

        internal static string[] ResolveGarments(RigGender gender, string[] slots, IReadOnlyList<string> ids)
        {
            var picked = new List<string>(slots.Length);
            foreach (var slot in slots)
            {
                var match = ids.FirstOrDefault(id =>
                    GenderFits(gender, id) &&
                    id.Contains(slot, StringComparison.OrdinalIgnoreCase));
                if (match != null && !picked.Contains(match)) picked.Add(match);
            }
            return picked.ToArray();
        }

        private static bool GenderFits(RigGender gender, string id) => gender switch
        {
            RigGender.Male => id.EndsWith("_M", StringComparison.OrdinalIgnoreCase),
            RigGender.Female => id.EndsWith("_F", StringComparison.OrdinalIgnoreCase),
            _ => true,
        };
    }
}
