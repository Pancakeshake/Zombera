using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Read-only view of one bound, active traffic car, for audio and any other low-rate poller. Pending
    ///     (unbound) spawns never appear here, and a snapshot stays valid for the frame it was read in.
    /// </summary>
    public readonly struct TrafficCarSnapshot
    {
        /// <summary>Builds a snapshot; <paramref name="transform" /> is the pooled car instance root.</summary>
        public TrafficCarSnapshot(int id, Transform transform, bool isBike, bool hasRider,
            float speedMetersPerSecond, bool isBlockedByPlayer, bool isUTurning,
            bool isBlockedByPerson = false)
        {
            Id = id;
            Transform = transform;
            IsBike = isBike;
            HasRider = hasRider;
            SpeedMetersPerSecond = speedMetersPerSecond;
            IsBlockedByPlayer = isBlockedByPlayer;
            IsUTurning = isUTurning;
            IsBlockedByPerson = isBlockedByPerson;
        }

        /// <summary>Stable simulation id of the car; the same id the honk event carries.</summary>
        public int Id { get; }

        /// <summary>Root transform of the pooled instance, or null once the instance is gone.</summary>
        public Transform Transform { get; }

        /// <summary>True when the car's prefab carries a rider, i.e. the bike check the rider binding uses.</summary>
        public bool IsBike { get; }

        /// <summary>True while a rider body is instantiated on this bike.</summary>
        public bool HasRider { get; }

        /// <summary>Current speed in metres per second, as the last simulation step left it.</summary>
        public float SpeedMetersPerSecond { get; }

        /// <summary>True when the player holds the car, directly or through the queue ahead.</summary>
        public bool IsBlockedByPlayer { get; }

        /// <summary>True while the car is executing a give-up U-turn or its short presentation blend.</summary>
        public bool IsUTurning { get; }

        /// <summary>True when a squad member or civilian holds the car (directly or through the queue).</summary>
        public bool IsBlockedByPerson { get; }
    }
}
