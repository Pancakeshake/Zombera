// GodotZombieArchetypeCatalog.cs — Lane L13 enriched 8-archetype zombie catalog
// (Police, Firefighter, Paramedic, Hazmat, Construction, Runner/Sprinter, Crawler, Civilian)
// with distinct speed, armor mitigation, HP, blood ranges, outfit/necrotic tints, posture traits,
// and verified on-disk ModularCharacters/Garments IDs (never legacy Retopo/ FBXs).

using System;
using System.Collections.Generic;
using System.Linq;

namespace Zombera.GodotSpike.ZombieTurning
{
    public enum ZombieArchetypeRole : byte
    {
        Police = 0,
        Firefighter = 1,
        Paramedic = 2,
        Hazmat = 3,
        Construction = 4,
        Runner = 5,
        Crawler = 6,
        Civilian = 7
    }

    public enum ZombiePostureTrait : byte
    {
        UprightShambler = 0,
        UprightStalker = 1,
        HeavyLumber = 2,
        HunchedLunge = 3,
        StiffShambler = 4,
        ForwardSprint = 5,
        ProneCrawler = 6
    }

    public readonly record struct ZombiePostureProfile(
        ZombiePostureTrait Trait,
        float TorsoPitchRad,
        float HeightScale,
        float StrideFreqHz,
        float ArmReachRad,
        bool IsProne);

    public sealed record ZombieArchetypePreset(
        ZombieArchetypeRole Role,
        string DisplayName,
        ZombieDistrictKind PrimaryDistrict,
        RigGender Gender,
        string[] DistrictUses,
        string[] GarmentSlots,
        int Hp,
        float Speed,
        float ArmorMitigation,
        bool HeadshotBypassesArmor,
        float BloodMin,
        float BloodMax,
        float InfectedBase,
        float OutfitR, float OutfitG, float OutfitB,
        float NecroticR, float NecroticG, float NecroticB,
        float WetnessBias,
        ZombiePostureProfile Posture,
        string[] LootTags)
    {
        public string[] ResolvedGarments { get; init; } = Array.Empty<string>();
        public string BaseRig => Gender == RigGender.Female
            ? GodotZombieTurningModels.BaseFemale
            : GodotZombieTurningModels.BaseMale;
    }

    public static class GodotZombieArchetypeCatalog
    {
        public const int ArchetypeCount = 8;

        public static ZombiePostureProfile ResolvePosture(ZombiePostureTrait trait) => trait switch
        {
            ZombiePostureTrait.UprightStalker => new(trait, 0.12f, 1.02f, 1.35f, 0.42f, false),
            ZombiePostureTrait.HeavyLumber => new(trait, 0.18f, 1.06f, 0.92f, 0.36f, false),
            ZombiePostureTrait.HunchedLunge => new(trait, 0.30f, 0.98f, 1.48f, 0.64f, false),
            ZombiePostureTrait.StiffShambler => new(trait, 0.08f, 1.04f, 0.86f, 0.28f, false),
            ZombiePostureTrait.ForwardSprint => new(trait, 0.40f, 0.96f, 2.65f, 0.78f, false),
            ZombiePostureTrait.ProneCrawler => new(trait, 1.44f, 0.34f, 1.15f, 0.95f, true),
            _ => new(ZombiePostureTrait.UprightShambler, 0.16f, 1.00f, 1.20f, 0.48f, false)
        };

