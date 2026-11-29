using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>Why a car is on the road: ambient traffic or a directed (requested) responder.</summary>
    public enum VehicleKind : byte
    {
        Civilian = 0,
        Police = 1,
        ArmedResponse = 2
    }

    /// <summary>
    ///     Tuning for the pure <see cref="TrafficSimulation" />: the active-car budget, the streaming ring
    ///     and the spawn attempt count, plus the motion settings the arc-length car model reads.
    /// </summary>
    public sealed class TrafficSimulationSettings
    {
        public int MaxActiveCars = 40;
        public float SpawnIntervalSeconds = 0.5f;

        /// <summary>Directed cars the service may hold at once, separate from <see cref="MaxActiveCars" />.</summary>
        public int MaxDirectedCars = 4;

        /// <summary>A directed car must spawn at least this far from the focus/player.</summary>
        public float DirectedSpawnMinDistanceMeters = 120f;

        /// <summary>Outer edge of the directed spawn band; clamped above the minimum.</summary>
        public float DirectedSpawnMaxDistanceMeters = 200f;

        /// <summary>Candidate spawn points scored by route length before a directed car is created.</summary>
        public int DirectedCandidateCount = 12;

        /// <summary>Cruise speed the travel-time estimate assumes; actual speed varies by road class.</summary>
        public float DirectedEstimateCruiseMetersPerSecond = 8f;

        /// <summary>Lateral offset from the lane centreline to the kerb parking point.</summary>
        public float CurbOffsetMeters = 2.5f;

        /// <summary>Left-hand traffic puts the kerb/sidewalk on the driver's left.</summary>
        public bool LeftHandTraffic = true;

        /// <summary>Distance from the goal lane end at which a directed car is considered arrived.</summary>
        public float DirectedArrivalToleranceMeters = 1f;

        /// <summary>
        ///     Directed cars park this far from either end of the goal lane, so the kerb stop is clear of
        ///     the junction rather than in the middle of it. A lane shorter than twice this uses its midpoint.
        /// </summary>
        public float JunctionClearanceMeters = 8f;

        /// <summary>
        ///     Speed at or below which an arrived directed car is allowed to park. The motion model brakes
        ///     to the stop point first; this gate keeps the final 0 m/s transition out of the park tick.
        /// </summary>
        public float DirectedParkSpeedMetersPerSecond = 0.1f;

        /// <summary>Seconds a directed car waits before retrying a broken route.</summary>
        public float DirectedRerouteRetrySeconds = 1f;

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

        /// <summary>True when a squad member or civilian is directly ahead on this car's route.</summary>
        public bool DirectlyPersonBlocked;

        /// <summary>True when the block at the end of the previous tick involves a person (direct or chain).</summary>
        public bool PersonBlockedLastTick;

        /// <summary>Seconds of resume delay left after the last person cleared; 0 when none is armed.</summary>
        public float PersonHoldSeconds;

        /// <summary>Last position of the person that held this car, used for the give-up clearance.</summary>
        public Vector3 PersonSeenPosition;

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

        /// <summary>Pose reported on the tick the timed U-turn started; the first 0.5 s blends out of it.</summary>
        public Vector3 UTurnStartPosition;

        /// <summary>Tangent reported on the tick the timed U-turn started.</summary>
        public Vector3 UTurnStartTangent;

        /// <summary>
        ///     Simulation time the presentation-only post-turn blend started; -1 inactive, -2 waiting for the
        ///     first stopped successor. Never read by gameplay.
        /// </summary>
        public float PostTurnPoseStartSeconds = -1f;

        /// <summary>Gameplay pose at the end of the U-turn; the presentation accessor blends from it.</summary>
        public Vector3 PostTurnPoseFromPosition;

        /// <summary>Gameplay tangent at the end of the U-turn.</summary>
        public Vector3 PostTurnPoseFromTangent;

        /// <summary>The planned manoeuvre; only meaningful while <see cref="IsTurningAround" />.</summary>
        public TrafficUTurnPlan UTurnPlan;

        /// <summary>Civilian for ambient traffic; Police/ArmedResponse for a directed request.</summary>
        public VehicleKind Kind;

        /// <summary>True while this car follows an explicit <see cref="Route" /> instead of the random policy.</summary>
        public bool IsDirected;

        /// <summary>Planned lane route; null for ambient cars. Owned by this car and reused across re-routes.</summary>
        public TrafficRoute Route;

        /// <summary>Index into <see cref="Route" /> of the lane the car is currently on.</summary>
        public int RouteIndex;

        /// <summary>Directed request destination, kept for a re-route after the graph changes.</summary>
        public Vector3 Destination;

        /// <summary>Caller priority of the directed request, for telemetry and future pre-emption.</summary>
        public float Priority;

        /// <summary>Travel-time estimate captured when the directed request was accepted.</summary>
        public float EstimatedSeconds;

        /// <summary>Simulation time the directed request was accepted.</summary>
        public float RequestedAtSeconds;

        /// <summary>True once a directed car has stopped at its goal curb point.</summary>
        public bool IsParked;

        /// <summary>Kerb-side parking point emitted with the arrival event (flat XZ; the host grounds y).</summary>
        public Vector3 CurbPoint;

        /// <summary>Unit horizontal vector from the car toward the sidewalk, emitted with the arrival event.</summary>
        public Vector3 DoorSide;

        /// <summary>Earliest simulation time the next route-break retry may run.</summary>
        public float NextRerouteSeconds;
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
        DeadEndRecycle = 3,

        /// <summary>A directed car could not re-route after its route broke.</summary>
        DirectedFailed = 4,

        /// <summary>A carjack took the car out of the simulation; never published in the despawn list.</summary>
        Detached = 5,

        /// <summary>The car waited at a junction past the gridlock bound and was recycled to free its lane.</summary>
        Gridlock = 6
    }

    /// <summary>A directed car reached its goal and parked at the kerb.</summary>
    public readonly struct TrafficArrivalEvent
    {
        public TrafficArrivalEvent(int carId, Vector3 curbPoint, Vector3 doorSide)
        {
            CarId = carId;
            CurbPoint = curbPoint;
            DoorSide = doorSide;
        }

        public int CarId { get; }

        /// <summary>World-space kerb point where the car stopped; the host grounds its y before raising the event.</summary>
        public Vector3 CurbPoint { get; }

        /// <summary>Unit horizontal vector from the car toward the sidewalk.</summary>
        public Vector3 DoorSide { get; }
    }

    public readonly struct TrafficSpawnEvent
    {
        public TrafficSpawnEvent(int carId, int prefabIndex, int laneId, float distanceAlong,
            Vector3 position, Vector3 tangent, VehicleKind kind = VehicleKind.Civilian)
        {
            CarId = carId;
            PrefabIndex = prefabIndex;
            LaneId = laneId;
            DistanceAlong = distanceAlong;
            Position = position;
            Tangent = tangent;
            Kind = kind;
        }

        public int CarId { get; }
        public int PrefabIndex { get; }

        /// <summary>Civilian for ambient traffic, or the directed vehicle kind the host must tint.</summary>
        public VehicleKind Kind { get; }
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
