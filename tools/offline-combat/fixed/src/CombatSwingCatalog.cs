using UnityEngine;

namespace Zombera.Combat
{
    /// <summary>Attacker class as far as swing timing is concerned.</summary>
    public enum CombatSwingAttackerKind
    {
        ZombieBite,
        ZombieScratch,
        SurvivorUnarmed,
        PlayerUnarmed,
        PlayerSword
    }

    /// <summary>
    ///     The one place that decides which clip a swing plays and how long it lasts. Every number is a measured
    ///     clip length in artifacts/offline-combat/animation-timing.md §1A/§1C; the hit fraction is a tunable
    ///     placeholder because no measured clip carries a contact-frame event. The weight tables are the shipped
    ///     serialized defaults (Zombie_Hazmat.prefab:636 altAttackChance; Player.prefab:1145-1202 unarmed pool);
    ///     moving them behind serialized fields is F7 work.
    /// </summary>
    public static class CombatSwingCatalog
    {
        /// <summary>animation-timing.md §1A — Zombie_Bite.anim, 1.50 s.</summary>
        public const float ZombieBiteSeconds = 1.50f;

        /// <summary>animation-timing.md §1A — Zombie_Scratch.anim, 1.80 s.</summary>
        public const float ZombieScratchSeconds = 1.80f;

        /// <summary>Zombie_Hazmat.prefab:636 — Scratch 80% / Bite 20%.</summary>
        public const float ZombieAltAttackChance = 0.80f;

        /// <summary>animation-timing.md §1C — Armature_Melee_Hook.anim, 0.467 s (the unarmed minimum).</summary>
        public const float UnarmedMinimumSeconds = 0.467f;

        /// <summary>animation-timing.md §1C — Sword_Light_A.anim, 0.367 s (the only reachable link at 1.65 s).</summary>
        public const float SwordLightASeconds = 0.367f;

        /// <summary>animation-timing.md §1C — Sword_Light_B.anim, 0.433 s.</summary>
        public const float SwordLightBSeconds = 0.433f;

        /// <summary>animation-timing.md §1C — Sword_Light_C.anim, 0.867 s.</summary>
        public const float SwordLightCSeconds = 0.867f;

        /// <summary>animation-timing.md §1C — Sword_Light_D.anim, 1.667 s.</summary>
        public const float SwordLightDSeconds = 1.667f;

        /// <summary>Player.prefab:1139 — the sword chain only advances inside this window.</summary>
        public const float SwordComboWindowSeconds = 0.65f;

        /// <summary>Tunable until contact frames are measured from the clips (F7).</summary>
        public const float DefaultHitFraction = 0.45f;

        /// <summary>Player.prefab:1145-1202 — unarmed pool weights, total 11.20.</summary>
        private static readonly CombatSwingWeight[] UnarmedWeights =
        {
            new(CombatAttackStyle.Jab, 3.00f),
            new(CombatAttackStyle.Cross, 2.25f),
            new(CombatAttackStyle.Hook, 1.75f),
            new(CombatAttackStyle.Uppercut, 1.35f),
            new(CombatAttackStyle.Knee, 1.10f),
            new(CombatAttackStyle.LowKick, 0.80f),
            new(CombatAttackStyle.Combo, 0.95f)
        };

        /// <summary>Sum of the serialized unarmed weights (3.00 + 2.25 + 1.75 + 1.35 + 1.10 + 0.80 + 0.95).</summary>
        public const float UnarmedWeightTotal = 11.20f;

        /// <summary>Zombie_Hazmat.prefab:636 — one seeded roll per windup, Scratch at 80%.</summary>
        public static CombatAttackStyle SelectZombieStyle(float roll01)
        {
            return roll01 < ZombieAltAttackChance
                ? CombatAttackStyle.ZombieScratch
                : CombatAttackStyle.ZombieBite;
        }

