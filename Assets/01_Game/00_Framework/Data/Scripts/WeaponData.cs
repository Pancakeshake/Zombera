#region

using UnityEngine;
using Zombera.Combat;
using Zombera.Combat.Firearms;

#endregion

namespace Zombera.Data
{
    /// <summary>
    ///     Weapon tuning values consumed by WeaponSystem.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Data/Weapon Data", fileName = "WeaponData")]
    public sealed class WeaponData : ScriptableObject
    {
        public string weaponId;
        public string displayName;
        public WeaponCategory weaponCategory = WeaponCategory.Pistol;
        public float baseDamage = 10f;
        public float effectiveRange = 20f;
        public float fireRate = 3f;
        public int magazineSize = 10;

        [Header("Handling")] [Tooltip("World-space recoil impulse applied to the camera/character per shot.")]
        public float recoilForce = 0.3f;

        [Tooltip("Maximum bullet spread half-angle in degrees at effective range.")] [Range(0f, 45f)]
        public float spreadAngle = 2f;

        [Tooltip("Seconds from reload start to chamber-ready.")] [Min(0f)]
        public float reloadTimeSeconds = 1.5f;

        [Tooltip("Animator layer/parameter prefix used to select the matching weapon animation set.")]
        public string animationProfileId;

        [Header("Category Extensions")]
        [Tooltip("Optional bow tuning override used when this weapon category is Bow.")]
        public BowWeaponData bowWeaponData;

        [Tooltip("Optional melee tuning override used when this weapon category is Melee.")]
        public MeleeWeaponData meleeWeaponData;

        [Header("Firearm")]
        [Tooltip("Gun behaviour class (accuracy preset + ammo semantics). None keeps this asset a bow/melee weapon.")]
        public FirearmClass firearmClass = FirearmClass.None;

        [Tooltip("Trigger behaviour: Semi, Auto, Burst or Pump. Ignored when firearmClass is None.")]
        public FireMode fireMode = FireMode.Semi;

        [Tooltip("Cyclic rate in rounds per minute. 0 = derive the cadence from fireRate (legacy behaviour).")]
        [Min(0f)]
        public float roundsPerMinute;

        [Tooltip("Shots fired per trigger pull when fireMode is Burst. 1 = single shot.")]
        [Min(1)]
        public int burstCount = 1;

        [Tooltip("Projectiles per shot. 1 = single bullet; 8 = buckshot.")]
        [Min(1)]
        public int pelletCount = 1;

        [Tooltip("Cone half-angle added per shot in degrees. 0 = no bloom (legacy behaviour).")]
        [Min(0f)]
        public float bloomPerShotDegrees;

        [Tooltip("Cone half-angle bloom cannot exceed, in degrees. Only read when bloomPerShotDegrees > 0.")]
        [Min(0f)]
        public float bloomMaxDegrees;

        [Tooltip("Cone half-angle recovered per second, in degrees. Only read when bloomPerShotDegrees > 0.")]
        [Min(0f)]
        public float bloomRecoveryDegreesPerSecond;

        [Tooltip("Distance at which damage reaches the minimum multiplier. 0 = no falloff (legacy behaviour).")]
        [Min(0f)]
        public float falloffMaxRange;

        [Tooltip("Damage multiplier at falloffMaxRange. 1 = no damage loss with distance.")]
        [Range(0f, 1f)]
        public float falloffMinMultiplier = 1f;

        [Tooltip("Rounds carried in reserve at spawn, on top of the loaded magazine. 0 = legacy infinite reloads.")]
        [Min(0)]
        public int startingReserveRounds;

        [Tooltip("Ammo pool id shared between weapons (9mm, 762, 12g, ...). Empty = unpooled.")]
        public string ammoId = string.Empty;

        [Tooltip("Suppressed weapons do not publish a gunshot NoiseEvent at full radius.")]
        public bool suppressed;

        [Tooltip("Movement speed multiplier while aiming down sights. 1 = no slowdown.")]
        [Range(0.1f, 1f)]
        public float aimMoveSpeedMultiplier = 0.55f;

        [Header("Shell Casings")]
        [Tooltip("0 = this weapon ejects nothing (revolver, bow, RPG, melee). 1 = a case per consumed round.")]
        [Range(0, 1)]
        public int casingEjection;

        [Tooltip("Ejection port in the MUZZLE's frame, metres: x = behind the muzzle along the barrel, y = up, z = gun-right. Zero = the caliber default.")]
        public Vector3 casingPortLocal;

        [Tooltip("Eject direction in the MUZZLE's frame: x = back along the barrel, y = up, z = gun-right. Zero = the default (up and right).")]
        public Vector3 casingPortDirection;

        [Tooltip("Delay before the case leaves the port, seconds. A shotgun ships 0.10 s; the caliber adds its own.")]
        [Min(0f)]
        public float casingEjectDelaySeconds;

        [Header("Explosive (optional)")]
        [Tooltip("The hitscan impact detonates a radial blast instead of damaging only the hit victim. False = the ordinary rifle shot.")]
        public bool explosive;

        [Tooltip("Blast radius in metres, measured from the impact point. 0 = inert (no blast damage).")]
        [Min(0f)]
        public float blastRadius;

        [Tooltip("Damage multiplier at blastRadius, falling off linearly from 1 at the centre. 0.25 = quarter damage at the edge.")]
        [Range(0f, 1f)]
        public float blastMinDamageMultiplier = 0.25f;

        /// <summary>Gun class; None means this asset is not a firearm.</summary>
        public FirearmClass FirearmClass => firearmClass;

        /// <summary>Trigger behaviour. Named TriggerMode so the property does not shadow the enum type.</summary>
        public FireMode TriggerMode => fireMode;

        public float RoundsPerMinute => roundsPerMinute;
        public int BurstCount => burstCount;
        public int PelletCount => pelletCount;
        public float BloomPerShotDegrees => bloomPerShotDegrees;
        public float BloomMaxDegrees => bloomMaxDegrees;
        public float BloomRecoveryDegreesPerSecond => bloomRecoveryDegreesPerSecond;
        public float FalloffMaxRange => falloffMaxRange;
        public float FalloffMinMultiplier => falloffMinMultiplier;
        public int StartingReserveRounds => startingReserveRounds;
        public string AmmoId => ammoId;
        public bool Suppressed => suppressed;
        public float AimMoveSpeedMultiplier => aimMoveSpeedMultiplier;

        /// <summary>True when this weapon drops a case per consumed round.</summary>
        public bool EjectsCasings => casingEjection == 1;
        public Vector3 CasingPortLocal => casingPortLocal;
        public Vector3 CasingPortDirection => casingPortDirection;
        public float CasingEjectDelaySeconds => casingEjectDelaySeconds;

        /// <summary>True when the impact detonates a radial blast. False keeps the ordinary rifle shot.</summary>
        public bool Explosive => explosive;
        public float BlastRadius => blastRadius;
        public float BlastMinDamageMultiplier => blastMinDamageMultiplier;

        /// <summary>True when this asset describes a gun rather than a bow or melee weapon.</summary>
        public bool IsFirearm => firearmClass != FirearmClass.None;
    }
}
