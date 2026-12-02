// GodotPedestrianCrowdPanicSystem.cs — Zero-GC ambient pedestrian movement habits & panic-flee
// state machine: sidewalk/crosswalk affinity, individualized speed/banking, PauseWindowShop &
// CheckSurroundings, SocialPairChat, PersonalSpaceYield, TimeOfDayRoutine, and PanicFleeToCover.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.Crowd
{
    public enum PedCrowdReactionState : byte { CalmStroll = 0, StartledLook = 1, SprintFlee = 2 }

    public readonly record struct PedCrowdReactionSnapshot(
        int PedId, PedCrowdReactionState State, float YawRad, float SpeedMps,
        float TorsoLeanRad, float ThreatDistanceM, float SidewalkOffsetX, float SidewalkOffsetZ);

    public readonly record struct PedHabitMovementSnapshot(
        int PedId, PedCrowdReactionState ReactionState, PedestrianHabitState HabitState,
        float YawRad, float SpeedMps, float BankRollRad, float TorsoLeanRad,
        float SidewalkOffsetX, float SidewalkOffsetZ, float DistToSidewalkM,
        float YieldOffsetM, TimeOfDayActivityBand TimeBand);

    public sealed class GodotPedestrianCrowdPanicSystem
    {
        public const int MaxTrackedPeds = 64;
        public const float ZombieThreatRadiusM = 18f, StartleDurationSec = 0.45f, CalmRecoverySec = 5.5f;
        public const float CalmSpeedMps = 1.25f, SprintFleeSpeedMps = 4.45f;
        private const int MaxSidewalkSegs = 128, MaxCoverAnchors = 64, MaxObstacles = 64;

        private struct PedSlot
        {
            public bool Active;
            public int PedId, ChatPartnerId;
            public PedCrowdReactionState State;
            public PedestrianHabitState Habit;
            public float X, Z, YawRad, PrevYawRad, SpeedMps, TorsoLeanRad, BankRollRad;
            public float SpeedVar, StartleDelaySec, StateTimerSec, HabitTimerSec, ChatCooldownSec;
            public float ThreatX, ThreatZ, ThreatDistM, SidewalkLanePhase, SidewalkPullX, SidewalkPullZ, DistToSidewalkM;
            public float YieldX, YieldZ, YieldMag, LookTargetYaw, LastSeenClock;
        }

        private readonly PedSlot[] _slots = new PedSlot[MaxTrackedPeds];
        private readonly SidewalkSegment[] _sidewalks = new SidewalkSegment[MaxSidewalkSegs];
        private readonly Vector2[] _coverAnchors = new Vector2[MaxCoverAnchors];
        private readonly MovementObstacleCircle[] _obstacles = new MovementObstacleCircle[MaxObstacles];
        private int _sidewalkCount, _coverAnchorCount, _obstacleCount;
        private float _clockSec, _todSpeedMul = 0.98f, _todPauseProb = 0.48f, _todSocialProb = 0.46f;
        private TimeOfDayActivityBand _timeBand = TimeOfDayActivityBand.MiddayBrowse;

        public int TrackedCount { get; private set; }
        public int CalmCount { get; private set; }
        public int StartledCount { get; private set; }
        public int FleeingCount { get; private set; }
        public TimeOfDayActivityBand ActiveTimeBand => _timeBand;

        public void Reset()
        {
            Array.Clear(_slots, 0, _slots.Length); _clockSec = 0f;
            TrackedCount = CalmCount = StartledCount = FleeingCount = 0;
        }

        public void SetTimeOfDayHours(float simHours) =>
            GodotRealisticMovementHabits.EvaluateTimeOfDayRoutine(simHours, out _timeBand, out _todSpeedMul, out _todPauseProb, out _todSocialProb);

        public void ConfigureWorldContext(LoadedWorldSimScene scene, float centerX, float centerZ)
        {
            _sidewalkCount = GodotRealisticMovementHabits.BuildSidewalkSegments(scene, centerX, centerZ, 260f, _sidewalks, MaxSidewalkSegs);
            _coverAnchorCount = 0;
            var buildings = scene?.Buildings; if (buildings == null) return;
            for (var i = 0; i < buildings.Count && _coverAnchorCount < MaxCoverAnchors; i++)
            {
                var b = buildings[i]; float dx = b.X - centerX, dz = b.Z - centerZ;
                if (dx * dx + dz * dz > 240f * 240f) continue;
                var frontDist = MathF.Max(2.2f, b.Depth * 0.5f) + 1.35f;
                _coverAnchors[_coverAnchorCount++] = new Vector2(b.X + MathF.Sin(b.YawRad) * frontDist, b.Z + MathF.Cos(b.YawRad) * frontDist);
            }
        }

        public void ConfigureSidewalkSegments(ReadOnlySpan<SidewalkSegment> segments)
        {
            _sidewalkCount = Math.Min(segments.Length, MaxSidewalkSegs);
            for (var i = 0; i < _sidewalkCount; i++) _sidewalks[i] = segments[i];
        }

        public void ConfigureCoverAnchors(ReadOnlySpan<Vector2> anchors)
        {
            _coverAnchorCount = Math.Min(anchors.Length, MaxCoverAnchors);
            for (var i = 0; i < _coverAnchorCount; i++) _coverAnchors[i] = anchors[i];
        }

        public void UpdateObstacles(IReadOnlyList<WorldSimCarDto> cars)
        {
            _obstacleCount = 0; if (cars == null) return;
            for (var i = 0; i < cars.Count && _obstacleCount < MaxObstacles; i++)
                _obstacles[_obstacleCount++] = new MovementObstacleCircle(cars[i].X, cars[i].Z, 1.55f);
        }

        public void SetDynamicObstacles(ReadOnlySpan<MovementObstacleCircle> obstacles)
        {
            _obstacleCount = Math.Min(obstacles.Length, MaxObstacles);
            for (var i = 0; i < _obstacleCount; i++) _obstacles[i] = obstacles[i];
        }

        public void Update(float dt, IReadOnlyList<WorldSimPedDto> peds, IReadOnlyList<GameSimZombieDto> zombies, IReadOnlyList<OutbreakNoiseEventDto> noiseEvents)
        {
            if (dt <= 0f) return;
            var stepDt = Math.Clamp(dt, 0.005f, 0.12f); _clockSec += stepDt;
            if (peds != null)
            {
                var limit = Math.Min(peds.Count, MaxTrackedPeds);
                for (var i = 0; i < limit; i++)
                {
                    var p = peds[i];
                    SyncPedSlot(ref _slots[AcquireSlot(p.Id)], p, stepDt, zombies, noiseEvents);
                }
            }
            ResolveSocialPairsAndYield(stepDt);
            PruneStaleAndRecount();
        }

        public bool TryGetReaction(int pedId, out PedCrowdReactionSnapshot snap)
        {
            for (var i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active || _slots[i].PedId != pedId) continue;
                var s = _slots[i];
                var lat = MathF.Sin(s.SidewalkLanePhase) * (s.State == PedCrowdReactionState.CalmStroll ? 0.12f : 0.04f);
                snap = new PedCrowdReactionSnapshot(
                    s.PedId, s.State, s.YawRad, s.SpeedMps, s.TorsoLeanRad, s.ThreatDistM,
                    MathF.Cos(s.YawRad) * lat + s.SidewalkPullX + s.YieldX, -MathF.Sin(s.YawRad) * lat + s.SidewalkPullZ + s.YieldZ);
                return true;
            }
            snap = default; return false;
        }

        public bool TryGetHabitSnapshot(int pedId, out PedHabitMovementSnapshot snap)
        {
            for (var i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active || _slots[i].PedId != pedId) continue;
                var s = _slots[i];
                snap = new PedHabitMovementSnapshot(
                    s.PedId, s.State, s.Habit, s.YawRad, s.SpeedMps, s.BankRollRad, s.TorsoLeanRad,
                    s.SidewalkPullX + s.YieldX, s.SidewalkPullZ + s.YieldZ, s.DistToSidewalkM, s.YieldMag, _timeBand);
                return true;
            }
            snap = default; return false;
        }

        public bool RunSelfTest(Vector2 anchorXZ)
        {
            var savedClock = _clockSec; Reset();
            var peds = new List<WorldSimPedDto>(2)
            {
                new() { Id = 801, X = anchorXZ.X, Z = anchorXZ.Y, Yaw = 0f, Speed = CalmSpeedMps },
                new() { Id = 802, X = anchorXZ.X + 45f, Z = anchorXZ.Y + 45f, Yaw = 1.5f, Speed = CalmSpeedMps }
            };
            var zombies = new List<GameSimZombieDto>(1); var noises = new List<OutbreakNoiseEventDto>(1);

            Update(0.10f, peds, zombies, noises);
            var calmOk = TryGetReaction(801, out var sCalm) && sCalm.State == PedCrowdReactionState.CalmStroll && sCalm.TorsoLeanRad < 0.08f && CalmCount == 2;

            zombies.Add(new GameSimZombieDto { Id = 901, X = anchorXZ.X + 8f, Z = anchorXZ.Y });
            noises.Add(new OutbreakNoiseEventDto { Id = 1, X = anchorXZ.X + 8f, Z = anchorXZ.Y, Decibels = 122f, RadiusMeters = 120f, AgeSec = 0.2f });
            Update(0.10f, peds, zombies, noises);
            var startledOk = TryGetReaction(801, out var sStartle) && sStartle.State == PedCrowdReactionState.StartledLook && sStartle.TorsoLeanRad < 0f;

            for (var i = 0; i < 10; i++) Update(0.10f, peds, zombies, noises);
            var fleeOk = TryGetReaction(801, out var sFlee) && sFlee.State == PedCrowdReactionState.SprintFlee
                && sFlee.SpeedMps >= 3.8f && sFlee.TorsoLeanRad >= 0.22f && MathF.Sin(sFlee.YawRad) < -0.5f;

            zombies.Clear(); noises.Clear();
            for (var i = 0; i < 65; i++) Update(0.10f, peds, zombies, noises);
            var recoveredOk = TryGetReaction(801, out var sRec) && sRec.State == PedCrowdReactionState.CalmStroll;

            Reset(); _clockSec = savedClock;
            return calmOk && startledOk && fleeOk && recoveredOk;
        }

        private void SyncPedSlot(ref PedSlot s, WorldSimPedDto ped, float dt, IReadOnlyList<GameSimZombieDto> zombies, IReadOnlyList<OutbreakNoiseEventDto> noises)
        {
            if (!s.Active) InitSlot(ref s, ped);
            s.X = ped.X; s.Z = ped.Z; s.LastSeenClock = _clockSec; s.PrevYawRad = s.YawRad;
            if (s.ChatCooldownSec > 0f) s.ChatCooldownSec = MathF.Max(0f, s.ChatCooldownSec - dt);

            var hasThreat = FindNearestThreat(ped.X, ped.Z, zombies, noises, out var tx, out var tz, out var tDist) || ped.Fleeing;
            if (hasThreat) { s.ThreatX = tx; s.ThreatZ = tz; s.ThreatDistM = tDist; }

            if (s.State == PedCrowdReactionState.CalmStroll) StepCalm(ref s, ped, dt, hasThreat);
            else if (s.State == PedCrowdReactionState.StartledLook) StepStartled(ref s, dt, hasThreat);
            else StepSprintFlee(ref s, dt, hasThreat);

            s.BankRollRad = GodotRealisticMovementHabits.ComputeTurnBankAngle(
                GodotRealisticMovementHabits.WrapAnglePi(s.YawRad - s.PrevYawRad) / dt, s.SpeedMps, 0.14f);
        }

        private void InitSlot(ref PedSlot s, WorldSimPedDto ped)
        {
            s.Active = true; s.PedId = ped.Id; s.ChatPartnerId = 0;
            s.State = PedCrowdReactionState.CalmStroll; s.Habit = PedestrianHabitState.WalkErrand;
            s.YawRad = s.PrevYawRad = ped.Yaw;
            s.SpeedVar = 0.82f + GodotRealisticMovementHabits.Hash01(ped.Id * 37 + 11) * 0.36f;
            s.StartleDelaySec = 0.15f + GodotRealisticMovementHabits.Hash01(ped.Id * 59 + 7) * 0.30f;
            s.SpeedMps = CalmSpeedMps * s.SpeedVar * _todSpeedMul;
            s.TorsoLeanRad = 0.03f; s.DistToSidewalkM = 0f;
            s.SidewalkLanePhase = (ped.Id * 0.73f) % Mathf.Tau;
            s.HabitTimerSec = 1.6f + GodotRealisticMovementHabits.Hash01(ped.Id * 83 + 19) * 3.0f;
        }

        private void StepCalm(ref PedSlot s, WorldSimPedDto ped, float dt, bool hasThreat)
        {
            if (hasThreat)
            {
                s.State = PedCrowdReactionState.StartledLook; s.Habit = PedestrianHabitState.PanicFleeToCover;
                s.StateTimerSec = 0f; s.ChatPartnerId = 0; s.SpeedMps = 0.15f; s.TorsoLeanRad = -0.08f;
                s.YawRad = GodotRealisticMovementHabits.StepSmoothYaw(s.YawRad, MathF.Atan2(s.ThreatX - s.X, s.ThreatZ - s.Z), 12f, dt);
                return;
            }
            if (s.Habit == PedestrianHabitState.SocialPairChat) { StepSocialChat(ref s, dt); return; }
            if (s.Habit == PedestrianHabitState.PauseWindowShop || s.Habit == PedestrianHabitState.CheckSurroundings) { StepPauseHabit(ref s, dt); return; }

            s.Habit = s.YieldMag > 0.12f ? PedestrianHabitState.PersonalSpaceYield : PedestrianHabitState.WalkErrand;
            var targetYaw = ApplySidewalkBias(ref s, ped.Yaw, dt);
            s.SidewalkLanePhase += dt * (1.6f * s.SpeedVar);
            s.YawRad = GodotRealisticMovementHabits.StepSmoothYaw(s.YawRad, targetYaw, 3.2f, dt);

            var baseSpd = ped.Speed > 0.1f ? ped.Speed : CalmSpeedMps;
            s.SpeedMps = Mathf.Lerp(s.SpeedMps, MathF.Max(0.35f, baseSpd * s.SpeedVar * _todSpeedMul), Math.Min(1f, dt * 3.8f));
            s.TorsoLeanRad = Mathf.Lerp(s.TorsoLeanRad, 0.03f, Math.Min(1f, dt * 5f));
            if ((s.HabitTimerSec -= dt) <= 0f) TryStartCalmPause(ref s);
        }

        private void StepPauseHabit(ref PedSlot s, float dt)
        {
            s.HabitTimerSec -= dt;
            s.SpeedMps = Mathf.Lerp(s.SpeedMps, 0f, Math.Min(1f, dt * 5.2f));
            s.TorsoLeanRad = Mathf.Lerp(s.TorsoLeanRad, 0.01f, Math.Min(1f, dt * 6f));
            var scan = s.Habit == PedestrianHabitState.CheckSurroundings
                ? MathF.Sin(_clockSec * 1.4f + s.SidewalkLanePhase) * 0.55f : MathF.Sin(_clockSec * 0.6f + s.SidewalkLanePhase) * 0.18f;
            s.YawRad = GodotRealisticMovementHabits.StepSmoothYaw(s.YawRad, s.LookTargetYaw + scan, 2.6f, dt);
            if (s.HabitTimerSec > 0f) return;
            s.Habit = PedestrianHabitState.WalkErrand;
            s.HabitTimerSec = 5.0f + GodotRealisticMovementHabits.Hash01(s.PedId * 29 + (int)(_clockSec * 10f)) * 5.5f;
        }

        private void StepSocialChat(ref PedSlot s, float dt)
        {
            s.HabitTimerSec -= dt;
            s.SpeedMps = Mathf.Lerp(s.SpeedMps, 0f, Math.Min(1f, dt * 5.5f));
            s.TorsoLeanRad = Mathf.Lerp(s.TorsoLeanRad, 0.02f, Math.Min(1f, dt * 6f));
            s.YawRad = GodotRealisticMovementHabits.StepSmoothYaw(s.YawRad, s.LookTargetYaw, 3.0f, dt);
            if (s.HabitTimerSec > 0f) return;
            s.Habit = PedestrianHabitState.WalkErrand; s.ChatPartnerId = 0; s.ChatCooldownSec = 9.0f; s.HabitTimerSec = 4.5f;
        }

        private void TryStartCalmPause(ref PedSlot s)
        {
            var roll = GodotRealisticMovementHabits.Hash01(s.PedId * 71 + (int)(_clockSec * 7f));
            if (roll > Math.Clamp(_todPauseProb * 1.65f, 0.15f, 0.88f)) { s.HabitTimerSec = 3.2f; return; }
            var windowShop = _timeBand == TimeOfDayActivityBand.MiddayBrowse || (roll < _todPauseProb * 0.55f);
            s.Habit = windowShop ? PedestrianHabitState.PauseWindowShop : PedestrianHabitState.CheckSurroundings;
            s.HabitTimerSec = 2.0f + GodotRealisticMovementHabits.Hash01(s.PedId * 97 + 3) * 3.0f;
            s.LookTargetYaw = FindNearestCoverYaw(s.X, s.Z, s.YawRad + ((s.PedId & 1) == 0 ? 1.15f : -1.15f));
        }

        private float ApplySidewalkBias(ref PedSlot s, float simYaw, float dt)
        {
            if (_sidewalkCount <= 0)
            {
                s.SidewalkPullX = Mathf.Lerp(s.SidewalkPullX, 0f, Math.Min(1f, dt * 4f));
                s.SidewalkPullZ = Mathf.Lerp(s.SidewalkPullZ, 0f, Math.Min(1f, dt * 4f));
                return simYaw;
            }
            float dirX = MathF.Sin(simYaw), dirZ = MathF.Cos(simYaw);
            if (!GodotRealisticMovementHabits.ComputeSidewalkAffinity(
                s.X, s.Z, dirX, dirZ, _sidewalks, _sidewalkCount,
                out var pullX, out var pullZ, out var alongX, out var alongZ, out var dist)) return simYaw;

            s.DistToSidewalkM = dist;
            var pullScale = Math.Clamp(dist * 0.32f, 0f, 1.35f);
            s.SidewalkPullX = Mathf.Lerp(s.SidewalkPullX, pullX * pullScale, Math.Min(1f, dt * 4.5f));
            s.SidewalkPullZ = Mathf.Lerp(s.SidewalkPullZ, pullZ * pullScale, Math.Min(1f, dt * 4.5f));
            float blendX = dirX * 0.35f + alongX * 0.65f + pullX * 0.40f, blendZ = dirZ * 0.35f + alongZ * 0.65f + pullZ * 0.40f;
            return blendX * blendX + blendZ * blendZ > 1e-4f ? MathF.Atan2(blendX, blendZ) : simYaw;
        }

        private static void StepStartled(ref PedSlot s, float dt, bool hasThreat)
        {
            s.StateTimerSec += dt;
            s.YawRad = GodotRealisticMovementHabits.StepSmoothYaw(s.YawRad, MathF.Atan2(s.ThreatX - s.X, s.ThreatZ - s.Z), 10.5f, dt);
            s.SpeedMps = Mathf.Lerp(s.SpeedMps, 0.08f, Math.Min(1f, dt * 9f));
            s.TorsoLeanRad = Mathf.Lerp(s.TorsoLeanRad, -0.09f, Math.Min(1f, dt * 10f));
            if (s.StateTimerSec < s.StartleDelaySec) return;
            s.State = hasThreat ? PedCrowdReactionState.SprintFlee : PedCrowdReactionState.CalmStroll;
            s.Habit = hasThreat ? PedestrianHabitState.PanicFleeToCover : PedestrianHabitState.WalkErrand;
            s.StateTimerSec = 0f;
        }

        private void StepSprintFlee(ref PedSlot s, float dt, bool hasThreat)
        {
            float awayX = s.X - s.ThreatX, awayZ = s.Z - s.ThreatZ;
            var fleeYaw = (awayX * awayX + awayZ * awayZ) > 1e-4f ? MathF.Atan2(awayX, awayZ) : s.YawRad;
            if (TryFindSafeCoverDirection(s.X, s.Z, awayX, awayZ, out var covX, out var covZ)) fleeYaw = MathF.Atan2(covX, covZ);

            s.YawRad = GodotRealisticMovementHabits.StepSmoothYaw(s.YawRad, fleeYaw, 8.8f, dt);
            var fleeSpeed = SprintFleeSpeedMps * (0.92f + (s.SpeedVar - 0.82f) * 0.44f);
            s.SpeedMps = Mathf.Lerp(s.SpeedMps, fleeSpeed, Math.Min(1f, dt * 7f));
            s.TorsoLeanRad = Mathf.Lerp(s.TorsoLeanRad, 0.29f, Math.Min(1f, dt * 8f));
            s.SidewalkLanePhase += dt * 7.5f;
            s.SidewalkPullX = Mathf.Lerp(s.SidewalkPullX, 0f, Math.Min(1f, dt * 5f));
            s.SidewalkPullZ = Mathf.Lerp(s.SidewalkPullZ, 0f, Math.Min(1f, dt * 5f));

            if (hasThreat) s.StateTimerSec = 0f;
            else if ((s.StateTimerSec += dt) >= CalmRecoverySec)
            { s.State = PedCrowdReactionState.CalmStroll; s.Habit = PedestrianHabitState.WalkErrand; s.StateTimerSec = 0f; }
        }

        private void ResolveSocialPairsAndYield(float dt)
        {
            var blend = Math.Min(1f, dt * 5.5f);
            for (var i = 0; i < _slots.Length; i++)
                if (_slots[i].Active && _slots[i].State == PedCrowdReactionState.CalmStroll) ComputeSlotYieldAndSocial(i, blend);
        }

        private void ComputeSlotYieldAndSocial(int idx, float blend)
        {
            ref var a = ref _slots[idx];
            float yx = 0f, yz = 0f;
            if (_obstacleCount > 0 && GodotRealisticMovementHabits.ComputeObstacleAvoidance2D(
                a.X, a.Z, MathF.Sin(a.YawRad), MathF.Cos(a.YawRad), _obstacles, _obstacleCount, 0.42f, out var ox, out var oz))
            { yx += ox * 0.85f; yz += oz * 0.85f; }

            for (var j = 0; j < _slots.Length; j++)
            {
                if (j == idx || !_slots[j].Active || _slots[j].State != PedCrowdReactionState.CalmStroll) continue;
                float dx = a.X - _slots[j].X, dz = a.Z - _slots[j].Z, d2 = dx * dx + dz * dz;
                if (d2 > 3.24f) continue;

                if (d2 >= 1.69f && _todSocialProb >= 0.20f && a.ChatCooldownSec <= 0f && _slots[j].ChatCooldownSec <= 0f
                    && a.Habit != PedestrianHabitState.SocialPairChat && _slots[j].Habit != PedestrianHabitState.SocialPairChat
                    && a.SpeedMps < 1.15f && _slots[j].SpeedMps < 1.15f)
                { StartSocialPair(ref a, ref _slots[j]); continue; }

                if (d2 < 1.69f && d2 > 1e-4f)
                { var d = MathF.Sqrt(d2); var push = (1.30f - d) * 0.72f; yx += (dx / d) * push; yz += (dz / d) * push; }
            }

            a.YieldX = Mathf.Lerp(a.YieldX, Math.Clamp(yx, -0.95f, 0.95f), blend);
            a.YieldZ = Mathf.Lerp(a.YieldZ, Math.Clamp(yz, -0.95f, 0.95f), blend);
            a.YieldMag = MathF.Sqrt(a.YieldX * a.YieldX + a.YieldZ * a.YieldZ);
            if (a.YieldMag > 0.14f && a.Habit == PedestrianHabitState.WalkErrand) a.Habit = PedestrianHabitState.PersonalSpaceYield;
        }

        private static void StartSocialPair(ref PedSlot a, ref PedSlot b)
        {
            var dur = 2.6f + GodotRealisticMovementHabits.Hash01(a.PedId * 19 + b.PedId * 7) * 1.8f;
            a.Habit = b.Habit = PedestrianHabitState.SocialPairChat; a.HabitTimerSec = b.HabitTimerSec = dur;
            a.ChatPartnerId = b.PedId; b.ChatPartnerId = a.PedId;
            a.LookTargetYaw = MathF.Atan2(b.X - a.X, b.Z - a.Z); b.LookTargetYaw = MathF.Atan2(a.X - b.X, a.Z - b.Z);
        }

        private float FindNearestCoverYaw(float x, float z, float fallbackYaw)
        {
            var bestSq = 18f * 18f; var bestYaw = fallbackYaw;
            for (var i = 0; i < _coverAnchorCount; i++)
            {
                float dx = _coverAnchors[i].X - x, dz = _coverAnchors[i].Y - z, d2 = dx * dx + dz * dz;
                if (d2 < bestSq && d2 > 0.5f) { bestSq = d2; bestYaw = MathF.Atan2(dx, dz); }
            }
            return bestYaw;
        }

        private bool TryFindSafeCoverDirection(float x, float z, float awayX, float awayZ, out float dirX, out float dirZ)
        {
            dirX = awayX; dirZ = awayZ;
            if (_coverAnchorCount <= 0) return false;
            var awayLen = MathF.Sqrt(awayX * awayX + awayZ * awayZ);
            if (awayLen < 1e-4f) return false;
            float ax = awayX / awayLen, az = awayZ / awayLen, bestScore = -1f;
            for (var i = 0; i < _coverAnchorCount; i++)
            {
                float dx = _coverAnchors[i].X - x, dz = _coverAnchors[i].Y - z, d2 = dx * dx + dz * dz;
                if (d2 < 4f || d2 > 28f * 28f) continue;
                var d = MathF.Sqrt(d2); var align = (dx / d) * ax + (dz / d) * az;
                if (align < 0.35f) continue;
                var score = align - d * 0.015f;
                if (score > bestScore) { bestScore = score; dirX = dx / d; dirZ = dz / d; }
            }
            return bestScore > 0f;
        }

        private static bool FindNearestThreat(
            float px, float pz, IReadOnlyList<GameSimZombieDto> zombies, IReadOnlyList<OutbreakNoiseEventDto> noises,
            out float tx, out float tz, out float bestDist)
        {
            tx = px + 1f; tz = pz; bestDist = float.MaxValue;
            var zRadSq = ZombieThreatRadiusM * ZombieThreatRadiusM;
            if (zombies != null)
                for (var i = 0; i < zombies.Count; i++)
                {
                    float dx = zombies[i].X - px, dz = zombies[i].Z - pz, d2 = dx * dx + dz * dz;
                    if (d2 > zRadSq) continue;
                    var d = MathF.Sqrt(d2); if (d < bestDist) { bestDist = d; tx = zombies[i].X; tz = zombies[i].Z; }
                }
            if (noises != null)
                for (var i = 0; i < noises.Count; i++)
                {
                    var n = noises[i]; if (n.AgeSec > 3.5f || n.Decibels < 85f) continue;
                    var r = Math.Clamp(n.RadiusMeters * 0.55f, 24f, 95f);
                    float dx = n.X - px, dz = n.Z - pz, d2 = dx * dx + dz * dz;
                    if (d2 > r * r) continue;
                    var d = MathF.Sqrt(d2); if (d < bestDist) { bestDist = d; tx = n.X; tz = n.Z; }
                }
            return bestDist < float.MaxValue;
        }

        private int AcquireSlot(int pedId)
        {
            var free = -1;
            for (var i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Active && _slots[i].PedId == pedId) return i;
                if (free < 0 && !_slots[i].Active) free = i;
            }
            return free >= 0 ? free : (Math.Abs(pedId) % _slots.Length);
        }

        private void PruneStaleAndRecount()
        {
            int tracked = 0, calm = 0, startled = 0, fleeing = 0;
            for (var i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active) continue;
                if (_clockSec - _slots[i].LastSeenClock > 2.5f) { _slots[i].Active = false; continue; }
                tracked++;
                if (_slots[i].State == PedCrowdReactionState.SprintFlee) fleeing++;
                else if (_slots[i].State == PedCrowdReactionState.StartledLook) startled++;
                else calm++;
            }
            TrackedCount = tracked; CalmCount = calm; StartledCount = startled; FleeingCount = fleeing;
        }
    }
}
