#region

using UnityEngine;
using Zombera.Combat;
using Zombera.Combat.Melee;

#endregion

namespace Zombera.Data
{
    /// <summary>
    ///     Melee-specific tuning carried beside <see cref="BowWeaponData" /> on <see cref="WeaponData" />,
    ///     so guns carry no swing fields. The class row comes from the P0 <see cref="MeleeClassProfiles" />;
    ///     a non-zero field here overrides it.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Data/Melee Weapon Data", fileName = "MeleeWeaponData")]
    public sealed class MeleeWeaponData : ScriptableObject
    {
        [Header("Class")] public MeleeClass meleeClass = MeleeClass.Blade;

        [Tooltip("Two-handed weapons need both hands to equip; Strength is a speed penalty, not a lock.")]
        public bool twoHanded;

        [Tooltip("Soft Strength requirement; below it the swing is slower and less accurate (PLAN §4).")]
        [Min(1)] public int requiredStrength = 1;

        [Tooltip("Swing weight in kg (inventory carry weight stays on ItemDefinition.weight).")]
        [Min(0f)] public float weightKg = 1f;

        [Header("Reach & Styles")]
        [Tooltip("Melee reach in metres; 0 uses the class default.")]
        [Min(0f)] public float reachMeters;

        public CombatAttackStyle lightStyle = CombatAttackStyle.SwordSlash;
        public CombatAttackStyle heavyStyle = CombatAttackStyle.SwordHeavyA;

        [Header("Overrides (0 = class default)")]
        [Min(0f)] public float staminaLight;

        [Min(0f)] public float staminaHeavy;

        [Range(0f, 1f)] public float grazeDamageFraction;

        [Header("Takedown & Hold")]
        public TakedownKind takedown = TakedownKind.None;
        public MeleeHoldStyle holdStyle = MeleeHoldStyle.Melee1H;/// <summary>
        ///     The P0 class row with this weapon's overrides applied. No allocation and no other logic;
        ///     swing seconds stay the class defaults until a row-based override ships.
        /// </summary>
        public MeleeClassProfile ResolveProfile()
        {
            var classRow = MeleeClassProfiles.For(meleeClass);
            return new MeleeClassProfile(
                meleeClass,
                reachMeters > 0f ? reachMeters : classRow.ReachMeters,
                classRow.LightSwingSeconds,
                classRow.HeavySwingSeconds,
                staminaLight > 0f ? staminaLight : classRow.LightStaminaCost,
                staminaHeavy > 0f ? staminaHeavy : classRow.HeavyStaminaCost,
                classRow.HitChanceAtMeleeOne,
                classRow.HitChanceAtMeleeHundred,
                classRow.GrazeChanceAtMeleeOne,
                classRow.GrazeChanceAtMeleeHundred,
                grazeDamageFraction > 0f ? grazeDamageFraction : classRow.GrazeDamageFraction,
                classRow.LightDamage,
                classRow.HeavyDamage,
                classRow.LightKnockbackMeters,
                classRow.HeavyKnockbackMeters,
                classRow.BaseStaggerChance,
                classRow.StaggerDurationMultiplier,
                classRow.WearPerHit,
                classRow.WearPerBlock);
        }
    }
}
