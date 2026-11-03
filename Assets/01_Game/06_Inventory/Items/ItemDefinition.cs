#region

using System;
using UnityEngine;
using UnityEngine.Serialization;
using Zombera.Characters;
using Zombera.Data;

#endregion

namespace Zombera.Inventory
{
    public enum ItemRarityTier
    {
        Common = 0,
        Uncommon = 1,
        Rare = 2,

        // ReSharper disable once UnusedMember.Global
        Epic = 3,
        Legendary = 4
    }

    public enum ItemType
    {
        Generic,
        Food,
        Vitamin,
        Medical,
        Weapon,
        Ammo,
        Material
    }

    /// <summary>
    ///     Specialized slots for weapon placement on the body.
    /// </summary>
    public enum WeaponSlot
    {
        Hand_R,
        Hand_L,
        Back,
        Hip_R,
        Hip_L,
        Chest
    }

    /// <summary>
    ///     Per-slot visual transformation for weapons.
    /// </summary>
    [Serializable]
    public struct WeaponVisualOffset
    {
        public WeaponSlot slot;
        public Vector3 position;
        public Vector3 rotation;
        public Vector3 scale;

        public static WeaponVisualOffset Default(WeaponSlot slot) => new()
        {
            slot = slot,
            position = Vector3.zero,
            rotation = Vector3.zero,
            scale = Vector3.one
        };
    }

    /// <summary>
    ///     Scriptable item definition used by inventory, loot, equipment, and save systems.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Inventory/Item Definition", fileName = "ItemDefinition")]
    public sealed class ItemDefinition : ScriptableObject
    {
        public string itemId;
        public string displayName;
        [TextArea(3, 10)] public string description;

        [Header("UI")] [Tooltip("Inventory icon shown in squad and HUD inventory views.")]
        public Sprite inventoryIcon;

        [Header("Visuals")] [Tooltip("Prefab attached to the unit socket when this item is equipped.")]
        public GameObject equippedVisualPrefab;

        [Tooltip("Local position offset applied to the equipped visual relative to the resolved socket.")]
        public Vector3 equippedVisualLocalPosition = Vector3.zero;

        [Tooltip("Local Euler rotation (degrees) applied to the equipped visual relative to the resolved socket.")]
        public Vector3 equippedVisualLocalEulerAngles = Vector3.zero;

        [Tooltip("Local scale multiplier applied to the equipped visual.")]
        public Vector3 equippedVisualLocalScale = Vector3.one;

        [Tooltip("Names of body parts (GameObjects) to hide when this item is equipped.")]
        public string[] hiddenBodyParts = Array.Empty<string>();

        [Tooltip("Prefab shown on ground/world pickups for this item.")]
        public GameObject worldPickupPrefab;

        [Header("Combat")] [Tooltip("Optional weapon data applied to WeaponSystem when equipped in a hand slot.")]
        public WeaponData equippedWeaponData;

        [Header("Armor")] [Tooltip("Optional armor data applied while this item is equipped.")]
        public ArmorData equippedArmorData;

        [Header("Equipment")] [Tooltip("When enabled, this item can only be equipped into the selected slot.")]
        public bool enforceSpecificEquipSlot;

        [Tooltip("Slot used when enforceSpecificEquipSlot is enabled.")]
        public EquipmentSlot forcedEquipSlot = EquipmentSlot.RightHand;

        [Header("Wardrobe")]
        [Tooltip("Optional wardrobe asset reference kept for migration compatibility.")]
        [FormerlySerializedAs("umaWardrobeRecipe")]
        public UnityEngine.Object appearanceWardrobeRecipe;

        [Tooltip("Optional wardrobe recipe name fallback used when no recipe asset reference is assigned.")]
        [FormerlySerializedAs("umaWardrobeRecipeName")]
        public string appearanceWardrobeRecipeName = string.Empty;

        [Tooltip("Optional wardrobe slot override. Leave empty to use the default mapping from EquipmentSlot.")]
        [FormerlySerializedAs("umaWardrobeSlotOverride")]
        public string appearanceWardrobeSlotOverride = string.Empty;

        [Header("Inventory")] public ItemType itemType;

        public float weight = 1f;
        public bool stackable = true;
        public int maxStack = 99;

        // ── Core item-model fields (PLAN §12.4) ─────────────────────────────────────────────
        // APPENDED, NOT RENAMED. The 54 existing assets keep every serialized name above; these
        // six fields simply default to "off" for content that predates the core item model.
        [Tooltip("Durability in uses. 0 = the item never wears out.")]
        [Min(0)]
        public int maxDurability;

        [Tooltip("Volume in litres, used by container volume capacity. 0 = weight-only item.")]
        [Min(0f)]
        public float volumeL;

        [Tooltip("Tool tier consumed by Terrain landscaping (0 = not a tool).")]
        [Min(0)]
        public int toolTier;

        [Tooltip("Extra carry capacity in kg granted while equipped (backpacks, capes).")]
        [Min(0f)]
        public float carryBonusKg;

        [Tooltip("Race-neutral wardrobe recipe base name, e.g. Camo_Boots for Camo_Boots_M_Recipe.")]
        public string recipeBaseName = string.Empty;

