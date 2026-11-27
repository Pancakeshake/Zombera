// UnityAssetCatalogModels.cs — Read-only DTO models parsed directly from Zombera's live Unity
// ScriptableObject YAML assets (ItemDefinition, WeaponData, MeleeWeaponData, ArmorData, CraftingRecipe)
// plus pure Core built-in catalogs (BuildCatalog, CropCatalog, RecipeCatalog, PowerCatalog, CrimeCatalog).

using System;
using System.Collections.Generic;
using Zombera.Crafting;
using Zombera.Economy;
using Zombera.Farming;
using Zombera.Inventory;
using Zombera.Needs;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class UnityLoadedCatalog
    {
        public string RepoRoot { get; init; } = "";
        public string LoadedUtc { get; init; } = "";
        public ItemCatalog ItemCatalog { get; init; }
        public ItemValueTable ValueTable { get; init; }
        public RecipeCatalog Recipes { get; init; }
        public CropCatalog Crops { get; init; }
        public FoodTable Foods { get; init; }
        public ButcheryTable Butchery { get; init; }
        public Dictionary<string, UnityItemAssetDto> ItemsById { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, UnityWeaponAssetDto> WeaponsById { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, UnityWeaponAssetDto> WeaponsByItemId { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, UnityArmorAssetDto> ArmorsById { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, UnityArmorAssetDto> ArmorsByItemId { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public UnityAssetCatalogSnapshot Snapshot { get; init; } = new();
    }
    public sealed class UnityItemAssetDto
    {
        public string ItemId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Description { get; set; } = "";
        public string Category { get; set; } = "Misc";
        public int RawItemType { get; set; }
        public float WeightKg { get; set; } = 0.5f;
        public float VolumeL { get; set; } = 0.5f;
        public bool Stackable { get; set; }
        public int MaxStack { get; set; } = 1;
        public int EconomyValue { get; set; }
        public string EquipSlot { get; set; } = "";
        public string WardrobeSlot { get; set; } = "";
        public string WeaponId { get; set; } = "";
        public string ArmorId { get; set; } = "";
        public List<string> Tags { get; set; } = new();
        public string AssetPath { get; set; } = "";
    }

    public sealed class UnityWeaponAssetDto
    {
        public string WeaponId { get; set; } = "";
        public string ItemId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public int WeaponCategory { get; set; }
        public string CategoryName { get; set; } = "Firearm";
        public bool IsMelee { get; set; }
        public bool IsBow { get; set; }
        public float BaseDamage { get; set; } = 15f;
        public float EffectiveRange { get; set; } = 25f;
        public float FireRate { get; set; } = 2f;
        public int MagazineSize { get; set; } = 15;
        public float RecoilForce { get; set; } = 0.5f;
        public float SpreadAngle { get; set; } = 1.8f;
        public float ReloadTimeSeconds { get; set; } = 1.8f;
        public string AnimationProfileId { get; set; } = "";
        public int FirearmClass { get; set; }
        public int FireMode { get; set; }
        public float RoundsPerMinute { get; set; }
        public int BurstCount { get; set; } = 1;
        public int PelletCount { get; set; } = 1;
        public float BloomPerShotDegrees { get; set; } = 0.8f;
        public float BloomMaxDegrees { get; set; } = 6f;
        public float BloomRecoveryDegreesPerSecond { get; set; } = 8f;
        public string AmmoItemId { get; set; } = "";
        public UnityMeleeWeaponAssetDto Melee { get; set; }
        public string AssetPath { get; set; } = "";
    }

    public sealed class UnityMeleeWeaponAssetDto
    {
        public int MeleeClass { get; set; }
        public bool TwoHanded { get; set; }
        public int RequiredStrength { get; set; } = 5;
        public float WeightKg { get; set; } = 1.5f;
        public float ReachMeters { get; set; } = 1.65f;
        public float StaminaLight { get; set; } = 8f;
        public float StaminaHeavy { get; set; } = 16f;
        public float GrazeDamageFraction { get; set; } = 0.35f;
        public bool Takedown { get; set; }
    }

    public sealed class UnityArmorAssetDto
    {
        public string ArmorId { get; set; } = "";
        public string ItemId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public int EquipSlot { get; set; }
        public float ArmorRating { get; set; }
        public string AssetPath { get; set; } = "";
    }

    public sealed class UnityRecipeAssetDto
    {
        public string RecipeId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Category { get; set; } = "";
        public string Station { get; set; } = "";
        public float CraftSeconds { get; set; } = 5f;
        public string Skill { get; set; } = "";
        public int SkillLevel { get; set; }
        public List<UnityRecipeItemQty> Ingredients { get; set; } = new();
        public List<UnityRecipeItemQty> Outputs { get; set; } = new();
        public string Source { get; set; } = "UnityCore";
    }

    public sealed class UnityRecipeItemQty
    {
        public string ItemId { get; set; } = "";
        public int Quantity { get; set; } = 1;
    }

    public sealed class UnityCatalogSummaryDto
    {
        public string LoadedUtc { get; set; } = "";
        public string RepoRoot { get; set; } = "";
        public int ItemCount { get; set; }
        public int WeaponCount { get; set; }
        public int MeleeWeaponCount { get; set; }
        public int ArmorCount { get; set; }
        public int RecipeCount { get; set; }
        public int BuildPieceCount { get; set; }
        public int CropCount { get; set; }
        public int CrimeCount { get; set; }
        public int FoodCount { get; set; }
        public int PowerSourceCount { get; set; }
        public int PowerLoadCount { get; set; }
        public int UnitStatCount { get; set; }
    }

    public sealed class UnityAssetCatalogSnapshot
    {
        public UnityCatalogSummaryDto Summary { get; set; } = new();
        public List<UnityItemAssetDto> Items { get; set; } = new();
        public List<UnityWeaponAssetDto> Weapons { get; set; } = new();
        public List<UnityArmorAssetDto> Armors { get; set; } = new();
        public List<UnityRecipeAssetDto> Recipes { get; set; } = new();
    }
}
