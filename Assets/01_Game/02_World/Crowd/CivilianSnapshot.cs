using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     Read-only view of one bound, active street civilian, for audio and any other low-rate poller.
    ///     Pending bodies never appear here, and a snapshot stays valid for the frame it was read in.
    /// </summary>
    public readonly struct CivilianSnapshot
    {
        /// <summary>
        ///     Builds a snapshot; <paramref name="transform" /> is the pooled body's root transform. This
        ///     overload keeps the original signature and reports a non-held body.
        /// </summary>
        public CivilianSnapshot(int id, int personId, Transform transform, float speedMetersPerSecond,
            CivilianGait gait, bool isFleeing)
            : this(id, personId, transform, speedMetersPerSecond, gait, isFleeing, false)
        {
        }

        /// <summary>Builds a snapshot including the authoritative interaction-hold flag.</summary>
        public CivilianSnapshot(int id, int personId, Transform transform, float speedMetersPerSecond,
            CivilianGait gait, bool isFleeing, bool isHeld)
        {
            Id = id;
            PersonId = personId;
            Transform = transform;
            SpeedMetersPerSecond = speedMetersPerSecond;
            Gait = gait;
            IsFleeing = isFleeing;
            IsHeld = isHeld;
        }

        /// <summary>Stable simulation id of the civilian; the same id the population seam reports.</summary>
        public int Id { get; }

        /// <summary>Population identity, or -1 for an anonymous civilian.</summary>
        public int PersonId { get; }

        /// <summary>Root transform of the pooled body, or null once the body is gone.</summary>
        public Transform Transform { get; }

        /// <summary>Actual ground speed in metres per second; 0 while paused or standing.</summary>
        public float SpeedMetersPerSecond { get; }

        /// <summary>Locomotion mode the animator should play: Idle, Walk or Run.</summary>
        public CivilianGait Gait { get; }

        /// <summary>True while the run gait is armed for this civilian.</summary>
        public bool IsFleeing { get; }

        /// <summary>True while an NPC interaction holds this civilian; an ordinary idle pause is false.</summary>
        public bool IsHeld { get; }
    }
}
