// GodotZombieTurningModels.cs — G50 owned Modular-Rig (UMA port) district zombie archetype catalog.
// Pure data + resolver (zero Godot, zero GPU). Zombies are built strictly from the owned
// Base_Male/Base_Female rig + real ModularCharacters/Garments IDs — NEVER legacy Retopo/ FBXs.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Zombera.GodotSpike.ZombieTurning
{
    public enum RigGender { Male, Female, Mixed }

    // One owned Modular-Rig district zombie preset. GarmentSlots are substrings resolved
    // against real garment IDs on disk at build time; ResolvedGarments holds the matches.
    public sealed record DistrictZombieArchetype(
        string Name,
        RigGender Gender,
        string[] DistrictUses,
        string[] GarmentSlots,
        int Hp,
        float Speed,
        float ArmorMitigation,
        bool HeadshotBypassesArmor,
        string[] LootTags)
    {
        public string[] ResolvedGarments { get; init; } = Array.Empty<string>();
        public string Base => Gender == RigGender.Female
            ? GodotZombieTurningModels.BaseFemale
            : GodotZombieTurningModels.BaseMale;
    }

    // Appearance a reanimated corpse inherits verbatim from the deceased survivor.
    public readonly record struct ReanimationRecord(
        string UnitId, RigGender Gender, string Hair, string[] Garments, int PersonId);

    public static class GodotZombieTurningModels
    {
        public const string BaseMale = "Base_Male";
        public const string BaseFemale = "Base_Female";
        public const string RiseAudioKey = "Zombie.Rise";

        // District "use" tags that may spawn the rare security/police archetypes.
        private static readonly string[] CheckpointUses = { "police", "military", "checkpoint", "bank" };

        // 8 district presets. Civilians carry NO tactical/backpack slots by design.
        private static readonly (string name, RigGender g, string[] uses, string[] slots,
            int hp, float spd, float mit, bool bypass, string[] loot)[] Defs =
        {
            ("Civilian_Male", RigGender.Male, new[]{"residential","retail","park","office"},
                new[]{"Tee","Shirt","Jeans","Hoodie","Sneakers","Canvas_Shoes"}, 70, 1.30f, 0f, true, new[]{"wallet","phone"}),
            ("Civilian_Female", RigGender.Female, new[]{"residential","retail","park","office"},
                new[]{"Dress","Tee","Jeans","Hoodie","Canvas_Shoes","Thongs"}, 65, 1.35f, 0f, true, new[]{"wallet","phone"}),
            ("Industrial_Worker", RigGender.Male, new[]{"industrial","warehouse","factory"},
                new[]{"Coveralls","Workwear","Hi_Vis","Boots","Gloves"}, 90, 1.10f, 0.15f, true, new[]{"tools","keycard"}),
            ("Farm_Rural", RigGender.Mixed, new[]{"farm","rural","barn"},
                new[]{"Flannel","Denim","Cowboy_Boots","Overalls","Hat"}, 85, 1.15f, 0.05f, true, new[]{"seeds","rope"}),
            ("Clinic_Nurse", RigGender.Female, new[]{"medical","clinic","hospital"},
                new[]{"Scrubs","Coat","Clinic","Sneakers"}, 60, 1.20f, 0f, true, new[]{"meds","bandage"}),
            ("Clinic_Doctor", RigGender.Male, new[]{"medical","hospital"},
                new[]{"Coat","Scrubs","Shirt","Shoes"}, 65, 1.15f, 0f, true, new[]{"meds","syringe"}),
            ("Security_Guard", RigGender.Male, CheckpointUses,
                new[]{"Tactical","Vest","Boots","Cargo","Gloves"}, 120, 1.00f, 0.45f, true, new[]{"baton","keycard"}),
            ("Police_Military", RigGender.Mixed, CheckpointUses,
                new[]{"Tactical","Vest","Helmet","Boots","Gloves","Cargo"}, 140, 1.05f, 0.55f, true, new[]{"ammo","sidearm"}),
        };

        public static bool IsCheckpointUse(string buildingUse) =>
            !string.IsNullOrEmpty(buildingUse) &&
            CheckpointUses.Any(u => buildingUse.Contains(u, StringComparison.OrdinalIgnoreCase));

        // Build the 8 presets, resolving each garment slot substring against real on-disk IDs.
        public static DistrictZombieArchetype[] BuildDistrictPresets(IReadOnlyList<string> garmentIds)
        {
            var ids = garmentIds ?? Array.Empty<string>();
            return Defs.Select(d => new DistrictZombieArchetype(
                    d.name, d.g, d.uses, d.slots, d.hp, d.spd, d.mit, d.bypass, d.loot)
                { ResolvedGarments = ResolveGarments(d.g, d.slots, ids) })
                .ToArray();
        }

        private static string[] ResolveGarments(RigGender gender, string[] slots, IReadOnlyList<string> ids)
        {
            var picked = new List<string>();
            foreach (var slot in slots)
            {
                var match = ids.FirstOrDefault(id =>
                    GenderFits(gender, id) &&
                    id.Contains(slot, StringComparison.OrdinalIgnoreCase));
                if (match != null && !picked.Contains(match)) picked.Add(match);
            }
            return picked.ToArray();
        }

        // Garment IDs are suffixed _M / _F; Mixed accepts either.
        private static bool GenderFits(RigGender gender, string id) => gender switch
        {
            RigGender.Male => id.EndsWith("_M", StringComparison.OrdinalIgnoreCase),
            RigGender.Female => id.EndsWith("_F", StringComparison.OrdinalIgnoreCase),
            _ => true,
        };
    }
}
