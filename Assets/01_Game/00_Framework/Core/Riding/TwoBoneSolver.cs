// Two-bone bend angle: law of cosines, clamped at both ends of the reachable range.
using System;

namespace Zombera.Riding
{
    /// <summary>
    ///     Pure two-bone solver for the saddle rig. The returned angle is the interior angle at the middle
    ///     joint: 180 degrees when the chain is straight and fully extended, 0 when folded onto itself.
    /// </summary>
    public static class TwoBoneSolver
    {
        public const float StraightDegrees = 180f;
        public const float FoldedDegrees = 0f;

        private const float RadiansToDegrees = 180f / MathF.PI;

        /// <summary>
        ///     Interior middle-joint angle from the upper length, lower length and root-to-target distance.
        ///     A target beyond the chain's reach clamps to straight; one closer than the length difference
        ///     clamps to folded, so the cosine never leaves its valid range.
        /// </summary>
        public static float BendDegrees(float upperLength, float lowerLength, float targetDistance)
        {
            var upper = MathF.Max(0f, upperLength);
            var lower = MathF.Max(0f, lowerLength);
            if (upper <= 0f || lower <= 0f || float.IsNaN(targetDistance)) return FoldedDegrees;

            var furthest = upper + lower;
            var nearest = MathF.Abs(upper - lower);
            var distance = Clamp(targetDistance, nearest, furthest);

            // Law of cosines: c^2 = a^2 + b^2 - 2ab*cos(C), where C is the middle-joint angle.
            var cosine = ((upper * upper) + (lower * lower) - (distance * distance)) / (2f * upper * lower);
            return MathF.Acos(Clamp(cosine, -1f, 1f)) * RadiansToDegrees;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            return value > max ? max : value;
        }
    }
}
