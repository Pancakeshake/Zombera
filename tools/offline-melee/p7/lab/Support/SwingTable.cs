// Swing seconds per attacker kind and per announced style. One table, one source line per number, straight
// from artifacts/offline-combat/animation-timing.md (read-only research for Brief 02). The style rows are the
// measured clip lengths the manager must announce; the kind rows remain the fallback for a variant that
// announces nothing (Current).

using Zombera.Combat;

namespace Zombera.OfflineCombat
{
    public enum UnitKind
    {
        Zombie,
        Survivor,
        PlayerUnarmed,
        PlayerSword
    }

    /// <summary>Test-side copy of a serialized weighted pool entry (the product type is Fixed-only).</summary>
    public readonly struct SwingWeight
    {
        public readonly CombatAttackStyle Style;
        public readonly float Weight;

        public SwingWeight(CombatAttackStyle style, float weight)
        {
            Style = style;
            Weight = weight;
        }
    }

    public static class SwingTable
    {
        /// <summary>animation-timing.md:18 — Zombie_Bite.anim m_StopTime 1.50, speed 1.0.</summary>
        public const float ZombieBite = 1.50f;

        /// <summary>animation-timing.md:19 — Zombie_Scratch.anim m_StopTime 1.80, speed 1.0.</summary>
        public const float ZombieScratch = 1.80f;

        /// <summary>animation-timing.md:78 — Armature_Melee_Hook.anim 0.467, speed 1.0.</summary>
        public const float PlayerUnarmed = 0.467f;

        /// <summary>animation-timing.md:61 — Sword_Light_A.anim 0.367, speed 1.0.</summary>
        public const float PlayerSword = 0.367f;

        // The rest of the measured pools (animation-timing.md §1C).

        public const float Jab = 0.867f;
        public const float Cross = 1.000f;
        public const float Hook = PlayerUnarmed;
        public const float Uppercut = 1.067f;
        public const float Knee = 0.867f;
        public const float LowKick = 1.100f;
        public const float Combo = 2.267f;
        public const float SwordLightB = 0.433f;
        public const float SwordLightC = 0.867f;
        public const float SwordLightD = 1.667f;

        /// <summary>Legacy kind-level minimum: the shorter zombie clip.</summary>
        public const float Zombie = ZombieBite;

        /// <summary>
        ///     animation-timing.md §1B — survivors fall back to Player_Default, whose unarmed pool includes
        ///     Armature_Melee_Hook.anim at 0.467 s. Nothing plays it today; that is the separate Wiring check.
        /// </summary>
        public const float Survivor = PlayerUnarmed;

        private static readonly SwingWeight[] ZombieWeights =
        {
            new(CombatAttackStyle.ZombieScratch, 0.80f),
            new(CombatAttackStyle.ZombieBite, 0.20f)
        };

        private static readonly SwingWeight[] UnarmedWeights =
        {
            new(CombatAttackStyle.Jab, 3.00f),
            new(CombatAttackStyle.Cross, 2.25f),
            new(CombatAttackStyle.Hook, 1.75f),
            new(CombatAttackStyle.Uppercut, 1.35f),
            new(CombatAttackStyle.Knee, 1.10f),
            new(CombatAttackStyle.LowKick, 0.80f),
            new(CombatAttackStyle.Combo, 0.95f)
        };

        public static bool HasSwing(UnitKind kind) => true;

        public static float For(UnitKind kind)
        {
            return kind switch
            {
                UnitKind.Zombie => Zombie,
                UnitKind.PlayerUnarmed => PlayerUnarmed,
                UnitKind.PlayerSword => PlayerSword,
                _ => Survivor
            };
        }

        /// <summary>The measured length of the clip the announced style plays; 0 when nothing was announced.</summary>
        public static float ForStyle(UnitKind kind, CombatAttackStyle style)
        {
            return style switch
            {
                CombatAttackStyle.ZombieBite => ZombieBite,
                CombatAttackStyle.ZombieScratch => ZombieScratch,
                CombatAttackStyle.SwordSlash => PlayerSword,
                CombatAttackStyle.SwordLightB => SwordLightB,
                CombatAttackStyle.SwordLightC => SwordLightC,
                CombatAttackStyle.SwordLightD => SwordLightD,
                CombatAttackStyle.Jab => Jab,
                CombatAttackStyle.Cross => Cross,
                CombatAttackStyle.Hook => Hook,
                CombatAttackStyle.Uppercut => Uppercut,
                CombatAttackStyle.Knee => Knee,
                CombatAttackStyle.LowKick => LowKick,
                CombatAttackStyle.Combo => Combo,
                _ => 0f
            };
        }

        /// <summary>True when the announced style belongs to the attacker kind's clip set.</summary>
        public static bool IsStyleForKind(UnitKind kind, CombatAttackStyle style)
        {
            return kind switch
            {
                UnitKind.Zombie => style is CombatAttackStyle.ZombieBite or CombatAttackStyle.ZombieScratch,
                UnitKind.PlayerSword => style is CombatAttackStyle.SwordSlash or CombatAttackStyle.SwordLightB
                    or CombatAttackStyle.SwordLightC or CombatAttackStyle.SwordLightD,
                _ => style is CombatAttackStyle.Jab or CombatAttackStyle.Cross or CombatAttackStyle.Hook
                    or CombatAttackStyle.Uppercut or CombatAttackStyle.Knee or CombatAttackStyle.LowKick
                    or CombatAttackStyle.Combo
            };
        }

        /// <summary>The serialized weight table for a kind, or null when the kind has no fixed pool.</summary>
        public static SwingWeight[] WeightsFor(UnitKind kind)
        {
            return kind switch
            {
                UnitKind.Zombie => ZombieWeights,
                UnitKind.Survivor => UnarmedWeights,
                UnitKind.PlayerUnarmed => UnarmedWeights,
                _ => null
            };
        }

        public static string Name(UnitKind kind) => kind switch
        {
            UnitKind.Zombie => "zombie (Bite 1.50 / Scratch 1.80)",
            UnitKind.PlayerUnarmed => "player unarmed (weighted pool)",
            UnitKind.PlayerSword => "player sword (Light_A link 0)",
            _ => "survivor (Player_Default unarmed pool)"
        };
    }
}
