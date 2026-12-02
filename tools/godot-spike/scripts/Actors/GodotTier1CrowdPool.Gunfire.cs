// GodotTier1CrowdPool.Gunfire.cs — W11-C3 (#213026): civilian gunshot panic & bullet-hit reactions.
// NotifyGunshot flees every living civilian within radius for 10s (sprint away, scattered); TryHitCivilian
// rays the crowd, downs the victim and panics witnesses. State is render-side, applied in WritePeds.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTier1CrowdPool
    {
        private const float CivFleeSeconds = 10f;
        private const float CivDownSeconds = 6f;
        private const float CivSprintMps = 4.8f;
        private const float CivMaxFleeOffsetM = 22f;
        private const float CivWitnessRadiusM = 45f;
        private const float CivHitRadiusM = 0.55f;
        private const float CivChestY = 1.0f;
        private static readonly Color CivFleeTint = new(0.95f, 0.30f, 0.52f, 1f);
        private static readonly Color CivDownTint = new(0.46f, 0.12f, 0.12f, 1f);

        private readonly struct CivSample
        {
            public readonly int Id;
            public readonly float X, Y, Z;
            public CivSample(int id, float x, float y, float z) { Id = id; X = x; Y = y; Z = z; }
        }

        private sealed class CivPanic { public float FleeStart, FleeUntil, DownUntil, FleeYaw; }

        private readonly CivSample[] _civSamples = new CivSample[MaxTier1Peds];
        private int _civSampleCount;
        private float _civClockSec = -1f;
        private readonly Dictionary<int, CivPanic> _civPanic = new(192);

        public int PanickedCivilianCount { get; private set; }

        // Test hook: register a civilian without a full WritePeds frame.
        public void DebugRegisterCivilian(int id, float x, float y, float z, float timeSec) => RegisterCivSample(id, x, y, z, timeSec);

        private void RegisterCivSample(int id, float x, float y, float z, float timeSec)
        {
            if (timeSec != _civClockSec) { _civSampleCount = 0; _civClockSec = timeSec; }
            if (_civSampleCount < _civSamples.Length) _civSamples[_civSampleCount++] = new CivSample(id, x, y, z);
        }

        // Called per pedestrian from WritePeds: registers the live position and, when panicked, overrides
        // facing/speed/tint and leads the civilian sprinting away from the threat (downed civilians stay put).
        private void ApplyCivilianGunfirePanic(int id, ref float wx, ref float wz, float wy, ref float yaw, ref float spd, ref Color col, float timeSec)
        {
            RegisterCivSample(id, wx, wy, wz, timeSec);
            if (!_civPanic.TryGetValue(id, out var st)) return;
            if (st.DownUntil > timeSec) { spd = 0f; yaw = st.FleeYaw; col = CivDownTint; return; }
            if (st.FleeUntil <= timeSec) return;
            var ax = MathF.Sin(st.FleeYaw);
            var az = MathF.Cos(st.FleeYaw);
            var mag = MathF.Min(CivMaxFleeOffsetM, CivSprintMps * MathF.Max(0f, timeSec - st.FleeStart));
            wx += ax * mag; wz += az * mag;
            yaw = st.FleeYaw; spd = CivSprintMps; col = CivFleeTint;
        }

        public void NotifyGunshot(Vector3 origin, float radiusM = 38f)
        {
            var rSq = radiusM * radiusM;
            var now = _civClockSec;
            var panicked = 0;
            for (var i = 0; i < _civSampleCount; i++)
            {
                var c = _civSamples[i];
                var dx = c.X - origin.X;
                var dz = c.Z - origin.Z;
                if (dx * dx + dz * dz > rSq) continue;
                PanicCivilian(c.Id, dx, dz, now);
                panicked++;
            }
            PanickedCivilianCount = panicked;
        }

        public bool TryHitCivilian(Vector3 rayOrigin, Vector3 rayDir, float rangeM, out Vector3 hitPos, out int civId)
        {
            hitPos = Vector3.Zero; civId = -1;
            var dir = rayDir.LengthSquared() > 1e-6f ? rayDir.Normalized() : Vector3.Forward;
            var bestT = float.MaxValue;
            for (var i = 0; i < _civSampleCount; i++)
            {
                var c = _civSamples[i];
                var chest = new Vector3(c.X, c.Y + CivChestY, c.Z);
                var t = (chest - rayOrigin).Dot(dir);
                if (t < 0f || t > rangeM || t >= bestT) continue;
                if ((rayOrigin + dir * t).DistanceSquaredTo(chest) > CivHitRadiusM * CivHitRadiusM) continue;
                bestT = t; civId = c.Id; hitPos = chest;
            }
            if (civId < 0) return false;
            var now = _civClockSec;
            if (!_civPanic.TryGetValue(civId, out var st)) { st = new CivPanic(); _civPanic[civId] = st; }
            st.DownUntil = now + CivDownSeconds; st.FleeStart = now; st.FleeUntil = now + CivFleeSeconds;
            NotifyGunshot(hitPos, CivWitnessRadiusM);
            return true;
        }

        private void PanicCivilian(int id, float awayX, float awayZ, float now)
        {
            if (_civPanic.Count > 512) _civPanic.Clear();
            if (!_civPanic.TryGetValue(id, out var st)) { st = new CivPanic(); _civPanic[id] = st; }
            var scatter = (((id * 374761393) & 0xFFFF) / 65535f - 0.5f) * 0.7f;
            var baseYaw = (awayX * awayX + awayZ * awayZ) > 1e-6f ? MathF.Atan2(awayX, awayZ) : st.FleeYaw;
            st.FleeStart = now; st.FleeUntil = now + CivFleeSeconds; st.FleeYaw = baseYaw + scatter;
        }

        public bool IsCivilianFleeing(int id) => _civPanic.TryGetValue(id, out var st) && st.FleeUntil > _civClockSec;
        public bool IsCivilianDowned(int id) => _civPanic.TryGetValue(id, out var st) && st.DownUntil > _civClockSec;
    }
}