        private static readonly ZombieArchetypePreset[] Templates =
        {
            new(ZombieArchetypeRole.Police, "Police", ZombieDistrictKind.Military, RigGender.Mixed,
                new[] { "police", "precinct", "checkpoint", "downtown", "station" },
                new[] { "Police_Shirt", "Police_Pants", "Police_Hat", "Swat_Boots", "Black_Tactical_Gloves" },
                Hp: 128, Speed: 1.16f, ArmorMitigation: 0.38f, HeadshotBypassesArmor: true,
                BloodMin: 0.38f, BloodMax: 0.74f, InfectedBase: 0.86f,
                OutfitR: 0.14f, OutfitG: 0.19f, OutfitB: 0.31f,
                NecroticR: 0.40f, NecroticG: 0.47f, NecroticB: 0.38f,
                WetnessBias: 0.18f, ResolvePosture(ZombiePostureTrait.UprightStalker),
                new[] { "sidearm", "ammo", "kevlar_scrap" }),

            new(ZombieArchetypeRole.Firefighter, "Firefighter", ZombieDistrictKind.Industrial, RigGender.Male,
                new[] { "firestation", "fire", "industrial", "downtown", "depot" },
                new[] { "Hi_Vis_Jacket", "Hi_Vis_Pants", "Fire_Man_Helmet", "Fire_Mans_Gloves", "Swat_Boots" },
                Hp: 142, Speed: 1.02f, ArmorMitigation: 0.44f, HeadshotBypassesArmor: true,
                BloodMin: 0.30f, BloodMax: 0.64f, InfectedBase: 0.84f,
                OutfitR: 0.62f, OutfitG: 0.44f, OutfitB: 0.14f,
                NecroticR: 0.42f, NecroticG: 0.45f, NecroticB: 0.36f,
                WetnessBias: 0.24f, ResolvePosture(ZombiePostureTrait.HeavyLumber),
                new[] { "fire_axe", "flashlight", "turnout_patch" }),

            new(ZombieArchetypeRole.Paramedic, "Paramedic", ZombieDistrictKind.Hospital, RigGender.Female,
                new[] { "hospital", "clinic", "medical", "triage", "ambulance", "pharmacy" },
                new[] { "White_Shirt", "Suit_Pants", "Surgical_Gloves", "Black_Canvas_Shoes", "Hair_LongScrunchi" },
                Hp: 70, Speed: 1.28f, ArmorMitigation: 0.06f, HeadshotBypassesArmor: true,
                BloodMin: 0.58f, BloodMax: 0.92f, InfectedBase: 0.92f,
                OutfitR: 0.74f, OutfitG: 0.84f, OutfitB: 0.82f,
                NecroticR: 0.39f, NecroticG: 0.48f, NecroticB: 0.43f,
                WetnessBias: 0.30f, ResolvePosture(ZombiePostureTrait.HunchedLunge),
                new[] { "medkit", "bandage", "epinephrine" }),

            new(ZombieArchetypeRole.Hazmat, "Hazmat", ZombieDistrictKind.Harbor, RigGender.Mixed,
                new[] { "hazmat", "quarantine", "checkpoint", "harbor", "lab", "military" },
                new[] { "Hi_Vis_Jacket", "Hi_Vis_Pants", "Rubber_Gloves", "Camo_Boots", "Swat_Helmet" },
                Hp: 108, Speed: 0.96f, ArmorMitigation: 0.26f, HeadshotBypassesArmor: true,
                BloodMin: 0.26f, BloodMax: 0.58f, InfectedBase: 0.88f,
                OutfitR: 0.80f, OutfitG: 0.72f, OutfitB: 0.16f,
                NecroticR: 0.37f, NecroticG: 0.47f, NecroticB: 0.40f,
                WetnessBias: 0.56f, ResolvePosture(ZombiePostureTrait.StiffShambler),
                new[] { "filter_mask", "antiseptic", "bio_sample" }),

            new(ZombieArchetypeRole.Construction, "Construction", ZombieDistrictKind.Industrial, RigGender.Male,
                new[] { "construction", "warehouse", "factory", "industrial", "highway", "road" },
                new[] { "Hi_Vis_Jacket", "Leather_Pants", "Fire_Man_Helmet", "Brown_Leather_Gloves", "Brown_Cowboy_Boots" },
                Hp: 102, Speed: 1.09f, ArmorMitigation: 0.20f, HeadshotBypassesArmor: true,
                BloodMin: 0.34f, BloodMax: 0.68f, InfectedBase: 0.85f,
                OutfitR: 0.78f, OutfitG: 0.42f, OutfitB: 0.12f,
                NecroticR: 0.44f, NecroticG: 0.47f, NecroticB: 0.37f,
                WetnessBias: 0.22f, ResolvePosture(ZombiePostureTrait.HeavyLumber),
                new[] { "crowbar", "nails", "duct_tape" }),

            new(ZombieArchetypeRole.Runner, "Runner/Sprinter", ZombieDistrictKind.Highway, RigGender.Mixed,
                new[] { "highway", "park", "downtown", "suburb", "street", "motel" },
                new[] { "Singlet_Shirt", "Red_Joggers", "Black_Canvas_Shoes", "Hair_BuzzCut" },
                Hp: 56, Speed: 2.18f, ArmorMitigation: 0.00f, HeadshotBypassesArmor: true,
                BloodMin: 0.46f, BloodMax: 0.84f, InfectedBase: 0.94f,
                OutfitR: 0.58f, OutfitG: 0.18f, OutfitB: 0.20f,
                NecroticR: 0.46f, NecroticG: 0.44f, NecroticB: 0.38f,
                WetnessBias: 0.20f, ResolvePosture(ZombiePostureTrait.ForwardSprint),
                new[] { "energy_bar", "watch", "bandana" }),

            new(ZombieArchetypeRole.Crawler, "Crawler", ZombieDistrictKind.Rural, RigGender.Mixed,
                new[] { "rural", "hospital", "downtown", "alley", "highway", "suburb" },
                new[] { "Long_shirt", "Leather_Pants", "Brown_Leather_Gloves", "Hair_Short" },
                Hp: 52, Speed: 0.62f, ArmorMitigation: 0.00f, HeadshotBypassesArmor: true,
                BloodMin: 0.68f, BloodMax: 0.96f, InfectedBase: 0.96f,
                OutfitR: 0.36f, OutfitG: 0.30f, OutfitB: 0.24f,
                NecroticR: 0.38f, NecroticG: 0.43f, NecroticB: 0.35f,
                WetnessBias: 0.42f, ResolvePosture(ZombiePostureTrait.ProneCrawler),
                new[] { "rags", "pocket_knife", "coins" }),

            new(ZombieArchetypeRole.Civilian, "Civilian", ZombieDistrictKind.Suburb, RigGender.Mixed,
                new[] { "suburb", "residential", "house", "office", "retail", "neighborhood" },
                new[] { "Long_shirt", "Plaid_Jacket", "Denim_Shorts", "Black_Canvas_Shoes", "Hair_Long" },
                Hp: 68, Speed: 1.32f, ArmorMitigation: 0.00f, HeadshotBypassesArmor: true,
                BloodMin: 0.18f, BloodMax: 0.48f, InfectedBase: 0.82f,
                OutfitR: 0.44f, OutfitG: 0.36f, OutfitB: 0.31f,
                NecroticR: 0.46f, NecroticG: 0.51f, NecroticB: 0.42f,
                WetnessBias: 0.12f, ResolvePosture(ZombiePostureTrait.UprightShambler),
                new[] { "wallet", "phone", "snack" })
        };

