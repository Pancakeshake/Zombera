using System;

namespace Zombera.Combat
{
    /// <summary>
    ///     Pure timing: full swing length, the ordered contact fractions of that ONE swing, and the style the
    ///     listener must play. <see cref="HitAtSeconds" /> stays the first hit.
    /// </summary>
    public readonly struct CombatSwingProfile
    {
        public readonly float SwingSeconds;
        public readonly float HitFraction;
        public readonly CombatAttackStyle Style;
        public readonly float[] FollowUpHitFractions;

        public CombatSwingProfile(float swingSeconds, float hitFraction, CombatAttackStyle style)
            : this(swingSeconds, hitFraction, style, null)
        {
        }

        public CombatSwingProfile(float swingSeconds, float hitFraction, CombatAttackStyle style,
            float[] followUpHitFractions)
        {
            SwingSeconds = swingSeconds < 0.01f ? 0.01f : swingSeconds;
            HitFraction = hitFraction < 0f ? 0f : hitFraction > 1f ? 1f : hitFraction;
            Style = style;
            FollowUpHitFractions = followUpHitFractions ?? Array.Empty<float>();
        }

        public int HitCount => 1 + FollowUpHitFractions.Length;

        public float HitFractionAt(int hitIndex)
        {
            if (hitIndex <= 0) return HitFraction;
            return hitIndex <= FollowUpHitFractions.Length ? FollowUpHitFractions[hitIndex - 1] : HitFraction;
        }

        public float HitAtSecondsFor(int hitIndex) => SwingSeconds * HitFractionAt(hitIndex);

        public float HitAtSeconds => HitAtSecondsFor(0);
    }
}
