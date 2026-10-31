// Couched-lance policy: when the couch may be assumed, when the tip may strike and what a hit costs.
using System;

namespace Zombera.Riding
{
    /// <summary>
    ///     Pure couch state and hit-filter rules. The couch pose can be assumed at any speed once the lance
    ///     is equipped, block is held and the re-couch timer has expired. Below the strike minimum it is the
    ///     pose only; the tip sweeps once the horse is fast enough. No UnityEngine and no allocation.
    /// </summary>
    public static class LanceRules
    {
        /// <summary>Right-hand tip offset from the horse root in metres (serialized default).</summary>
        public const float DefaultTipRight = 0.6f;

        /// <summary>Forward tip offset from the horse root in metres (serialized default).</summary>
        public const float DefaultTipForward = 3.2f;

        /// <summary>Target radius the swept tip segment tests against, in metres.</summary>
        public const float DefaultSweepRadius = 0.4f;

        /// <summary>
        ///     A couch is assumed at any speed while the weapon is a lance, the block is held and the re-couch
        ///     timer has expired. Speed only decides whether the tip can strike, not whether the pose can be held.
        /// </summary>
        public static bool CanBeginCouch(
            bool lanceEquipped,
            bool blockHeld,
            bool couchReady,
            HorseTuning tuning)
        {
            return lanceEquipped
                   && blockHeld
                   && couchReady
                   && tuning != null;
        }

        /// <summary>True when a couched rider is fast enough to sweep the tip this frame.</summary>
        public static bool CanStrike(bool couched, float speed, HorseTuning tuning)
        {
            return couched && LanceModel.CanStrike(speed, tuning);
        }

        /// <summary>All four filters the sweep applies to one nearby unit.</summary>
        public static bool IsValidHit(bool alive, bool isRider, bool permitted, bool cooling)
        {
            return alive && !isRider && permitted && !cooling;
        }

        /// <summary>Wanted knockback speed along the horse's velocity: impact speed x the tuning factor.</summary>
        public static float KnockbackSpeed(float speed, HorseTuning tuning)
        {
            if (tuning == null || speed <= 0f)
            {
                return 0f;
            }

            var factor = tuning.LanceKnockbackPerMps;
            return speed * (factor > 0f ? factor : 0f);
        }

        /// <summary>Tip XZ using the serialized right/forward offsets and the horse's yaw.</summary>
        public static void Tip(
            float x,
            float z,
            float yawDegrees,
            float right,
            float forward,
            out float tipX,
            out float tipZ)
        {
            LanceModel.TipXZ(x, z, yawDegrees, right, forward, out tipX, out tipZ);
        }

        /// <summary>Swept segment test; forwarded so callers do not need the geometry helper as well.</summary>
        public static bool SweepHits(
            float previousX,
            float previousZ,
            float currentX,
            float currentZ,
            float targetX,
            float targetZ,
            float radius)
        {
            return LanceModel.SweepHits(
                previousX, previousZ, currentX, currentZ, targetX, targetZ, Math.Max(0f, radius));
        }
    }
}
