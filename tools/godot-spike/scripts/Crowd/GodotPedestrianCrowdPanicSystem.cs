// GodotPedestrianCrowdPanicSystem.cs — Lane A17: Zero-GC ambient pedestrian sidewalk crowd
// panic-flee state machine (CalmStroll -> StartledLook -> SprintFlee with forward torso lean)
// reacting to nearby zombies and acoustic gunfire/noise impulses.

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

    public sealed class GodotPedestrianCrowdPanicSystem
    {
        public const int MaxTrackedPeds = 64;
        public const float ZombieThreatRadiusM = 18f;
        public const float StartleDurationSec = 0.45f;
        public const float CalmRecoverySec = 5.5f;
        public const float CalmSpeedMps = 1.25f;
        public const float SprintFleeSpeedMps = 4.45f;

        private struct PedSlot
        {
            public bool Active;
            public int PedId;
            public PedCrowdReactionState State;
            public float X, Z;
            public float YawRad;
            public float SpeedMps;
            public float TorsoLeanRad;
            public float StateTimerSec;
            public float ThreatX, ThreatZ;
            public float ThreatDistM;
            public float SidewalkLanePhase;
            public float LastSeenClock;
        }

        private readonly PedSlot[] _slots = new PedSlot[MaxTrackedPeds];
        private float _clockSec;

        public int TrackedCount { get; private set; }
        public int CalmCount { get; private set; }
        public int StartledCount { get; private set; }
        public int FleeingCount { get; private set; }

        public void Reset()
        {
            Array.Clear(_slots, 0, _slots.Length);
            _clockSec = 0f;
            TrackedCount = CalmCount = StartledCount = FleeingCount = 0;
        }

        public void Update(
            float dt,
            IReadOnlyList<WorldSimPedDto> peds,
            IReadOnlyList<GameSimZombieDto> zombies,
            IReadOnlyList<OutbreakNoiseEventDto> noiseEvents)
        {
            if (dt <= 0f) return;
            var stepDt = Math.Clamp(dt, 0.005f, 0.12f);
            _clockSec += stepDt;

            if (peds != null)
            {
                var limit = Math.Min(peds.Count, MaxTrackedPeds);
                for (var i = 0; i < limit; i++)
                {
                    var p = peds[i];
                    var slotIdx = AcquireSlot(p.Id);
                    SyncPedSlot(ref _slots[slotIdx], p, stepDt, zombies, noiseEvents);
                }
            }

            PruneStaleAndRecount();
        }

        public bool TryGetReaction(int pedId, out PedCrowdReactionSnapshot snap)
        {
            for (var i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active || _slots[i].PedId != pedId) continue;
                var s = _slots[i];
                var lateral = MathF.Sin(s.SidewalkLanePhase) * (s.State == PedCrowdReactionState.CalmStroll ? 0.14f : 0.04f);
                snap = new PedCrowdReactionSnapshot(
                    s.PedId, s.State, s.YawRad, s.SpeedMps, s.TorsoLeanRad, s.ThreatDistM,
                    MathF.Cos(s.YawRad) * lateral, -MathF.Sin(s.YawRad) * lateral);
                return true;
            }
            snap = default;
            return false;
        }

        public bool RunSelfTest(Vector2 anchorXZ)
        {
            var savedClock = _clockSec;
            Reset();

            var peds = new List<WorldSimPedDto>(2)
            {
                new() { Id = 801, X = anchorXZ.X, Z = anchorXZ.Y, Yaw = 0f, Speed = CalmSpeedMps },
                new() { Id = 802, X = anchorXZ.X + 45f, Z = anchorXZ.Y + 45f, Yaw = 1.5f, Speed = CalmSpeedMps }
            };
            var zombies = new List<GameSimZombieDto>(1);
            var noises = new List<OutbreakNoiseEventDto>(1);

            // 1. Calm sidewalk stroll baseline (no nearby threats).
            Update(0.10f, peds, zombies, noises);
            var calmOk = TryGetReaction(801, out var sCalm)
                && sCalm.State == PedCrowdReactionState.CalmStroll
                && sCalm.TorsoLeanRad < 0.08f && CalmCount == 2;

            // 2. Sudden gunshot + zombie threat triggers StartledLook facing threat.
            zombies.Add(new GameSimZombieDto { Id = 901, X = anchorXZ.X + 8f, Z = anchorXZ.Y });
            noises.Add(new OutbreakNoiseEventDto { Id = 1, X = anchorXZ.X + 8f, Z = anchorXZ.Y, Decibels = 122f, RadiusMeters = 120f, AgeSec = 0.2f });
            Update(0.10f, peds, zombies, noises);
            var startledOk = TryGetReaction(801, out var sStartle)
                && sStartle.State == PedCrowdReactionState.StartledLook
                && sStartle.TorsoLeanRad < 0f;

            // 3. Past StartleDurationSec -> transitions into SprintFlee away from threat with forward torso lean.
            for (var i = 0; i < 10; i++) Update(0.10f, peds, zombies, noises);
            var fleeOk = TryGetReaction(801, out var sFlee)
                && sFlee.State == PedCrowdReactionState.SprintFlee
                && sFlee.SpeedMps >= 3.8f
                && sFlee.TorsoLeanRad >= 0.22f
                && MathF.Sin(sFlee.YawRad) < -0.5f; // threat is at +X so fleeing direction points -X!

            // 4. Clear threats and step past CalmRecoverySec -> recovers cleanly to CalmStroll.
            zombies.Clear(); noises.Clear();
            for (var i = 0; i < 65; i++) Update(0.10f, peds, zombies, noises);
            var recoveredOk = TryGetReaction(801, out var sRec) && sRec.State == PedCrowdReactionState.CalmStroll;

            Reset();
            _clockSec = savedClock;
            return calmOk && startledOk && fleeOk && recoveredOk;
        }

        private void SyncPedSlot(
            ref PedSlot s, WorldSimPedDto ped, float dt,
            IReadOnlyList<GameSimZombieDto> zombies, IReadOnlyList<OutbreakNoiseEventDto> noises)
        {
            if (!s.Active)
            {
                s.Active = true;
                s.PedId = ped.Id;
                s.State = PedCrowdReactionState.CalmStroll;
                s.YawRad = ped.Yaw;
                s.SpeedMps = CalmSpeedMps;
                s.TorsoLeanRad = 0.03f;
                s.SidewalkLanePhase = (ped.Id * 0.73f) % Mathf.Tau;
            }
            s.X = ped.X; s.Z = ped.Z; s.LastSeenClock = _clockSec;

            var hasThreat = FindNearestThreat(ped.X, ped.Z, zombies, noises, out var tx, out var tz, out var tDist) || ped.Fleeing;
            if (hasThreat) { s.ThreatX = tx; s.ThreatZ = tz; s.ThreatDistM = tDist; }

            if (s.State == PedCrowdReactionState.CalmStroll)
            {
                StepCalm(ref s, ped, dt, hasThreat);
                return;
            }
            if (s.State == PedCrowdReactionState.StartledLook)
            {
                StepStartled(ref s, dt, hasThreat);
                return;
            }
            StepSprintFlee(ref s, dt, hasThreat);
        }

        private static void StepCalm(ref PedSlot s, WorldSimPedDto ped, float dt, bool hasThreat)
        {
            if (hasThreat)
            {
                s.State = PedCrowdReactionState.StartledLook;
                s.StateTimerSec = 0f;
                s.SpeedMps = 0.15f;
                s.TorsoLeanRad = -0.08f;
                s.YawRad = MathF.Atan2(s.ThreatX - s.X, s.ThreatZ - s.Z);
                return;
            }
            s.SidewalkLanePhase += dt * 1.8f;
            s.YawRad = LerpAngle(s.YawRad, ped.Yaw, Math.Min(1f, dt * 4f));
            s.SpeedMps = Mathf.Lerp(s.SpeedMps, MathF.Max(0.4f, ped.Speed > 0.1f ? ped.Speed : CalmSpeedMps), Math.Min(1f, dt * 5f));
            s.TorsoLeanRad = Mathf.Lerp(s.TorsoLeanRad, 0.03f, Math.Min(1f, dt * 6f));
        }

        private static void StepStartled(ref PedSlot s, float dt, bool hasThreat)
        {
            s.StateTimerSec += dt;
            s.YawRad = LerpAngle(s.YawRad, MathF.Atan2(s.ThreatX - s.X, s.ThreatZ - s.Z), Math.Min(1f, dt * 12f));
            s.SpeedMps = 0.10f;
            s.TorsoLeanRad = Mathf.Lerp(s.TorsoLeanRad, -0.09f, Math.Min(1f, dt * 10f));
            if (s.StateTimerSec >= StartleDurationSec)
            {
                s.State = hasThreat ? PedCrowdReactionState.SprintFlee : PedCrowdReactionState.CalmStroll;
                s.StateTimerSec = 0f;
            }
        }

        private static void StepSprintFlee(ref PedSlot s, float dt, bool hasThreat)
        {
            var awayX = s.X - s.ThreatX;
            var awayZ = s.Z - s.ThreatZ;
            var fleeYaw = (awayX * awayX + awayZ * awayZ) > 1e-4f ? MathF.Atan2(awayX, awayZ) : s.YawRad;
            s.YawRad = LerpAngle(s.YawRad, fleeYaw, Math.Min(1f, dt * 9f));
            s.SpeedMps = Mathf.Lerp(s.SpeedMps, SprintFleeSpeedMps, Math.Min(1f, dt * 7f));
            s.TorsoLeanRad = Mathf.Lerp(s.TorsoLeanRad, 0.29f, Math.Min(1f, dt * 8f));
            s.SidewalkLanePhase += dt * 7.5f;

            if (hasThreat) s.StateTimerSec = 0f;
            else
            {
                s.StateTimerSec += dt;
                if (s.StateTimerSec >= CalmRecoverySec)
                {
                    s.State = PedCrowdReactionState.CalmStroll;
                    s.StateTimerSec = 0f;
                }
            }
        }

        private static bool FindNearestThreat(
            float px, float pz,
            IReadOnlyList<GameSimZombieDto> zombies, IReadOnlyList<OutbreakNoiseEventDto> noises,
            out float tx, out float tz, out float bestDist)
        {
            tx = px + 1f; tz = pz; bestDist = float.MaxValue;
            var zRadSq = ZombieThreatRadiusM * ZombieThreatRadiusM;

            if (zombies != null)
            {
                for (var i = 0; i < zombies.Count; i++)
                {
                    var dx = zombies[i].X - px; var dz = zombies[i].Z - pz;
                    var d2 = dx * dx + dz * dz;
                    if (d2 > zRadSq) continue;
                    var d = MathF.Sqrt(d2);
                    if (d < bestDist) { bestDist = d; tx = zombies[i].X; tz = zombies[i].Z; }
                }
            }

            if (noises != null)
            {
                for (var i = 0; i < noises.Count; i++)
                {
                    var n = noises[i];
                    if (n.AgeSec > 3.5f || n.Decibels < 85f) continue;
                    var r = Math.Clamp(n.RadiusMeters * 0.55f, 24f, 95f);
                    var dx = n.X - px; var dz = n.Z - pz;
                    var d2 = dx * dx + dz * dz;
                    if (d2 > r * r) continue;
                    var d = MathF.Sqrt(d2);
                    if (d < bestDist) { bestDist = d; tx = n.X; tz = n.Z; }
                }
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

        private static float LerpAngle(float a, float b, float t)
        {
            var diff = (b - a + Mathf.Pi) % Mathf.Tau;
            if (diff < 0f) diff += Mathf.Tau;
            return a + (diff - Mathf.Pi) * t;
        }
    }
}
