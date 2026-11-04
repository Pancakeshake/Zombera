// Scope: play-mode root-motion trace. StartRootTrace hooks EditorApplication.update and records the
// Root_Motion bone's local and horse-local motion plus each hoof's stance velocity for 2.0 s.
// run_script recompiles per call, so ReadRootTrace only reads SessionState. Read-only on the horse.
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        private const string RootTraceRunKey = "Riding.RootTrace.Run";
        private const string RootTraceReportKey = "Riding.RootTrace.Report";
        private const float RootTraceSeconds = 2f;
        private const float StanceHeightTolerance = 0.02f;
        private const string RootMotionBoneName = "Root_Motion";
        private const string HipsBoneName = "Hips";

        /// <summary>Starts a 2 s root-motion sample on the seated horse; read it with ReadRootTrace.</summary>
        public static string StartRootTrace()
        {
            if (!Application.isPlaying) return "[FAIL] not playing";
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";
            var rootMotion = FindBone(horse.transform, RootMotionBoneName);
            if (rootMotion == null) return "[FAIL] horse is missing bone " + RootMotionBoneName;
            // Hips is optional on some rigs; the trace itself only needs Root_Motion.
            FindBone(horse.transform, HipsBoneName);
            var hooves = FindHooves(horse.transform);
            if (hooves == null) return "[FAIL] horse is missing a hoof bone: " + string.Join(", ", HoofNames);
            var animator = horse.GetComponentInChildren<Animator>();
            var run = System.Guid.NewGuid().ToString("N").Substring(0, 8);
            SessionState.SetString(RootTraceRunKey, run);
            SessionState.SetString(RootTraceReportKey, "[pending] run=" + run + " still sampling");
            new RootTraceSampler(run, horse, rootMotion, hooves, animator).Attach();
            return "sampling " + RootTraceSeconds.ToString("F1") + " s run=" + run + " speed=" +
                   horse.Speed.ToString("F2");
        }

        /// <summary>The last finished (or pending) report; never touches the horse.</summary>
        public static string ReadRootTrace() =>
            SessionState.GetString(RootTraceReportKey, "[FAIL] no root trace; call StartRootTrace first");

        private static Transform FindBone(Transform root, string boneName)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < all.Length; i++)
                if (all[i].name == boneName) return all[i];
            return null;
        }

        /// <summary>Lives only as the update delegate's target; unhooks on finish, reset, or when play ends.</summary>
        private sealed class RootTraceSampler
        {
            private readonly string _run;
            private readonly RideableHorse _horse;
            private readonly Animator _animator;
            private readonly Transform _rootMotion;
            private readonly Transform[] _hooves;
            private readonly Vector3[] _previousHoofWorld;
            private readonly List<float> _deltaSeconds = new List<float>(256);
            private readonly List<Vector3> _rootLocal = new List<Vector3>(256);
            private readonly List<Vector3> _rootInHorse = new List<Vector3>(256);
            private readonly List<Vector3>[] _hoofInHorse;
            private readonly List<float>[] _hoofWorldSpeed;
            private float _lastTime, _elapsed, _speedSum;
            private int _ticks;
            public RootTraceSampler(string run, RideableHorse horse, Transform rootMotion, Transform[] hooves,
                Animator animator)
            {
                _run = run;
                _horse = horse;
                _animator = animator;
                _rootMotion = rootMotion;
                _hooves = hooves;
                _previousHoofWorld = new Vector3[hooves.Length];
                _hoofInHorse = new List<Vector3>[hooves.Length];
                _hoofWorldSpeed = new List<float>[hooves.Length];
                for (var i = 0; i < hooves.Length; i++)
                {
                    _previousHoofWorld[i] = hooves[i].position;
                    _hoofInHorse[i] = new List<Vector3>(256);
                    _hoofWorldSpeed[i] = new List<float>(256);
                }
                _lastTime = Time.time;
            }

            public void Attach() => EditorApplication.update += Tick;
            private void Tick()
            {
                if (!StillWanted())
                {
                    EditorApplication.update -= Tick;
                    return;
                }
                var deltaSeconds = Time.time - _lastTime;
                if (deltaSeconds <= 0f) return;
                Sample(deltaSeconds);
                if (_elapsed < RootTraceSeconds) return;
                SessionState.SetString(RootTraceReportKey, BuildReport());
                EditorApplication.update -= Tick;
            }

            private bool StillWanted() => Application.isPlaying && _horse != null &&
                                          SessionState.GetString(RootTraceRunKey, string.Empty) == _run;
            private void Sample(float deltaSeconds)
            {
                _deltaSeconds.Add(deltaSeconds);
                _rootLocal.Add(_rootMotion.localPosition);
                _rootInHorse.Add(_horse.transform.InverseTransformPoint(_rootMotion.position));
                for (var i = 0; i < _hooves.Length; i++) SampleHoof(i, deltaSeconds);
                _lastTime = Time.time;
                _elapsed += deltaSeconds;
                _speedSum += _horse.Speed;
                _ticks++;
            }

            private void SampleHoof(int index, float deltaSeconds)
            {
                var world = _hooves[index].position;
                var delta = world - _previousHoofWorld[index];
                delta.y = 0f;
                _hoofWorldSpeed[index].Add(delta.magnitude / deltaSeconds);
                _hoofInHorse[index].Add(_horse.transform.InverseTransformPoint(world));
                _previousHoofWorld[index] = world;
            }

            private string BuildReport()
            {
                var sb = new StringBuilder(1024);
                AppendRootLine(sb);
                AppendRootMotionLine(sb);
                AppendRootInHorseLine(sb);
                for (var i = 0; i < _hooves.Length; i++) AppendHoofLine(sb, i);
                AppendVerdict(sb);
                return sb.ToString().TrimEnd();
            }

            private void AppendRootLine(StringBuilder sb)
            {
                var name = _animator != null ? _animator.transform.name : "<missing>";
                var apply = _animator != null && _animator.applyRootMotion;
                sb.AppendLine("[root] ticks=" + _ticks + " seconds=" + Format3(_elapsed) + " horseSpeed=" + Format3(MeanHorseSpeed()) + " applyRootMotion=" + apply + " animatorRoot=" + name);
            }

            private void AppendRootMotionLine(StringBuilder sb)
            {
                AxisRange(_rootLocal, 2, out var zMin, out var zMax);
                AxisRange(_rootLocal, 0, out var xMin, out var xMax);
                AxisRange(_rootLocal, 1, out var yMin, out var yMax);
                var zRange = zMax - zMin;
                sb.AppendLine("[Root_Motion] localPos z: min=" + Format3(zMin) + " max=" + Format3(zMax) + " range=" + Format3(zRange) + " meanVel=" + Format3(MeanRootVelocity()) + " snaps=" + CountSnaps(zRange) + " xRange=" + Format3(xMax - xMin) + " yRange=" + Format3(yMax - yMin));
            }

            private void AppendRootInHorseLine(StringBuilder sb)
            {
                AxisRange(_rootInHorse, 2, out var min, out var max);
                sb.AppendLine("[Root_Motion] inHorse z: min=" + Format3(min) + " max=" + Format3(max) + " range=" + Format3(max - min));
            }

            private void AppendHoofLine(StringBuilder sb, int index)
            {
                var points = _hoofInHorse[index];
                var stanceTicks = StanceTicks(points, out var minY);
                var velocities = new List<float>(stanceTicks);
                for (var i = 1; i < points.Count; i++)
                {
                    if (Mathf.Abs(points[i].y - minY) > StanceHeightTolerance) continue;
                    velocities.Add((points[i].z - points[i - 1].z) / _deltaSeconds[i]);
                }
                sb.AppendLine("[hoof " + _hooves[index].name + "] inHorse z vel during stance median=" + Format3(Median(velocities)) + " stanceTicks=" + stanceTicks + " worldSpeed p10=" + Format3(P10(_hoofWorldSpeed[index])));
            }

            private void AppendVerdict(StringBuilder sb)
            {
                AxisRange(_rootInHorse, 2, out var min, out var max);
                var rootAdvances = max - min > 0.10f;
                sb.Append("[verdict] rootAdvances=" + rootAdvances + " expectedSlipIfUnstripped=" + Format3(MeanHorseSpeed()));
            }

            private float MeanHorseSpeed() => _ticks > 0 ? _speedSum / _ticks : 0f;

            private float MeanRootVelocity()
            {
                if (_rootLocal.Count < 2) return 0f;
                var sum = 0f;
                for (var i = 1; i < _rootLocal.Count; i++)
                    sum += (_rootLocal[i].z - _rootLocal[i - 1].z) / _deltaSeconds[i];
                return sum / (_rootLocal.Count - 1);
            }

            private int CountSnaps(float range)
            {
                if (range <= 0f) return 0;
                var threshold = range * 0.5f;
                var snaps = 0;
                for (var i = 1; i < _rootLocal.Count; i++)
                    if (_rootLocal[i].z < _rootLocal[i - 1].z - threshold) snaps++;
                return snaps;
            }

            private static void AxisRange(List<Vector3> values, int axis, out float min, out float max)
            {
                min = max = values.Count > 0 ? Axis(values[0], axis) : 0f;
                for (var i = 1; i < values.Count; i++)
                {
                    var value = Axis(values[i], axis);
                    if (value < min) min = value;
                    if (value > max) max = value;
                }
            }

            private static float Axis(Vector3 value, int axis) =>
                axis == 0 ? value.x : axis == 1 ? value.y : value.z;

            private static int StanceTicks(List<Vector3> points, out float minY)
            {
                minY = points.Count > 0 ? points[0].y : 0f;
                for (var i = 1; i < points.Count; i++) minY = Mathf.Min(minY, points[i].y);
                var count = 0;
                for (var i = 0; i < points.Count; i++)
                    if (Mathf.Abs(points[i].y - minY) <= StanceHeightTolerance) count++;
                return count;
            }

            private static float Median(List<float> values)
            {
                if (values.Count == 0) return 0f;
                values.Sort();
                var middle = values.Count / 2;
                return (values.Count & 1) == 1 ? values[middle] : (values[middle - 1] + values[middle]) * 0.5f;
            }

            /// <summary>10th percentile of horizontal hoof speed: a planted hoof reads near 0 m/s.</summary>
            private static float P10(List<float> samples)
            {
                if (samples.Count == 0) return 0f;
                samples.Sort();
                var index = Mathf.Clamp(Mathf.CeilToInt(samples.Count * 0.1f) - 1, 0, samples.Count - 1);
                return samples[index];
            }

            private static string Format3(float value) => value.ToString("F3");
        }
    }
}
