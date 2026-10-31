// Combat-side stubs: presentation registry, tuning config and the weapon/targeting seams.

using UnityEngine;
using Zombera.Characters;

namespace Zombera.Combat
{
    public enum DamageType
    {
        Generic = 0,
        Melee = 1,
        Ranged = 2,
        Explosion = 3,
        Fire = 4
    }

#if !FIXED_VARIANT
    public enum CombatAttackStyle
    {
        Unknown = 0,
        Jab = 1,
        Cross = 2,
        Hook = 3,
        Uppercut = 4,
        Knee = 5,
        LowKick = 6,
        Combo = 7,
        SwordSlash = 8,
        SwordLightB = 9,
        SwordLightC = 10,
        SwordLightD = 11,
        ZombieBite = 12,
        ZombieScratch = 13
    }

    public enum CombatReactionArea
    {
        Default = 0,
        Chest = 1,
        Head = 2,
        ShoulderLeft = 3,
        ShoulderRight = 4,
        Stomach = 5,
        Legs = 6
    }

    /// <summary>
    ///     Stub for the real registry. The real one calls GetInstanceID(), and nothing on the timing path
    ///     depends on a presentation selection, so every lookup misses.
    /// </summary>
    public static class CombatAttackPresentationRegistry
    {
        public static void RegisterSelection(int encounterId, Unit attacker, Unit defender,
            CombatAttackStyle attackStyle, CombatReactionArea preferredReactionArea, float ttlSeconds = 1f)
        {
        }

        public static bool TryConsumeSelection(int encounterId, Unit attacker, Unit defender,
            out CombatAttackStyle attackStyle, out CombatReactionArea preferredReactionArea)
        {
            attackStyle = CombatAttackStyle.Unknown;
            preferredReactionArea = CombatReactionArea.Chest;
            return false;
        }

        public static void RegisterIncomingReactionHint(Unit defender, CombatReactionArea area,
            float ttlSeconds = 0.5f)
        {
        }

        public static bool TryConsumeIncomingReactionHint(Unit defender, out CombatReactionArea area)
        {
            area = CombatReactionArea.Default;
            return false;
        }

        public static void ClearEncounter(int encounterId)
        {
        }
    }
#endif

    /// <summary>Stub for the Resources-loaded tuning asset: no asset exists offline, so defaults apply.</summary>
    public static class CombatTuningConfig
    {
        public static float EngageRangeOr(float fallback) => fallback;

        public static float DisengageRangeOr(float fallback) => fallback;

        public static float AttackScanRadiusOr(float fallback) => fallback;

        public static float FacingTurnSpeedOr(float fallback) => fallback;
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

    public sealed class WeaponData
    {
        public WeaponCategory weaponCategory;
        public float baseDamage = 10f;
    }

    public sealed class WeaponSystem : Component
    {
        public Unit OwnerUnit;
        public UnitStats OwnerStats;
        public WeaponData EquippedWeapon;
        public bool IsRangedWeaponEquipped;

        public bool TryAttackTarget(IDamageable target)
        {
            if (target == null || target.IsDead) return false;
            var damage = EquippedWeapon != null ? EquippedWeapon.baseDamage : 10f;
            target.TakeDamage(damage, gameObject);
            return true;
        }

        public void Reload() { }
    }

    public sealed class TargetingSystem : Component
    {
        public IDamageable ResolveHybridTarget(IDamageable marked,
            System.Collections.Generic.IReadOnlyList<IDamageable> visibleTargets, Vector3 origin)
        {
            if (marked != null) return marked;
            return visibleTargets != null && visibleTargets.Count > 0 ? visibleTargets[0] : null;
        }
    }
}
