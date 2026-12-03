// GodotFootstepAcoustics.cs — Lane L18 zero-allocation 5-surface footstep classifier
// (Asphalt, Grass/Dirt, Wood/Interior, Wet/Puddle, Gravel) + subtle pitch/volume jitter (0.93-1.07)
// scaled by Crouch vs Walk vs Sprint gait.

using System;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public enum FootstepSurface
    {
        Asphalt = 0,
        GrassDirt = 1,
        WoodInterior = 2,
        WetPuddle = 3,
        Gravel = 4
    }

    public enum FootstepGait
    {
        Crouch = 0,
        Walk = 1,
        Sprint = 2
    }

    public readonly struct FootstepAcousticSample
    {
        public readonly FootstepSurface Surface;
        public readonly FootstepGait Gait;
        public readonly string BankKey;
        public readonly string FallbackCueKey;
        public readonly float PitchJitter;
        public readonly float VolumeJitterMul;
        public readonly float EffectivePitch;
        public readonly float EffectiveVolumeDb;
        public readonly float MaxDistanceM;
        public readonly float CadenceSec;

        public FootstepAcousticSample(
            FootstepSurface surface, FootstepGait gait, string bankKey, string fallbackCueKey,
            float pitchJitter, float volumeJitterMul, float effectivePitch,
            float effectiveVolumeDb, float maxDistanceM, float cadenceSec)
        {
            Surface = surface;
            Gait = gait;
            BankKey = bankKey;
            FallbackCueKey = fallbackCueKey;
            PitchJitter = pitchJitter;
            VolumeJitterMul = volumeJitterMul;
            EffectivePitch = effectivePitch;
            EffectiveVolumeDb = effectiveVolumeDb;
            MaxDistanceM = maxDistanceM;
            CadenceSec = cadenceSec;
        }
    }

    public static class GodotFootstepAcoustics
    {
        public const int SurfaceCount = 5;
        public const float JitterMin = 0.93f;
        public const float JitterMax = 1.07f;
        private const float ShoulderExtraWidthM = 2.2f;

        public static FootstepSurface ClassifySurface(
            LoadedWorldSimScene scene, Vector3 pos, bool isIndoors, WeatherPreset weather)
        {
            if (isIndoors) return FootstepSurface.WoodInterior;
            if (pos.Y < -0.15f) return FootstepSurface.WetPuddle;
            if (weather == WeatherPreset.Storm && IsStormPuddlePatch(pos.X, pos.Z))
                return FootstepSurface.WetPuddle;

            return ClassifyDrySurface(scene, pos.X, pos.Z);
        }

        internal static FootstepSurface ClassifyDrySurface(LoadedWorldSimScene scene, float x, float z)
        {
            var roadClass = SampleRoadSurfaceZeroAlloc(scene, x, z);
            if (roadClass == 1) return FootstepSurface.Asphalt;
            if (roadClass == 2) return FootstepSurface.Gravel;
            return FootstepSurface.GrassDirt;
        }

        public static FootstepGait ClassifyGait(PlayerStance? stance, float speedMps)
        {
            if (stance.HasValue)
            {
                return stance.Value switch
                {
                    PlayerStance.Crouched => FootstepGait.Crouch,
                    PlayerStance.Sprinting => FootstepGait.Sprint,
                    _ => speedMps > 5.4f ? FootstepGait.Sprint : FootstepGait.Walk
                };
            }
            if (speedMps > 5.4f) return FootstepGait.Sprint;
            if (speedMps < 2.2f) return FootstepGait.Crouch;
            return FootstepGait.Walk;
        }

        public static string GetBankKey(FootstepSurface surface) => surface switch
        {
            FootstepSurface.Asphalt => "Footstep.Asphalt",
            FootstepSurface.GrassDirt => "Footstep.Grass",
            FootstepSurface.WoodInterior => "Footstep.Wood",
            FootstepSurface.WetPuddle => "Footstep.Water",
            _ => "Footstep.Gravel"
        };

        public static string GetFallbackCueKey(FootstepSurface surface) => surface switch
        {
            FootstepSurface.Asphalt => "footstep_asphalt",
            FootstepSurface.GrassDirt => "footstep_grass",
            FootstepSurface.WoodInterior => "footstep_wood",
            FootstepSurface.WetPuddle => "footstep_wet",
            _ => "footstep_gravel"
        };

        public static FootstepAcousticSample BuildSample(
            FootstepSurface surface, FootstepGait gait, ref uint rngState)
        {
            var pitchJitter = JitterMin + NextUnitFloat(ref rngState) * (JitterMax - JitterMin);
            var volJitterMul = JitterMin + NextUnitFloat(ref rngState) * (JitterMax - JitterMin);
            var volJitterDb = 20f * MathF.Log10(Math.Clamp(volJitterMul, JitterMin, JitterMax));

            var (surfPitch, surfDb) = surface switch
            {
                FootstepSurface.Asphalt => (1.02f, -4.5f),
                FootstepSurface.GrassDirt => (0.94f, -6.5f),
                FootstepSurface.WoodInterior => (0.98f, -4.2f),
                FootstepSurface.WetPuddle => (0.92f, -3.5f),
                _ => (1.04f, -4.8f)
            };

            var (gaitPitch, gaitDb, maxDist, cadence) = gait switch
            {
                FootstepGait.Crouch => (0.94f, -9.5f, 12f, 0.56f),
                FootstepGait.Sprint => (1.05f, 3.0f, 36f, 0.25f),
                _ => (1.00f, 0.0f, 24f, 0.40f)
            };

            return new FootstepAcousticSample(
                surface, gait, GetBankKey(surface), GetFallbackCueKey(surface),
                pitchJitter, volJitterMul,
                Math.Clamp(surfPitch * gaitPitch * pitchJitter, 0.65f, 1.45f),
                surfDb + gaitDb + volJitterDb,
                maxDist, cadence);
        }

        // Returns: 0 = off-road, 1 = paved asphalt deck, 2 = dirt/gravel track or roadside gravel shoulder.
        private static int SampleRoadSurfaceZeroAlloc(LoadedWorldSimScene scene, float x, float z)
        {
            if (scene?.RoadGrid == null || scene.Polylines == null || scene.Polylines.Count == 0)
                return 0;
            var gx = (int)MathF.Floor(x / LoadedWorldSimScene.RoadCellSize);
            var gz = (int)MathF.Floor(z / LoadedWorldSimScene.RoadCellSize);
            var key = ((long)gx << 32) | (uint)gz;
            if (!scene.RoadGrid.TryGetValue(key, out var bucket) || bucket == null)
                return 0;

            var hitShoulder = false;
            for (var i = 0; i < bucket.Count; i++)
            {
                var idx = bucket[i];
                if (idx < 0 || idx >= scene.Polylines.Count) continue;
                var poly = scene.Polylines[idx];
                var halfW = MathF.Max(2.6f, poly.widthMeters * 0.5f);
                var maxR = halfW + ShoulderExtraWidthM;
                var dSq = PointToPolylineDistSq(poly, x, z, maxR * maxR);
                if (dSq > maxR * maxR) continue;
                if (poly.isDirtTrack) return 2;
                if (dSq <= halfW * halfW) return 1;
                hitShoulder = true;
            }
            return hitShoulder ? 2 : 0;
        }

        private static float PointToPolylineDistSq(RoadPolyline poly, float x, float z, float limitSq)
        {
            var pts = poly.pointsXZ;
            if (pts == null || pts.Count == 0) return float.MaxValue;
            var best = float.MaxValue;
            for (var i = 0; i + 1 < pts.Count; i++)
            {
                var ax = pts[i].x; var az = pts[i].y;
                var bx = pts[i + 1].x; var bz = pts[i + 1].y;
                var dx = bx - ax; var dz = bz - az;
                var lenSq = dx * dx + dz * dz;
                var t = lenSq > 1e-4f ? Math.Clamp(((x - ax) * dx + (z - az) * dz) / lenSq, 0f, 1f) : 0f;
                var px = ax + dx * t - x;
                var pz = az + dz * t - z;
                var dSq = px * px + pz * pz;
                if (dSq < best) best = dSq;
                if (best <= limitSq * 0.25f) break;
            }
            return best;
        }

        private static bool IsStormPuddlePatch(float x, float z)
        {
            var cx = (int)MathF.Floor(x * 0.25f);
            var cz = (int)MathF.Floor(z * 0.25f);
            unchecked
            {
                uint h = (uint)(cx * 374761393) ^ (uint)(cz * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                return (h & 3u) == 0u; // ~25% storm puddle coverage
            }
        }

        private static float NextUnitFloat(ref uint state)
        {
            if (state == 0u) state = 0x6D2B79F5u;
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFFu) / 16777215f;
        }
    }
}
