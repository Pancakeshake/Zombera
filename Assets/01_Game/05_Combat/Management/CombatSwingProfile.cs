// Melee P1: pure swing timing with an ordered hit list (moved out of CombatSwingCatalog.cs).
namespace Zombera.Combat
{
    /// <summary>
    ///     Pure timing data for one swing: full length, the ordered hit fractions, and the style the
    ///     listener must play. <see cref="HitAtSeconds"/> stays equal to the first hit so every pre-P1
    ///     caller reads the same contact point; the extra hits are additive (Combo is the only row with
    ///     more than one hit in the shipped catalog).
    ///     Storage is fixed-size, so <see cref="HitFractionAt"/> and <see cref="HitAtSecondsFor"/> never
    ///     allocate and are safe on a per-frame path.
    /// </summary>
    public readonly struct CombatSwingProfile
    {
        /// <summary>Largest ordered hit list this profile can carry; the Combo row needs 3.</summary>
        public const int MaxHitCount = 4;

        /// <summary>Fallback contact fraction when a caller supplies an empty hit list.</summary>
        private const float FallbackHitFraction = 0.45f;

        public readonly float SwingSeconds;

        /// <summary>First hit fraction (kept for existing callers).</summary>
        public readonly float HitFraction;

        public readonly CombatAttackStyle Style;

        /// <summary>Number of ordered hits, 1..<see cref="MaxHitCount"/>.</summary>
        public readonly int HitCount;

        private readonly float _hit2Fraction;
        private readonly float _hit3Fraction;
        private readonly float _hit4Fraction;

        /// <summary>Single-hit profile; the pre-P1 constructor, unchanged.</summary>
        public CombatSwingProfile(float swingSeconds, float hitFraction, CombatAttackStyle style)
        {
            SwingSeconds = swingSeconds < 0.01f ? 0.01f : swingSeconds;
            HitFraction = Clamp01(hitFraction);
            Style = style;
            HitCount = 1;
            _hit2Fraction = 0f;
            _hit3Fraction = 0f;
            _hit4Fraction = 0f;
        }

        /// <summary>
        ///     Ordered-hit profile. Fractions are clamped to [0,1] and only strictly increasing values are
        ///     kept, so a malformed list degrades to the valid prefix instead of producing a non-monotonic
        ///     contact sequence. This constructor is used when the catalog rows are built, not per swing.
        /// </summary>
        public CombatSwingProfile(float swingSeconds, CombatAttackStyle style, float[] hitFractions)
        {
            SwingSeconds = swingSeconds < 0.01f ? 0.01f : swingSeconds;
            Style = style;

            var count = 0;
            var hit1 = 0f;
            var hit2 = 0f;
            var hit3 = 0f;
            var hit4 = 0f;
            var previous = 0f;
            if (hitFractions != null)
            {
                for (var i = 0; i < hitFractions.Length && count < MaxHitCount; i++)
                {
                    var value = Clamp01(hitFractions[i]);
                    if (value <= previous) continue;

                    count++;
                    switch (count)
                    {
                        case 1:
                            hit1 = value;
                            break;
                        case 2:
                            hit2 = value;
                            break;
                        case 3:
                            hit3 = value;
                            break;
                        default:
                            hit4 = value;
                            break;
                    }

                    previous = value;
                }
            }

            if (count == 0)
            {
                count = 1;
                hit1 = FallbackHitFraction;
            }

            HitCount = count;
            HitFraction = hit1;
            _hit2Fraction = hit2;
            _hit3Fraction = hit3;
            _hit4Fraction = hit4;
        }

        /// <summary>Contact point of the first hit; identical to the pre-P1 single-hit value.</summary>
        public float HitAtSeconds => HitAtSecondsFor(0);

        /// <summary>Fraction for <paramref name="index"/>; 0 when the index is outside the hit list.</summary>
        public float HitFractionAt(int index)
        {
            switch (index)
            {
                case 0:
                    return HitFraction;
                case 1:
                    return _hit2Fraction;
                case 2:
                    return _hit3Fraction;
                case 3:
                    return _hit4Fraction;
                default:
                    return 0f;
            }
        }

        /// <summary>Seconds for <paramref name="index"/>; 0 when the index is outside the hit list.</summary>
        public float HitAtSecondsFor(int index)
        {
            if (index < 0 || index >= HitCount) return 0f;
            return SwingSeconds * HitFractionAt(index);
        }

        private static float Clamp01(float value)
        {
            if (value < 0f) return 0f;
            return value > 1f ? 1f : value;
        }
    }
}
