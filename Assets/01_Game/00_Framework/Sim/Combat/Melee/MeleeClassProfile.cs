// Per-class melee tuning from PLAN.md §1 (code defaults; MeleeWeaponData overrides per weapon later).
namespace Zombera.Combat.Melee
{
    /// <summary>
    /// One immutable melee-class row. Values are the PLAN.md §1 code defaults at Melee 1,
    /// Strength 1 and reference defender Agility 1. Returning a static field copies a struct,
    /// so <see cref="MeleeClassProfiles.For"/> allocates nothing per call.
    /// </summary>
    public readonly struct MeleeClassProfile
    {
        public readonly MeleeClass Class;
        public readonly float ReachMeters;
        public readonly float LightSwingSeconds;
        public readonly float HeavySwingSeconds;
        public readonly float LightStaminaCost;
        public readonly float HeavyStaminaCost;
        public readonly float HitChanceAtMeleeOne;
        public readonly float HitChanceAtMeleeHundred;
        public readonly float GrazeChanceAtMeleeOne;
        public readonly float GrazeChanceAtMeleeHundred;
        public readonly float GrazeDamageFraction;
        public readonly float LightDamage;
        public readonly float HeavyDamage;
        public readonly float LightKnockbackMeters;
        public readonly float HeavyKnockbackMeters;
        public readonly float BaseStaggerChance;
        public readonly float StaggerDurationMultiplier;

        /// <summary>
        ///     Item uses worn per landed hit. Data only: the Inventory chat's
        ///     <c>IItemDurability.ApplyWear(instance, uses)</c> consumes it; on Broken the item is kept
        ///     and the unit falls back to Unarmed. No wear code runs here (durability is deferred).
        /// </summary>
        public readonly float WearPerHit;

        /// <summary>Item uses worn per blocked hit; same consumer and deferral as <see cref="WearPerHit"/>.</summary>
        public readonly float WearPerBlock;

        public MeleeClassProfile(
            MeleeClass meleeClass,
            float reachMeters,
            float lightSwingSeconds,
            float heavySwingSeconds,
            float lightStaminaCost,
            float heavyStaminaCost,
            float hitChanceAtMeleeOne,
            float hitChanceAtMeleeHundred,
            float grazeChanceAtMeleeOne,
            float grazeChanceAtMeleeHundred,
            float grazeDamageFraction,
            float lightDamage,
            float heavyDamage,
            float lightKnockbackMeters,
            float heavyKnockbackMeters,
            float baseStaggerChance,
            float staggerDurationMultiplier,
            float wearPerHit,
            float wearPerBlock)
        {
            Class = meleeClass;
            ReachMeters = reachMeters;
            LightSwingSeconds = lightSwingSeconds;
            HeavySwingSeconds = heavySwingSeconds;
            LightStaminaCost = lightStaminaCost;
            HeavyStaminaCost = heavyStaminaCost;
            HitChanceAtMeleeOne = hitChanceAtMeleeOne;
            HitChanceAtMeleeHundred = hitChanceAtMeleeHundred;
            GrazeChanceAtMeleeOne = grazeChanceAtMeleeOne;
            GrazeChanceAtMeleeHundred = grazeChanceAtMeleeHundred;
            GrazeDamageFraction = grazeDamageFraction;
            LightDamage = lightDamage;
            HeavyDamage = heavyDamage;
            LightKnockbackMeters = lightKnockbackMeters;
            HeavyKnockbackMeters = heavyKnockbackMeters;
            BaseStaggerChance = baseStaggerChance;
            StaggerDurationMultiplier = staggerDurationMultiplier;
            
            WearPerHit = wearPerHit;
            WearPerBlock = wearPerBlock;
        }

        /// <summary>Hit-chance gain from Melee 1 to Melee 100 at s = a = 0 (PLAN §3 class delta).</summary>
        public float HitChancePerSkill => HitChanceAtMeleeHundred - HitChanceAtMeleeOne;

        /// <summary>Graze-chance gain from Melee 1 to Melee 100 at s = a = 0 (PLAN §3 class delta).</summary>
        public float GrazeChancePerSkill => GrazeChanceAtMeleeHundred - GrazeChanceAtMeleeOne;
    }

    /// <summary>PLAN.md §1 class matrix. Code defaults; weapon assets override per weapon in P1/P4.</summary>
    public static class MeleeClassProfiles
    {
        private static readonly MeleeClassProfile BladeRow = new MeleeClassProfile(
            meleeClass: MeleeClass.Blade,
            reachMeters: 1.70f,
            lightSwingSeconds: 0.367f,
            heavySwingSeconds: 0.733f,
            lightStaminaCost: 6f,
            heavyStaminaCost: 14f,
            hitChanceAtMeleeOne: 0.55f,
            hitChanceAtMeleeHundred: 0.88f,
            grazeChanceAtMeleeOne: 0.25f,
            grazeChanceAtMeleeHundred: 0.07f,
            grazeDamageFraction: 0.50f,
            lightDamage: 18f,
            heavyDamage: 27f,
            lightKnockbackMeters: 0.06f,
            heavyKnockbackMeters: 0.12f,
            baseStaggerChance: 0.05f,
            staggerDurationMultiplier: 1.0f,
            wearPerHit: 1f,
            wearPerBlock: 2f);

