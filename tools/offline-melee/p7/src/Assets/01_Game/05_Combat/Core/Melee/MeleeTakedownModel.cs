// Melee-side takedown mapping from PLAN.md §5. Success is an INPUT: Stealth's TakedownRules.Resolve rolls it.
using System;
using Zombera.Characters;

namespace Zombera.Combat.Melee
{
    /// <summary>PLAN.md §5 takedown kinds. Mapping target: Zombera.Perception.TakedownMode.</summary>
    public enum TakedownKind
    {
        None = 0,
        Assassinate = 1,
        Knockout = 2
    }

    /// <summary>Local target classification. Mapping target: Zombera.Perception.TakedownTargetType.</summary>
    public enum TakedownTargetType
    {
        Human = 0,
        Zombie = 1
    }

    /// <summary>Pure melee-side outcome of one takedown attempt; the success roll already happened in Stealth.</summary>
    public readonly struct MeleeTakedownResult
    {
        public readonly TakedownKind Kind;
        public readonly bool KnockedOut;
        public readonly bool DegradedToStagger;
        public readonly bool HeavyStagger;

        /// <summary>Damage multiplier over a normal hit: 1 on success, 2 on failure.</summary>
        public readonly float DamageMultiplier;

        public readonly float NoiseRadiusMeters;
        public readonly float PerformSeconds;

        /// <summary>KO duration in seconds; 0 when the target is not knocked out.</summary>
        public readonly float KnockoutSeconds;

        /// <summary>Assassination ignores damage reduction and applies target current health (PLAN §5.3).</summary>
        public readonly bool Lethal;

        public MeleeTakedownResult(
            TakedownKind kind,
            bool knockedOut,
            bool degradedToStagger,
            bool heavyStagger,
            float damageMultiplier,
            float noiseRadiusMeters,
            float performSeconds,
            float knockoutSeconds,
            bool lethal)
        {
            Kind = kind;
            KnockedOut = knockedOut;
            DegradedToStagger = degradedToStagger;
            HeavyStagger = heavyStagger;
            DamageMultiplier = damageMultiplier;
            NoiseRadiusMeters = noiseRadiusMeters;
            PerformSeconds = performSeconds;
            KnockoutSeconds = knockoutSeconds;
            Lethal = lethal;
        }
    }

    /// <summary>
    /// PLAN.md §5 melee ownership: weapon eligibility, KO duration, noise, perform time and the
    /// fail/degrade results. It NEVER rolls success: <see cref="Resolve"/> takes <c>success</c> as an
    /// input from Stealth's <c>TakedownRules.Resolve</c>, and no public method accepts an
    /// <c>IRandomSource</c>. Stealth's <c>Zombera.Perception</c> types are the mapping target, not a
    /// dependency of this tree.
    /// </summary>
    public static class MeleeTakedownModel
    {
        /// <summary>Approved rule 1: tap E on a KO'd or tied human loots it.</summary>
        public const bool CanLoot = true;

        /// <summary>Approved rule 1: hold E offers tie on a KO'd human; tied until freed.</summary>
        public const bool CanTie = true;

        /// <summary>Approved rule 4: hold E offers kill on a KO'd or tied human (ordinary murder).</summary>
        public const bool CanKill = true;

        public const float MinKnockoutSeconds = 60f;
        public const float KnockoutSecondsAtMaxStrength = 180f;

        /// <summary>PLAN §5.1: Blade -> Assassinate, Blunt -> Knockout, Unarmed -> Knockout (choke).</summary>
        public static TakedownKind For(MeleeClass meleeClass)
        {
            switch (meleeClass)
            {
                case MeleeClass.Blade:
                    return TakedownKind.Assassinate;
                case MeleeClass.Blunt:
                case MeleeClass.Unarmed:
                    return TakedownKind.Knockout;
                default:
                    return TakedownKind.None;
            }
        }

        /// <summary>KO duration 60 + 120*Eased(Strength) seconds: 60 / ~139 / 180 at Strength 1/50/100.</summary>
        public static float KnockoutDurationSeconds(float strengthLevel)
        {
            return MinKnockoutSeconds
                   + ((KnockoutSecondsAtMaxStrength - MinKnockoutSeconds) * SkillProgressionCurve.Eased(strengthLevel));
        }

        /// <summary>PLAN §5.3 base noise: blade/knife 2 m, blunt 4 m, choke 1 m; improvised has no takedown.</summary>
        public static float NoiseRadiusMeters(MeleeClass meleeClass)
        {
            switch (meleeClass)
            {
                case MeleeClass.Blade:
                    return 2f;
                case MeleeClass.Blunt:
                    return 4f;
                case MeleeClass.Unarmed:
                    return 1f;
                default:
                    return 0f;
            }
        }

        /// <summary>Choke takes 2.5 s; every other takedown takes 1.0 s (PLAN §5.3).</summary>
        public static float PerformSeconds(MeleeClass meleeClass)
        {
            return meleeClass == MeleeClass.Unarmed ? 2.5f : 1f;
        }

        /// <summary>A KO attempt on a zombie degrades to a guaranteed heavy stagger, never a KO (PLAN §5.3).</summary>
        public static bool DegradesToStagger(MeleeClass meleeClass, TakedownTargetType targetType)
        {
            return targetType == TakedownTargetType.Zombie && For(meleeClass) == TakedownKind.Knockout;
        }

        /// <summary>
        /// Resolve the melee half of a takedown. <paramref name="success"/> comes from Stealth.
        /// Failure = normal hit x2 plus a guaranteed heavy stagger; a zombie KO = no KO, heavy
        /// stagger; a successful assassination is lethal; a successful KO uses the Strength-scaled
        /// duration.
        /// </summary>
        public static MeleeTakedownResult Resolve(
            bool success,
            MeleeClass meleeClass,
            TakedownTargetType targetType,
            float strengthLevel)
        {
            var kind = For(meleeClass);
            if (kind == TakedownKind.None)
            {
                return new MeleeTakedownResult(kind, false, false, false, 0f, 0f, 0f, 0f, false);
            }

            var noise = NoiseRadiusMeters(meleeClass);
            var perform = PerformSeconds(meleeClass);

            if (!success)
            {
                return new MeleeTakedownResult(kind, false, false, true, 2f, noise, perform, 0f, false);
            }

            if (DegradesToStagger(meleeClass, targetType))
            {
                return new MeleeTakedownResult(kind, false, true, true, 1f, noise, perform, 0f, false);
            }

            if (kind == TakedownKind.Knockout)
            {
                return new MeleeTakedownResult(
                    kind,
                    true,
                    false,
                    false,
                    0f,
                    noise,
                    perform,
                    KnockoutDurationSeconds(strengthLevel),
                    false);
            }

            return new MeleeTakedownResult(kind, false, false, false, 1f, noise, perform, 0f, true);
        }
    }
}