        public static ZombieArchetypePreset[] BuildArchetypeCatalog(IReadOnlyList<string> garmentIds)
        {
            var ids = garmentIds ?? Array.Empty<string>();
            return Templates.Select(t => t with
            {
                ResolvedGarments = GodotZombieTurningModels.ResolveGarments(t.Gender, t.GarmentSlots, ids)
            }).ToArray();
        }

        public static ResolvedZombieWardrobe ResolveWardrobeForRole(
            ZombieArchetypePreset preset, IReadOnlyList<string> allGarments, uint seed)
        {
            var gender = preset.Gender == RigGender.Mixed
                ? ((seed & 1u) == 0u ? RigGender.Male : RigGender.Female)
                : preset.Gender;
            var resolved = GodotZombieTurningModels.ResolveGarments(gender, preset.GarmentSlots, allGarments ?? Array.Empty<string>());
            if (resolved.Length == 0) resolved = preset.ResolvedGarments;

            var h1 = ((seed * 2654435761u) & 0xFFFFu) / 65535f;
            var h2 = (((seed ^ 0x9E3779B9u) * 2246822519u) & 0xFFFFu) / 65535f;
            var tintShift = (h1 - 0.5f) * 0.16f;
            var blood = preset.BloodMin + (preset.BloodMax - preset.BloodMin) * h2;
            return new ResolvedZombieWardrobe(
                preset.DisplayName, preset.PrimaryDistrict,
                gender == RigGender.Female ? GodotZombieTurningModels.BaseFemale : GodotZombieTurningModels.BaseMale,
                gender, resolved,
                Math.Clamp(preset.OutfitR + tintShift, 0.05f, 0.96f),
                Math.Clamp(preset.OutfitG + tintShift * 0.8f, 0.05f, 0.96f),
                Math.Clamp(preset.OutfitB - tintShift * 0.6f, 0.05f, 0.96f),
                preset.NecroticR, preset.NecroticG, preset.NecroticB, blood, preset.WetnessBias);
        }

