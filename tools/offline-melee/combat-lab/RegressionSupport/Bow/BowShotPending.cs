namespace Zombera.Combat
{
    /// <summary>
    ///     One pending bow shot per WeaponSystem: armed at the trigger, due at the clip's release frame.
    /// </summary>
    /// <remarks>
    ///     A single slot, no per-shot coroutine and no allocation after construction. Arming twice simply
    ///     replaces the previous release time, and consuming is idempotent: the second consume returns false.
    /// </remarks>
    public sealed class BowShotPending
    {
        public bool IsArmed { get; private set; }

        public float ReleaseAtTime { get; private set; }

        public void Arm(float releaseAtTime)
        {
            IsArmed = true;
            ReleaseAtTime = releaseAtTime;
        }

        public bool IsDue(float now)
        {
            return IsArmed && now >= ReleaseAtTime;
        }

        /// <summary>Clears the slot and reports whether this call is the one that fired.</summary>
        public bool TryConsume(float now)
        {
            if (!IsDue(now)) return false;

            Cancel();
            return true;
        }

        public void Cancel()
        {
            IsArmed = false;
            ReleaseAtTime = 0f;
        }
    }
}
