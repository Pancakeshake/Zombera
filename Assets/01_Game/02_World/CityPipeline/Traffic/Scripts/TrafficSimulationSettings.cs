using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Tuning for the pure <see cref="TrafficSimulation" />: the active-car budget, the streaming ring
    ///     and the spawn attempt count, plus the motion settings the arc-length car model reads.
    /// </summary>
    public sealed class TrafficSimulationSettings
    {
        public int MaxActiveCars = 14;
        public float SpawnIntervalSeconds = 0.5f;

        /// <summary>
        ///     Minimum seconds between spawn re-checks while the budget is zero or already met. Without
        ///     this the rejection counters rise once per frame for a target that cannot change that fast.
        /// </summary>
        public float SpawnRecheckSeconds = 1f;
        public float SpawnRingInnerMeters = 60f;
        public float SpawnRingOuterMeters = 160f;
        public float DespawnSoftRadiusMeters = 120f;
        public float DespawnHardRadiusMeters = 200f;
        public int SpawnAttemptsPerInterval = 24;

        /// <summary>How many car prefabs the host can hand out; the simulation picks the index.</summary>
        public int PrefabCount = 1;

        public TrafficMotionSettings Motion = new();

        public bool IsUsable =>
            MaxActiveCars > 0
            && PrefabCount > 0
            && SpawnIntervalSeconds > 0f
            && Motion != null
            && Motion.IsUsable;
    }

    /// <summary>State of one simulated car. The host binds it to a pooled instance by <see cref="Id" />.</summary>
    public sealed class TrafficSimCar
    {
        public int Id;
        public int PrefabIndex;
        public TrafficCarKinematics Kinematics;
        public Vector3 Position;
        public Vector3 Tangent = Vector3.forward;
        public TrafficMotionState State;
        public int RandomSeed;
        public int ReservedNodeId = -1;
        public int ReservationLaneId = -1;

        /// <summary>Seconds this car has continuously reported zero speed; the deadlock detector uses it.</summary>
        public float StoppedSeconds;

        /// <summary>
        ///     Seconds this car has continuously been blocked by the player, directly or through a leader
        ///     chain that ends at the player. Reset the moment the block clears.
        /// </summary>
        public float PlayerBlockedSeconds;

        /// <summary>True when this car was player-blocked at the end of the previous tick (chain signal).</summary>
        public bool PlayerBlockedLastTick;

        /// <summary>True once this blocked episode has honked, so a block honks exactly once.</summary>
        public bool HonkedThisBlock;

        /// <summary>Honks raised by this car over its whole life, for tests and telemetry.</summary>
        public int HonkCount;

        /// <summary>
        ///     True when give-up was reached but there is no twin at all on this lane, so the car has
        ///     nowhere to turn and keeps waiting. Exempt from the give-up bound.
        /// </summary>
        public bool BlockedNoTwin;

        /// <summary>
        ///     True when give-up was reached and the lane HAS a twin, but its merge gap could not be used
        ///     (occupied, or the manoeuvre geometry/player clearance refused). Not exempt from the bound:
        ///     it is retried every <see cref="TrafficMotionSettings.UTurnMergeRetrySeconds" />.
        /// </summary>
        public bool BlockedTwinHeld;

        /// <summary>Simulation time at which the next merge retry is allowed; 0 means immediately.</summary>
        public float NextUTurnAttemptSeconds;

        /// <summary>True when the player is directly ahead in this car's lane corridor (not via a chain).</summary>
        public bool DirectlyPlayerBlocked;

        /// <summary>Why the last give-up attempt could not start the U-turn; None after a successful start.</summary>
        public TrafficUTurnRefusal UTurnRefusal;

        /// <summary>Car occupying the twin merge gap when the last attempt was refused; -1 when none.</summary>
        public int UTurnMergeBlockingCarId = -1;

        /// <summary>Distance from that car to the merge point, for telemetry.</summary>
        public float UTurnMergeBlockingDistance;

        /// <summary>True while the car is executing the timed U-turn and is exempt from on-lane checks.</summary>
        public bool IsTurningAround;

        /// <summary>Seconds into the U-turn; only meaningful while <see cref="IsTurningAround" />.</summary>
        public float UTurnElapsed;

        /// <summary>The planned manoeuvre; only meaningful while <see cref="IsTurningAround" />.</summary>
        public TrafficUTurnPlan UTurnPlan;
    }

    /// <summary>One honk raised this step by a car whose player block lasted long enough.</summary>
    public readonly struct TrafficHonkEvent
    {
        public TrafficHonkEvent(int carId, Vector3 position, float blockedSeconds, bool chainBlocked)
        {
            CarId = carId;
            Position = position;
            BlockedSeconds = blockedSeconds;
            ChainBlocked = chainBlocked;
        }

        public int CarId { get; }
        public Vector3 Position { get; }
        public float BlockedSeconds { get; }

        /// <summary>True when the honk came from a queue member rather than the car that sees the player.</summary>
        public bool ChainBlocked { get; }
    }

    public enum TrafficDespawnReason : byte
    {
        OutsideHardRadius = 0,
        OverTarget = 1,
        Rebuilt = 2,

        /// <summary>The car reached a lane end with no reachable continuation and was respawned.</summary>
        DeadEndRecycle = 3
    }

    public readonly struct TrafficSpawnEvent
    {
        public TrafficSpawnEvent(int carId, int prefabIndex, int laneId, float distanceAlong,
            Vector3 position, Vector3 tangent)
        {
            CarId = carId;
            PrefabIndex = prefabIndex;
            LaneId = laneId;
            DistanceAlong = distanceAlong;
            Position = position;
            Tangent = tangent;
        }

        public int CarId { get; }
        public int PrefabIndex { get; }
        public int LaneId { get; }
        public float DistanceAlong { get; }
        public Vector3 Position { get; }
        public Vector3 Tangent { get; }
    }

    public readonly struct TrafficDespawnEvent
    {
        public TrafficDespawnEvent(int carId, TrafficDespawnReason reason)
        {
            CarId = carId;
            Reason = reason;
        }

        public int CarId { get; }
        public TrafficDespawnReason Reason { get; }
    }

    /// <summary>Why a spawn interval produced no car. Cumulative since the simulation was created.</summary>
    public struct TrafficRejectionCounts
    {
        public int Attempts;
        public int NoCandidate;
        public int TooClose;

        /// <summary>Candidate lane was player-blocked, so spawning there would only grow the queue.</summary>
        public int PlayerBlocked;
        public int NoGraph;

        /// <summary>Budget was zero or already met; counted at most once per re-check interval.</summary>
        public int NoTarget;

        public readonly string ToSummary()
        {
            return $"attempts={Attempts} noCandidate={NoCandidate} tooClose={TooClose} " +
                   $"playerBlocked={PlayerBlocked} noGraph={NoGraph} noTarget={NoTarget}";
        }
    }
}