        public static bool ValidateCatalogDistinctness(
            IReadOnlyList<ZombieArchetypePreset> catalog, IReadOnlyList<string> allGarments)
        {
            if (catalog == null || catalog.Count != ArchetypeCount) return false;
            var roles = new HashSet<ZombieArchetypeRole>();
            var speeds = new HashSet<int>();
            var hps = new HashSet<int>();
            var tints = new HashSet<string>(StringComparer.Ordinal);
            var garments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var postures = new HashSet<ZombiePostureTrait>();

            for (var i = 0; i < catalog.Count; i++)
            {
                var p = catalog[i];
                if (!IsPresetValid(p, allGarments)) return false;
                roles.Add(p.Role);
                speeds.Add((int)MathF.Round(p.Speed * 100f));
                hps.Add(p.Hp);
                tints.Add($"{(int)(p.OutfitR * 100)}:{(int)(p.OutfitG * 100)}:{(int)(p.OutfitB * 100)}");
                garments.Add(string.Join("|", p.ResolvedGarments));
                postures.Add(p.Posture.Trait);
            }

            var runner = catalog.FirstOrDefault(p => p.Role == ZombieArchetypeRole.Runner);
            var crawler = catalog.FirstOrDefault(p => p.Role == ZombieArchetypeRole.Crawler);
            var speedSpreadOk = runner != null && crawler != null && runner.Speed >= 2.0f && crawler.Speed <= 0.75f && crawler.Posture.IsProne;
            return roles.Count == ArchetypeCount && speeds.Count == ArchetypeCount && hps.Count == ArchetypeCount
                && tints.Count == ArchetypeCount && garments.Count == ArchetypeCount
                && postures.Count >= 6 && speedSpreadOk;
        }

        private static bool IsPresetValid(ZombieArchetypePreset p, IReadOnlyList<string> allGarments)
        {
            if (p.Hp <= 0 || p.Speed <= 0f || p.BloodMax <= p.BloodMin) return false;
            if (p.ResolvedGarments.Length < 4) return false;
            if (p.ResolvedGarments.Any(g => g.Contains("Retopo", StringComparison.OrdinalIgnoreCase))) return false;
            if (p.Role == ZombieArchetypeRole.Civilian && GodotZombieTurningModels.HasForbiddenCivilianGarment(p.ResolvedGarments))
                return false;
            var w = ResolveWardrobeForRole(p, allGarments, (uint)(301 + (int)p.Role));
            return w.Garments.Length >= 4 && w.BloodAmount >= p.BloodMin && w.BloodAmount <= p.BloodMax;
        }
    }
}
