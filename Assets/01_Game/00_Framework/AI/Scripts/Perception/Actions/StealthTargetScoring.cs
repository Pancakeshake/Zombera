// StealthTargetScoring — the one geometric rule the HUD prompt and Direct Control's F/G keys share when they
// pick a stealth target: the attacker must FACE the target (a +-50 deg front cone), and a target further off
// the attacker's axis costs more, so a slightly nearer target at the edge of vision never beats the one the
// player is looking at. Pure floats/PVec2 (Zombera.Perception): no scene, no allocation, edit-mode testable.
using System;
using Zombera.Perception;

namespace Zombera.AI.Perception.Actions
{
    public static class StealthTargetScoring
    {
        /// <summary>Half-width of the attacker's front cone in degrees (the full cone is 100 degrees).</summary>
        public const float FrontConeHalfAngleDegrees = 50f;

        /// <summary>True when <paramref name="to" /> lies inside the attacker's +-50 deg front cone.</summary>
        public static bool IsInFrontCone(float facingYawDegrees, PVec2 from, PVec2 to)
        {
            return IsInFrontCone(facingYawDegrees, from, to, FrontConeHalfAngleDegrees);
        }

        /// <summary>True when the target is inside the cone; the cone is inclusive at its edge.</summary>
        public static bool IsInFrontCone(float facingYawDegrees, PVec2 from, PVec2 to, float halfAngleDegrees)
        {
            if (halfAngleDegrees <= 0f) return false;

            var forward = PVec2.FromYawDegrees(facingYawDegrees);
            var angle = PVec2.SignedAngleDegrees(forward, to - from);
            return MathF.Abs(angle) <= halfAngleDegrees;
        }

        /// <summary>
        ///     Angle-weighted distance: <c>distance * (1 + |angle| / halfAngle)</c>, so the weight runs 1 (dead
        ///     ahead) to 2 (cone edge) and a lower score is a better target.
        /// </summary>
        public static float Score(float distanceMeters, float signedAngleDegrees, float halfAngleDegrees)
        {
            var distance = distanceMeters > 0f ? distanceMeters : 0f;
            var halfAngle = halfAngleDegrees > 0f ? halfAngleDegrees : 1f;
            return distance * (1f + MathF.Abs(signedAngleDegrees) / halfAngle);
        }

        /// <summary>The +-50 deg variant: scores the target, or returns false when it is outside the cone.</summary>
        public static bool TryScore(float facingYawDegrees, PVec2 from, PVec2 to, out float score)
        {
            return TryScore(facingYawDegrees, from, to, FrontConeHalfAngleDegrees, out score);
        }

        /// <summary>Scores the target when it is inside the cone; false (and MaxValue) when it is not.</summary>
        public static bool TryScore(float facingYawDegrees, PVec2 from, PVec2 to, float halfAngleDegrees, out float score)
        {
            score = float.MaxValue;
            if (halfAngleDegrees <= 0f) return false;

            var offset = to - from;
            var forward = PVec2.FromYawDegrees(facingYawDegrees);
            var angle = PVec2.SignedAngleDegrees(forward, offset);
            if (MathF.Abs(angle) > halfAngleDegrees) return false;

            score = Score(offset.Length(), angle, halfAngleDegrees);
            return true;
        }
    }
}
