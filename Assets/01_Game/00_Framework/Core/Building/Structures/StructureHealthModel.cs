// Pure structure HP mirror (PLAN §4.5, §7.1, §7.5): tier max HP, damage bands, in-place upgrade.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// The pure HP model the Unity <c>StructureHealth</c> component mirrors. HP is absolute; the
    /// damage state comes from <see cref="DamageStateThresholds"/>. Broken means HP 0.
    /// </summary>
    public sealed class StructureHealthModel
    {
        public float Hp { get; private set; }

        public float MaxHp { get; private set; }

        public int Tier { get; private set; }

        public StructureHealthModel(float maxHp, int tier)
            : this(maxHp, maxHp, tier)
        {
        }

        public StructureHealthModel(float hp, float maxHp, int tier)
        {
            if (float.IsNaN(maxHp) || maxHp <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(maxHp), maxHp, "Max HP must be positive.");
            }

            if (tier < BuildTierTable.MinTier || tier > BuildTierTable.MaxTier)
            {
                throw new ArgumentOutOfRangeException(nameof(tier), tier, "Tier must be 1..4.");
            }

            MaxHp = maxHp;
            Tier = tier;
            Hp = Clamp(hp, 0f, maxHp);
        }

        /// <summary>Full-HP model for a catalogue piece at a supported tier.</summary>
        public static StructureHealthModel ForTier(BuildPieceDef def, int tier)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return new StructureHealthModel(def.MaxHpAt(tier), tier);
        }

        /// <summary>Model at an explicit HP fraction (1 = full, 0 = broken).</summary>
        public static StructureHealthModel FromFraction(BuildPieceDef def, int tier, float hpFraction)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            var maxHp = def.MaxHpAt(tier);
            return new StructureHealthModel(Clamp(hpFraction, 0f, 1f) * maxHp, maxHp, tier);
        }

        public float HpFraction => MaxHp > 0f ? Clamp(Hp / MaxHp, 0f, 1f) : 0f;

        public DamageState State => Hp <= 0f ? DamageState.Broken : DamageStateThresholds.Classify(HpFraction);

        /// <summary>A structure at 0 HP (PLAN §4.5 Broken).</summary>
        public bool IsBroken => Hp <= 0f;

        /// <summary>Alias used by breach rules and the Unity component.</summary>
        public bool IsDead => IsBroken;

        public bool IsIntact => State == DamageState.Intact;

        /// <summary>Explicit band name for hosts that do not want to read <see cref="State"/>.</summary>
        public DamageState DamageState => State;

        /// <summary>Applies damage and returns the amount actually removed (never more than HP).</summary>
        public float TakeDamage(float amount)
        {
            RequireNonNegative(amount, nameof(amount));
            if (amount <= 0f || Hp <= 0f)
            {
                return 0f;
            }

            var applied = MathF.Min(amount, Hp);
            Hp -= applied;
            return applied;
        }

        /// <summary>Heals and returns the amount actually restored (never above max HP).</summary>
        public float Heal(float amount)
        {
            RequireNonNegative(amount, nameof(amount));
            if (amount <= 0f || Hp >= MaxHp)
            {
                return 0f;
            }

            var healed = MathF.Min(amount, MaxHp - Hp);
            Hp += healed;
            return healed;
        }

        /// <summary>Sets absolute HP, clamped into 0..MaxHp (save restore / siege writes).</summary>
        public void SetHp(float hp) => Hp = Clamp(hp, 0f, MaxHp);

        /// <summary>Sets an HP fraction, clamped into 0..1.</summary>
        public void SetHpFraction(float fraction) => Hp = Clamp(fraction, 0f, 1f) * MaxHp;

        /// <summary>Repairing from Broken restores 33% HP (PLAN §7.5 step 6).</summary>
        public void RestoreFromBroken() => Hp = DamageStateThresholds.DamagedMinFraction * MaxHp;

        /// <summary>
        /// In-place tier upgrade: the tier and max HP change, the HP FRACTION is preserved
        /// (PLAN §4.5). A broken piece stays broken.
        /// </summary>
        public void UpgradeTo(BuildPieceDef def, int newTier)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            UpgradeTo(def.MaxHpAt(newTier), newTier);
        }

        /// <summary>Alias for <see cref="UpgradeTo(BuildPieceDef, int)"/>.</summary>
        public void Upgrade(BuildPieceDef def, int newTier) => UpgradeTo(def, newTier);

        /// <summary>In-place tier upgrade with an explicit new max HP.</summary>
        public void UpgradeTo(float newMaxHp, int newTier)
        {
            if (float.IsNaN(newMaxHp) || newMaxHp <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(newMaxHp), newMaxHp, "Max HP must be positive.");
            }

            if (newTier < BuildTierTable.MinTier || newTier > BuildTierTable.MaxTier)
            {
                throw new ArgumentOutOfRangeException(nameof(newTier), newTier, "Tier must be 1..4.");
            }

            var fraction = HpFraction;
            Tier = newTier;
            MaxHp = newMaxHp;
            Hp = fraction * newMaxHp;
        }

        private static void RequireNonNegative(float value, string paramName)
        {
            if (float.IsNaN(value) || value < 0f)
            {
                throw new ArgumentOutOfRangeException(paramName, value, "Amount must be non-negative.");
            }
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
