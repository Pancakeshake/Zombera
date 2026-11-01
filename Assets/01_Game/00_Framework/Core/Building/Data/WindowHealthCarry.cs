// HP carried across a BreakableWindow pane swap (pure: no UnityEngine dependency).
namespace Zombera.Building
{
    /// <summary>
    ///     Decides the health a breakable window keeps when the pane that owned its <c>StructureHealth</c> is
    ///     replaced. A refill would heal a cracked window, and a broken window must not regain a pool at all.
    /// </summary>
    public static class WindowHealthCarry
    {
        /// <summary>
        ///     Resolves what to carry. <paramref name="isBroken" /> wins: a broken window has no health.
        ///     Otherwise the current HP is clamped into [0, max]; 0 means the swap-causing hit was lethal
        ///     (the swap runs inside <c>StructureHealth.Damaged</c>, before its <c>Die</c>), and a value over
        ///     max is capped rather than raised. Max is at least 1 to match <c>StructureHealth</c>, which
        ///     cannot store a max below 1.
        /// </summary>
        public static WindowHealthCarryResult Resolve(bool isBroken, float currentHealth, float maxHealth)
        {
            if (isBroken)
            {
                return WindowHealthCarryResult.None;
            }

            var safeMax = SanitizeMax(maxHealth);
            return new WindowHealthCarryResult(true, SanitizeCurrent(currentHealth, safeMax), safeMax);
        }

        private static float SanitizeMax(float maxHealth)
        {
            if (float.IsNaN(maxHealth) || float.IsInfinity(maxHealth) || maxHealth < 1f)
            {
                return 1f;
            }

            return maxHealth;
        }

        private static float SanitizeCurrent(float currentHealth, float maxHealth)
        {
            if (float.IsNaN(currentHealth) || currentHealth < 0f)
            {
                return 0f;
            }

            return currentHealth > maxHealth ? maxHealth : currentHealth;
        }
    }

    /// <summary>The carried pool after a pane swap.</summary>
    public readonly struct WindowHealthCarryResult
    {
        public static readonly WindowHealthCarryResult None = new(false, 0f, 0f);

        public WindowHealthCarryResult(bool hasHealth, float currentHealth, float maxHealth)
        {
            HasHealth = hasHealth;
            CurrentHealth = currentHealth;
            MaxHealth = maxHealth;
        }

        /// <summary>False when the window is already broken and must not own a pool.</summary>
        public bool HasHealth { get; }

        /// <summary>HP to carry; 0 means the swap-causing hit was lethal.</summary>
        public float CurrentHealth { get; }

        /// <summary>Max HP before the swap, never below 1.</summary>
        public float MaxHealth { get; }
    }
}
