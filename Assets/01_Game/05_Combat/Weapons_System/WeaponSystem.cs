#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Data;
using Zombera.Inventory;
using Zombera.Systems;

#endregion

// ReSharper disable InvertIf

namespace Zombera.Combat
{
    /// <summary>
    ///     Handles weapon equip/use flow for firearms, bows, melee, and throwables.
    /// </summary>
    public sealed partial class WeaponSystem : MonoBehaviour
    {
        private static readonly string[] FallbackMuzzleSearchNames =
        {
            "Muzzle",
            "Socket_RightHand",
            "RightHand",
            "Hand_R",
            "mixamorig:RightHand"
        };

        private static readonly int HasWeaponAnimatorParameterHash = Animator.StringToHash("HasWeapon");
        private static readonly int EquipAnimatorParameterHash = Animator.StringToHash("Equip");

        [SerializeField] private WeaponData equippedWeapon;
        [SerializeField] private WeaponData secondaryWeapon;
        [SerializeField] private Transform muzzlePoint;
        [SerializeField] private Projectile projectilePrefab;

        /// <summary>
        ///     Equipment slots this system keeps a visible weapon on, in priority order.
        /// </summary>
        /// <remarks>
        ///     The ACTIVE weapon is always <see cref="EquipmentSlot.RightHand" /> - that is the hand
        ///     <c>EquipmentSystem</c> puts a weapon in, and the hand the muzzle and every firearm animation
        ///     assume. Everything after it is a HOLSTER: a weapon the character is carrying rather than using.
        ///     Order matters only because the hand is resolved first.
        /// </remarks>
        private static readonly EquipmentSlot[] WeaponVisualSlots =
        {
            EquipmentSlot.RightHand,
            EquipmentSlot.LeftHand,
            EquipmentSlot.Back,
            EquipmentSlot.Belt,
            EquipmentSlot.Chest,
            EquipmentSlot.LeftHip
        };

        private readonly Dictionary<WeaponSlot, GameObject> _visualInstances = new();

        /// <summary>
        ///     Lowest dictionary key used for an item's extra visual pieces.
        /// </summary>
        /// <remarks>
        ///     Kept well above the real <see cref="WeaponSlot" /> range so a piece key can never collide with a
        ///     genuine slot. <see cref="WeaponSlot" /> currently ends at 5 (Chest), and the enum is cast from an
        ///     int rather than validated, so a value in the thousands is unambiguous.
        /// </remarks>
        private const int MultiPieceSlotBase = 1000;

        /// <summary>Next free key for an extra visual piece.</summary>
        private int _nextPieceSlot = MultiPieceSlotBase;

        /// <summary>
        ///     The piece keys each equipment slot currently owns, so teardown can be scoped to one slot.
        /// </summary>
        private readonly Dictionary<EquipmentSlot, List<WeaponSlot>> _pieceKeysBySlot = new();

        private EquipmentSystem _equipmentSystem;
        private Transform _muzzlePoint;

        /// <summary>Name of the socket the most recent visual resolved to, for sheath/draw diagnostics.</summary>
        private string _lastResolvedHolsterSocketName = "none";

        /// <summary>
        ///     The item the currently equipped <see cref="WeaponData" /> came from, when it came from equipment.
        /// </summary>
        /// <remarks>
        ///     Kept because a <see cref="WeaponData" /> asset does not know its own item: the projectile prefab,
        ///     the visual prefab and the placement offsets all live on the <see cref="ItemDefinition" />. Without
        ///     this the system could resolve a weapon's numbers but nothing about its body.
        /// </remarks>
        private ItemDefinition _equippedItem;

        [Header("Close-Range Hit Validation")]
        [SerializeField]
        private bool requireFacingForCloseRangeHits = true;

        [SerializeField] [Range(0f, 180f)] private float closeRangeFacingAngleDegrees = 65f;
        [SerializeField] [Min(0.1f)] private float unarmedRange = 2.25f;
        [SerializeField] [Min(0.1f)] private float meleeRange = 1.5f;

        [Header("Knockback")]
        [SerializeField]
        [Min(0f)]
        private float knockbackForce = 6f;

        [Header("Bow")]
        [SerializeField] private BowWeaponData fallbackBowWeaponData;

        private UnitInventory _ownerInventory;
        private Material _runtimeBowProjectileMaterial;
        private BowSubsystem _bowSubsystem;

        public WeaponData EquippedWeapon => equippedWeapon;

        // ReSharper disable once UnusedMember.Global
        public int CurrentAmmo { get; private set; }

        // ReSharper disable once UnusedMember.Global
        public int MagazineSize => equippedWeapon != null ? equippedWeapon.magazineSize : 0;

        public bool NeedsReload => equippedWeapon != null && equippedWeapon.magazineSize > 0 && CurrentAmmo <= 0;

        // ReSharper disable once UnusedMember.Global
        public bool IsRangedWeaponEquipped => equippedWeapon != null && IsRangedCategory(equippedWeapon.weaponCategory);

        public bool IsBowEquipped => equippedWeapon != null && equippedWeapon.weaponCategory == WeaponCategory.Bow;
        public Unit OwnerUnit { get; private set; }
        public UnitStats OwnerStats { get; private set; }

        public void RestoreAmmo(int ammo)
        {
            CurrentAmmo = Mathf.Clamp(ammo, 0, MagazineSize);
            if (_firearm != null) _firearm.Magazine.Rounds = CurrentAmmo;
        }

        private BowWeaponData GetActiveBowWeaponData()
        {
            if (equippedWeapon != null && equippedWeapon.bowWeaponData != null)
                return equippedWeapon.bowWeaponData;

            return fallbackBowWeaponData;
        }

        private void Awake()
        {
            EnsureOwnerContextResolved();
            EnsureMuzzlePoint();
            ResolveProjectilePrefabFromEquippedWeapon();
            RebuildVisuals();
        }

        /// <summary>
        ///     Starts the sheath/draw state machine once the character exists.
        /// </summary>
        /// <remarks>
        ///     Deliberately not in <c>Awake</c>: the UMA animator and its avatar are built after the unit is
        ///     instantiated, so anything resolving a bone socket there would find none.
        /// </remarks>
        private void Start()
        {
            InitialiseSheathState();
        }

        private void Update()
        {
            TickSheathState();
        }

        private void OnDestroy()
        {
            ReleaseSheathState();
            ClearVisuals();
        }
    }

    public enum WeaponCategory
    {
        Pistol,
        Rifle,
        Shotgun,
        Melee,
        Throwable,
        Bow
    }
}
