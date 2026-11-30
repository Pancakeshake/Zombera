// SwingTraceLibrary.cs — Baked 30 Hz weapon swing traces and exact Three.js/glTF yaw world-space evaluation.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System;
using System.Collections.Generic;
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    /// <summary>One sample along a baked swing trace in glTF character-local space (+X left, +Y up, +Z forward).</summary>
    public readonly struct SwingTraceSample
    {
        public readonly float T;
        public readonly float Bx;
        public readonly float By;
        public readonly float Bz;
        public readonly float Tx;
        public readonly float Ty;
        public readonly float Tz;
        public readonly float Rx;
        public readonly float Rz;

        public SwingTraceSample(
            float t,
            float bx, float by, float bz,
            float tx, float ty, float tz,
            float rx, float rz)
        {
            T = t;
            Bx = bx;
            By = by;
            Bz = bz;
            Tx = tx;
            Ty = ty;
            Tz = tz;
            Rx = rx;
            Rz = rz;
        }
    }

    /// <summary>One animation clip's baked weapon trajectory and timing metadata.</summary>
    public sealed class SwingTraceClip
    {
        public string ClipName;
        public string Pack;
        public string Category;
        public CombatWeaponKind WeaponKind;
        public SwingDirection Direction;
        public bool Loop;
        public float Duration;
        public float ReleaseStart;
        public float ReleaseEnd;
        public float PeakHandSpeed;
        public float ReachM;
        public float RootLungeZ;
        public bool UprightOk;
        public SwingTraceSample[] Samples;
        public SwingTraceSample[] FemaleSamples;

        public void EvaluateLocal(
            float normTime,
            out SimVec3 baseLocal,
            out SimVec3 tipLocal,
            out float handSpeed,
            out SimVec2 rootVelLocal)
        {
            EvaluateLocalSamples(Samples, normTime, out baseLocal, out tipLocal, out handSpeed, out rootVelLocal);
        }

        public void EvaluateLocalForSex(
            float normTime,
            string sex,
            out SimVec3 baseLocal,
            out SimVec3 tipLocal,
            out float handSpeed,
            out SimVec2 rootVelLocal)
        {
            var src = string.Equals(sex, "female", StringComparison.OrdinalIgnoreCase) &&
                      FemaleSamples != null && FemaleSamples.Length > 0
                ? FemaleSamples
                : Samples;
            EvaluateLocalSamples(src, normTime, out baseLocal, out tipLocal, out handSpeed, out rootVelLocal);
        }

        private void EvaluateLocalSamples(
            SwingTraceSample[] samples,
            float normTime,
            out SimVec3 baseLocal,
            out SimVec3 tipLocal,
            out float handSpeed,
            out SimVec2 rootVelLocal)
        {
            if (samples == null || samples.Length == 0)
            {
                baseLocal = new SimVec3(0f, 1.15f, 0.45f);
                tipLocal = new SimVec3(0f, 1.15f, 0.45f + SimMath.Max(0.4f, ReachM * 0.6f));
                handSpeed = PeakHandSpeed;
                rootVelLocal = SimVec2.Zero;
                return;
            }

            if (samples.Length == 1)
            {
                var only = samples[0];
                baseLocal = new SimVec3(only.Bx, only.By, only.Bz);
                tipLocal = new SimVec3(only.Tx, only.Ty, only.Tz);
                handSpeed = PeakHandSpeed;
                rootVelLocal = SimVec2.Zero;
                return;
            }

            var t = SimMath.Clamp01(normTime);
            var idx = FindBracketIndex(samples, t);
            var s0 = samples[idx];
            var s1 = samples[idx + 1];
            var span = s1.T - s0.T;
            var alpha = span > 1e-5f ? SimMath.Clamp01((t - s0.T) / span) : 0f;

            baseLocal = new SimVec3(
                SimMath.Lerp(s0.Bx, s1.Bx, alpha),
                SimMath.Lerp(s0.By, s1.By, alpha),
                SimMath.Lerp(s0.Bz, s1.Bz, alpha));
            tipLocal = InterpolateTip(baseLocal, in s0, in s1, alpha);

            var dt = SimMath.Max(1e-3f, span * SimMath.Max(0.1f, Duration));
            var dtx = s1.Tx - s0.Tx;
            var dty = s1.Ty - s0.Ty;
            var dtz = s1.Tz - s0.Tz;
            handSpeed = SimMath.Sqrt(dtx * dtx + dty * dty + dtz * dtz) / dt;
            rootVelLocal = new SimVec2((s1.Rx - s0.Rx) / dt, (s1.Rz - s0.Rz) / dt);
        }

        private static SimVec3 InterpolateTip(
            SimVec3 baseLocal,
            in SwingTraceSample s0,
            in SwingTraceSample s1,
            float alpha)
        {
            var d0 = new SimVec3(s0.Tx - s0.Bx, s0.Ty - s0.By, s0.Tz - s0.Bz);
            var d1 = new SimVec3(s1.Tx - s1.Bx, s1.Ty - s1.By, s1.Tz - s1.Bz);
            var len0 = d0.Magnitude;
            var len1 = d1.Magnitude;
            if (len0 <= 1e-4f || len1 <= 1e-4f)
            {
                return new SimVec3(SimMath.Lerp(s0.Tx, s1.Tx, alpha), SimMath.Lerp(s0.Ty, s1.Ty, alpha), SimMath.Lerp(s0.Tz, s1.Tz, alpha));
            }

            var u0 = d0 * (1f / len0);
            var u1 = d1 * (1f / len1);
            var dot = SimMath.Clamp(u0.x * u1.x + u0.y * u1.y + u0.z * u1.z, -1f, 1f);
            var dir = SlerpUnitVec(u0, u1, dot, alpha);
            var len = SimMath.Lerp(len0, len1, alpha);
            return new SimVec3(baseLocal.x + dir.x * len, baseLocal.y + dir.y * len, baseLocal.z + dir.z * len);
        }

        private static SimVec3 SlerpUnitVec(SimVec3 u0, SimVec3 u1, float dot, float alpha)
        {
            if (dot <= -0.98f)
            {
                return new SimVec3(SimMath.Lerp(u0.x, u1.x, alpha), SimMath.Lerp(u0.y, u1.y, alpha), SimMath.Lerp(u0.z, u1.z, alpha)).Normalized;
            }

            var omega = (float)Math.Acos(dot);
            if (omega <= 1e-3f) return u0;
            var invSin = 1f / (float)Math.Sin(omega);
            var w0 = (float)Math.Sin((1f - alpha) * omega) * invSin;
            var w1 = (float)Math.Sin(alpha * omega) * invSin;
            return new SimVec3(u0.x * w0 + u1.x * w1, u0.y * w0 + u1.y * w1, u0.z * w0 + u1.z * w1).Normalized;
        }

        private static int FindBracketIndex(SwingTraceSample[] samples, float t)
        {
            var lo = 0;
            var hi = samples.Length - 2;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) >> 1;
                if (samples[mid].T <= t)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            return lo;
        }

        /// <summary>
        /// Tightens the release end to the true active strike motion where tip speed stays above
        /// 12% of peak release velocity (min 3.5 m/s), excluding stationary follow-through padding.
        /// </summary>
        public float ResolveActiveReleaseEndNorm(float relStart)
        {
            if (Samples == null || Samples.Length < 2)
            {
                return SimMath.Clamp(ReleaseEnd, relStart + 0.045f, 0.94f);
            }

            var dur = SimMath.Max(0.05f, Duration);
            var peak = 0f;
            for (var i = 1; i < Samples.Length; i++)
            {
                var s = Samples[i];
                if (s.T < relStart || s.T > ReleaseEnd) continue;
                var v = TipSpeedMps(Samples[i - 1], s, dur);
                if (v > peak) peak = v;
            }

            var thresh = SimMath.Max(3.5f, peak * 0.12f);
            var activeEnd = relStart + 0.045f;
            for (var i = 1; i < Samples.Length; i++)
            {
                var s = Samples[i];
                if (s.T >= relStart && s.T <= ReleaseEnd && TipSpeedMps(Samples[i - 1], s, dur) >= thresh)
                {
                    activeEnd = s.T;
                }
            }

            return SimMath.Clamp(activeEnd, relStart + 0.045f, ReleaseEnd);
        }

        private static float TipSpeedMps(SwingTraceSample prev, SwingTraceSample cur, float clipDuration)
        {
            var dt = (cur.T - prev.T) * clipDuration;
            if (dt <= 1e-5f) return 0f;
            var dx = cur.Tx - prev.Tx;
            var dy = cur.Ty - prev.Ty;
            var dz = cur.Tz - prev.Tz;
            return SimMath.Sqrt(dx * dx + dy * dy + dz * dz) / dt;
        }
    }

    /// <summary>Collection of baked swing traces plus exact Three.js/glTF yaw world-space evaluation.</summary>
    public sealed partial class SwingTraceSet
    {
        private readonly Dictionary<string, SwingTraceClip> _clips =
            new Dictionary<string, SwingTraceClip>(StringComparer.OrdinalIgnoreCase);

        private readonly List<string> _orderedNames = new List<string>();

        public int Count => _clips.Count;
        public IReadOnlyList<string> ClipNames => _orderedNames;

        public void AddOrReplace(SwingTraceClip clip)
        {
            if (clip == null || string.IsNullOrEmpty(clip.ClipName))
            {
                return;
            }

            if (!_clips.ContainsKey(clip.ClipName))
            {
                _orderedNames.Add(clip.ClipName);
            }

            _clips[clip.ClipName] = clip;
        }

        public bool TryGet(string clipName, out SwingTraceClip clip)
        {
            if (string.IsNullOrEmpty(clipName))
            {
                clip = null;
                return false;
            }

            return _clips.TryGetValue(clipName, out clip);
        }

        public void MergeFrom(SwingTraceSet other)
        {
            if (other == null)
            {
                return;
            }

            for (var i = 0; i < other._orderedNames.Count; i++)
            {
                if (other._clips.TryGetValue(other._orderedNames[i], out var clip))
                {
                    AddOrReplace(clip);
                }
            }
        }

        /// <summary>
        /// Evaluates weapon base/tip and root velocity in world space using exact Three.js/glTF yaw rotation:
        /// wx = rootX + lx * cosY + lz * sinY; wy = rootY + ly; wz = rootZ - lx * sinY + lz * cosY.
        /// </summary>
        public bool EvaluateWorld(
            string clipName,
            float normTime,
            SimVec3 rootPos,
            float yawDeg,
            out SimVec3 baseWorld,
            out SimVec3 tipWorld,
            out float handSpeed,
            out SimVec2 rootVelXZ)
        {
            return EvaluateWorldForSex(clipName, null, normTime, rootPos, yawDeg, out baseWorld, out tipWorld, out handSpeed, out rootVelXZ);
        }

        public bool EvaluateWorldForSex(
            string clipName,
            string sex,
            float normTime,
            SimVec3 rootPos,
            float yawDeg,
            out SimVec3 baseWorld,
            out SimVec3 tipWorld,
            out float handSpeed,
            out SimVec2 rootVelXZ)
        {
            if (!TryGet(clipName, out var clip))
            {
                baseWorld = rootPos + new SimVec3(0f, 1.15f, 0f);
                tipWorld = baseWorld + new SimVec3(SimMath.Sin(yawDeg * SimMath.Deg2Rad), 0f, SimMath.Cos(yawDeg * SimMath.Deg2Rad));
                handSpeed = 4f;
                rootVelXZ = SimVec2.Zero;
                return false;
            }

            clip.EvaluateLocalForSex(normTime, sex, out var baseLocal, out var tipLocal, out handSpeed, out var rootVelLocal);
            var rad = yawDeg * SimMath.Deg2Rad;
            var sinY = SimMath.Sin(rad);
            var cosY = SimMath.Cos(rad);

            baseWorld = TransformLocalToWorld(rootPos, baseLocal, sinY, cosY);
            tipWorld = TransformLocalToWorld(rootPos, tipLocal, sinY, cosY);
            rootVelXZ = new SimVec2(
                rootVelLocal.x * cosY + rootVelLocal.y * sinY,
                -rootVelLocal.x * sinY + rootVelLocal.y * cosY);
            return true;
        }

        public static SimVec3 TransformLocalToWorld(SimVec3 rootPos, SimVec3 local, float sinY, float cosY)
        {
            return new SimVec3(
                rootPos.x + local.x * cosY + local.z * sinY,
                rootPos.y + local.y,
                rootPos.z - local.x * sinY + local.z * cosY);
        }
    }
}
