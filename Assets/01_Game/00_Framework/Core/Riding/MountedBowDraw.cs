// Mounted bow draw clock: the same draw-and-release shape as the on-foot bow, without a controller stop.
namespace Zombera.Riding
{
    /// <summary>
    ///     A single draw/release timer. The caller supplies the Shooting-scaled duration and checks
    ///     <see cref="IsComplete" /> each frame, so a moving rider can loose without ever stopping.
    ///     No UnityEngine, no allocation.
    /// </summary>
    public struct MountedBowDraw
    {
        public bool Charging;
        public float ReleaseAt;
        public float DurationSeconds;

        /// <summary>True while a draw is open.</summary>
        public readonly bool IsCharging => Charging;

        /// <summary>Starts a draw at <paramref name="now" />; a non-positive duration refuses the draw.</summary>
        public bool Begin(float now, float durationSeconds)
        {
            if (durationSeconds <= 0f)
            {
                return false;
            }

            Charging = true;
            DurationSeconds = durationSeconds;
            ReleaseAt = now + durationSeconds;
            return true;
        }

        /// <summary>True once the draw has been open for its whole duration.</summary>
        public readonly bool IsComplete(float now)
        {
            return Charging && now >= ReleaseAt;
        }

        /// <summary>Consumes a completed draw exactly once; an incomplete draw is left open.</summary>
        public bool TryConsume(float now)
        {
            if (!IsComplete(now))
            {
                return false;
            }

            Cancel();
            return true;
        }

        /// <summary>Drops the draw, e.g. when the target dies or the rider dismounts.</summary>
        public void Cancel()
        {
            Charging = false;
            ReleaseAt = 0f;
            DurationSeconds = 0f;
        }
    }
}