        [Tooltip("Which core equipment slot this item is allowed into. None falls back to the legacy forced slot.")]
        public EquipSlotHint equipSlotHint = EquipSlotHint.None;

        [Header("Consumable")] [Min(0f)] public float healAmount;

        public float mealQuality = 1f;

        /// <summary>Base value of an item nothing has priced yet; the content pipeline uses it for new items.</summary>
        public const int DefaultEconomyValue = 200;

        [Header("Economy & Classification")] [Tooltip("Base barter value in currency units.")] [Min(0)]
        public int economyValue = DefaultEconomyValue;

        public ItemRarityTier rarity = ItemRarityTier.Common;

        [Tooltip("Freeform tags used for crafting recipes, loot conditions, and UI filtering.")]
        public string[] tags = Array.Empty<string>();

        [Header("Equipment Stat Bonuses")]
        [Tooltip("Flat bonuses applied to UnitStats.GetSkillValue() while this item is equipped.")]
        public ItemStatBonus[] statBonuses;

        [Header("Weapon Placement")]
        [Tooltip("Per-slot visual offsets. Used by WeaponSystem to position the weapon in holsters or hands.")]
        public WeaponVisualOffset[] slotOffsets;

        [Tooltip("Where the weapon's muzzle sits, as a local offset from the weapon visual's own root. " +
                 "Rounds leave here, so this is what makes a long rifle shoot from its barrel instead of the hand. " +
                 "A child transform named 'Muzzle' on the visual prefab wins over this offset when present.")]
        public Vector3 muzzleLocalPosition = Vector3.zero;

        [Tooltip("Local Euler rotation (degrees) of the muzzle, applied on top of the visual's rotation.")]
        public Vector3 muzzleLocalEulerAngles = Vector3.zero;

        [Header("Multi-Piece Visuals")]
        [Tooltip("Extra meshes belonging to THIS item, each placed on its own body socket. A katana uses " +
                 "this for its saya: one item, the blade in the hand and the scabbard on the hip, exactly " +
                 "as the two objects sit together in Blender.")]
        public SheathVisualPiece[] additionalVisualPieces = Array.Empty<SheathVisualPiece>();

        [Header("Sheath / Holster")]
        [Tooltip("When set, this item is STOWED on this socket instead of held while out of combat. The " +
                 "blade moves here and hides inside its scabbard; multi-piece visuals stay on their own " +
                 "sockets either way, so the saya never moves.")]
        public WeaponSlot sheathedSlot = WeaponSlot.Hand_R;

        [Tooltip("Offset used when stowed on sheathedSlot, instead of this item's offset for that slot.")]
        public Vector3 sheathedLocalPosition = Vector3.zero;

        [Tooltip("Local Euler rotation (degrees) used when stowed on sheathedSlot.")]
        public Vector3 sheathedLocalEulerAngles = Vector3.zero;

        [Tooltip("When true this item can be stowed at all. Without it the weapon is always held.")]
        public bool canBeSheathed;

        [Tooltip("Idiomatic alias kept for readability at call sites that talk about scabbards. Unused " +
                 "by the visual system, which reads additionalVisualPieces.")]
        public bool isSheath;
        }

    /// <summary>
    ///     An extra mesh belonging to an item, placed on its own body socket.
    /// </summary>
    /// <remarks>
    ///     WHY ON THE ITEM RATHER THAN A SECOND ITEM. A katana and its saya are ONE thing the player owns and
    ///     equips: the scabbard has no gameplay identity of its own, and modelling it as a separate item made
    ///     it something to find, equip and lose. Authoring both meshes on the katana keeps them in step by
    ///     construction — and because each piece names its own socket, the blade can be in the hand while the
    ///     saya hangs on the hip.
    /// </remarks>
    [Serializable]
    public sealed class SheathVisualPiece
    {
        [Tooltip("Display name, used only for the instantiated object's name in the hierarchy.")]
        public string pieceName = "Piece";

        [Tooltip("Prefab for this piece.")]
        public GameObject prefab;

        [Tooltip("Body socket this piece attaches to. The saya uses Hip_L; the blade uses Hand_R.")]
        public WeaponSlot slot = WeaponSlot.Hip_L;

        public Vector3 localPosition = Vector3.zero;
        public Vector3 localEulerAngles = Vector3.zero;
        public Vector3 localScale = Vector3.one;
    }

    /// <summary>Flat stat bonus applied while an item is equipped.</summary>
    [Serializable]
    public struct ItemStatBonus
    {
        /// <summary>
        ///     Which stat this item boosts. Typed as the append-only <see cref="UnitStatKey" /> for the
        ///     same reason as <c>ArmorStatBonus.stat</c>: the value is persisted as an integer in item
        ///     assets and must not shift when a tier enum is re-cut.
        /// </summary>
        [FormerlySerializedAs("skill")]
        public UnitStatKey stat;

        public int flatBonus;
    }

    /// <summary>
    ///     Runtime stack record for list-based inventories.
    /// </summary>
    [Serializable]
    public struct ItemStack
    {
        public ItemDefinition item;
        public int quantity;

        public ItemStack(ItemDefinition itemDefinition, int stackQuantity)
        {
            item = itemDefinition;
            quantity = stackQuantity;
        }

        public float GetTotalWeight()
        {
            if (item == null) return 0f;

            return item.weight * quantity;
        }
    }
}