        private static readonly MeleeClassProfile BluntRow = new MeleeClassProfile(
            meleeClass: MeleeClass.Blunt,
            reachMeters: 1.60f,
            lightSwingSeconds: 0.733f,
            heavySwingSeconds: 2.333f,
            lightStaminaCost: 12f,
            heavyStaminaCost: 22f,
            hitChanceAtMeleeOne: 0.50f,
            hitChanceAtMeleeHundred: 0.85f,
            grazeChanceAtMeleeOne: 0.22f,
            grazeChanceAtMeleeHundred: 0.08f,
            grazeDamageFraction: 0.35f,
            lightDamage: 24f,
            heavyDamage: 36f,
            lightKnockbackMeters: 0.10f,
            heavyKnockbackMeters: 0.20f,
            baseStaggerChance: 0.15f,
            staggerDurationMultiplier: 1.4f,
            wearPerHit: 2f,
            wearPerBlock: 4f);

        private static readonly MeleeClassProfile ImprovisedRow = new MeleeClassProfile(
            meleeClass: MeleeClass.Improvised,
            reachMeters: 1.55f,
            lightSwingSeconds: 0.433f,
            heavySwingSeconds: 0.733f,
            lightStaminaCost: 4f,
            heavyStaminaCost: 9f,
            hitChanceAtMeleeOne: 0.48f,
            hitChanceAtMeleeHundred: 0.82f,
            grazeChanceAtMeleeOne: 0.20f,
            grazeChanceAtMeleeHundred: 0.08f,
            grazeDamageFraction: 0.30f,
            lightDamage: 14f,
            heavyDamage: 21f,
            lightKnockbackMeters: 0.05f,
            heavyKnockbackMeters: 0.10f,
            baseStaggerChance: 0.03f,
            staggerDurationMultiplier: 0.8f,
            wearPerHit: 1f,
            wearPerBlock: 1f);

        /// <summary>
        ///     R7 lance: a two-handed reach weapon whose real damage comes from the couched charge. On foot it
        ///     reuses the existing Sword_Light_B stab row and lands as a deliberately weak poke.
        /// </summary>
        private static readonly MeleeClassProfile _lanceRow = new MeleeClassProfile(
            meleeClass: MeleeClass.Lance,
            reachMeters: 2.20f,
            lightSwingSeconds: 0.433f,
            heavySwingSeconds: 0.733f,
            lightStaminaCost: 4f,
            heavyStaminaCost: 8f,
            hitChanceAtMeleeOne: 0.52f,
            hitChanceAtMeleeHundred: 0.86f,
            grazeChanceAtMeleeOne: 0.22f,
            grazeChanceAtMeleeHundred: 0.08f,
            grazeDamageFraction: 0.35f,
            lightDamage: 10f,
            heavyDamage: 15f,
            lightKnockbackMeters: 0.05f,
            heavyKnockbackMeters: 0.10f,
            baseStaggerChance: 0.04f,
            staggerDurationMultiplier: 0.9f,
            wearPerHit: 1f,
            wearPerBlock: 1f);

        private static readonly MeleeClassProfile UnarmedRow = new MeleeClassProfile(
            meleeClass: MeleeClass.Unarmed,
            reachMeters: 1.35f,
            // PLAN §1 lists a 0.467-1.100 s seven-row unarmed pool; the shortest is the code default.
            lightSwingSeconds: 0.467f,
            heavySwingSeconds: 2.267f,
            lightStaminaCost: 3f,
            heavyStaminaCost: 7f,
            hitChanceAtMeleeOne: 0.60f,
            hitChanceAtMeleeHundred: 0.90f,
            grazeChanceAtMeleeOne: 0.25f,
            grazeChanceAtMeleeHundred: 0.05f,
            grazeDamageFraction: 0.25f,
            lightDamage: 8f,
            heavyDamage: 12f,
            lightKnockbackMeters: 0.03f,
            heavyKnockbackMeters: 0.06f,
            baseStaggerChance: 0.02f,
            staggerDurationMultiplier: 0.9f,
            wearPerHit: 0f,
            wearPerBlock: 0f);

        /// <summary>PLAN.md §1 row for <paramref name="meleeClass"/>; no heap allocation.</summary>
        public static MeleeClassProfile For(MeleeClass meleeClass)
        {
            switch (meleeClass)
            {
                case MeleeClass.Blunt:
                    return BluntRow;
                case MeleeClass.Improvised:
                    return ImprovisedRow;
                case MeleeClass.Unarmed:
                    return UnarmedRow;
                case MeleeClass.Lance:
                    return _lanceRow;
                default:
                    return BladeRow;
            }
        }
    }
}