        /// <summary>Player.prefab:1145-1202 — weighted unarmed pool, one seeded roll per windup.</summary>
        public static CombatAttackStyle SelectUnarmedStyle(float roll01)
        {
            var target = Mathf.Clamp01(roll01) * UnarmedWeightTotal;
            var cumulative = 0f;
            for (var i = 0; i < UnarmedWeights.Length; i++)
            {
                cumulative += UnarmedWeights[i].Weight;
                if (target < cumulative) return UnarmedWeights[i].Style;
            }

            return CombatAttackStyle.Combo;
        }

        /// <summary>Link 0 at the shipped 1.65 s cadence; the listener advances only inside the 0.65 s window.</summary>
        public static CombatAttackStyle SwordStyleForLink(int linkIndex)
        {
            return linkIndex switch
            {
                1 => CombatAttackStyle.SwordLightB,
                2 => CombatAttackStyle.SwordLightC,
                3 => CombatAttackStyle.SwordLightD,
                _ => CombatAttackStyle.SwordSlash
            };
        }

        public static CombatSwingAttackerKind ZombieKindFor(CombatAttackStyle style)
        {
            return style == CombatAttackStyle.ZombieScratch
                ? CombatSwingAttackerKind.ZombieScratch
                : CombatSwingAttackerKind.ZombieBite;
        }

        public static CombatSwingProfile For(CombatSwingAttackerKind kind, CombatAttackStyle style)
        {
            return For(kind, style, DefaultHitFraction);
        }

        /// <summary>Same defaults, with the manager's serialized hit-fraction tunable applied.</summary>
        public static CombatSwingProfile For(CombatSwingAttackerKind kind, CombatAttackStyle style,
            float hitFraction)
        {
            return new CombatSwingProfile(SecondsFor(kind, style), hitFraction, style);
        }

        /// <summary>The measured clip length for this attacker kind and announced style.</summary>
        public static float SecondsFor(CombatSwingAttackerKind kind, CombatAttackStyle style)
        {
            return kind switch
            {
                CombatSwingAttackerKind.ZombieBite => ZombieBiteSeconds,
                CombatSwingAttackerKind.ZombieScratch => ZombieScratchSeconds,
                CombatSwingAttackerKind.PlayerSword => SwordSeconds(style),
                _ => UnarmedSeconds(style)
            };
        }

        /// <summary>Per-style lengths from the unarmed pool; Unknown falls back to its minimum (Hook).</summary>
        private static float UnarmedSeconds(CombatAttackStyle style)
        {
            return style switch
            {
                CombatAttackStyle.Jab => 0.867f,
                CombatAttackStyle.Cross => 1.000f,
                CombatAttackStyle.Hook => 0.467f,
                CombatAttackStyle.Uppercut => 1.067f,
                CombatAttackStyle.Knee => 0.867f,
                CombatAttackStyle.LowKick => 1.100f,
                CombatAttackStyle.Combo => 2.267f,
                _ => UnarmedMinimumSeconds
            };
        }

        private static float SwordSeconds(CombatAttackStyle style)
        {
            return style switch
            {
                CombatAttackStyle.SwordLightB => SwordLightBSeconds,
                CombatAttackStyle.SwordLightC => SwordLightCSeconds,
                CombatAttackStyle.SwordLightD => SwordLightDSeconds,
                _ => SwordLightASeconds
            };
        }
    }

    /// <summary>One entry of a serialized weighted attack pool.</summary>
    public readonly struct CombatSwingWeight
    {
        public readonly CombatAttackStyle Style;
        public readonly float Weight;

        public CombatSwingWeight(CombatAttackStyle style, float weight)
        {
            Style = style;
            Weight = weight;
        }
    }

    /// <summary>Pure timing pair: full swing length, the contact point, and the style the listener must play.</summary>
    public readonly struct CombatSwingProfile
    {
        public readonly float SwingSeconds;
        public readonly float HitFraction;
        public readonly CombatAttackStyle Style;

        public CombatSwingProfile(float swingSeconds, float hitFraction, CombatAttackStyle style)
        {
            SwingSeconds = swingSeconds < 0.01f ? 0.01f : swingSeconds;
            HitFraction = hitFraction < 0f ? 0f : hitFraction > 1f ? 1f : hitFraction;
            Style = style;
        }

        public float HitAtSeconds => SwingSeconds * HitFraction;
    }
}
