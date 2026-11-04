// Scope: play-mode stance-slip sample. StartHoofSlip hooks EditorApplication.update and records the four
// hooves' horizontal world speed and the horse's speed every tick for 2.0 s, then writes the report to
// SessionState and unhooks itself. run_script compiles a fresh assembly per call, so nothing lives in a
// static or a script-defined component: ReadHoofSlip only reads SessionState. Read-only on the horse.
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        private const string HoofSlipRunKey = "Riding.HoofSlip.Run";
        private const string HoofSlipReportKey = "Riding.HoofSlip.Report";
        private const float HoofSlipSeconds = 2f;
        private static readonly string[] HoofNames = { "Front_Hoof.L", "Front_Hoof.R", "Rear_Hoof.L", "Rear_Hoof.R" };

        /// <summary>Starts a 2 s sample on the seated horse; read it with ReadHoofSlip once it has run.</summary>
        public static string StartHoofSlip()
        {
            if (!Application.isPlaying) return "[FAIL] not playing";
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";
            var hooves = FindHooves(horse.transform);
            if (hooves == null) return "[FAIL] horse is missing a hoof bone: " + string.Join(", ", HoofNames);

            var run = System.Guid.NewGuid().ToString("N").Substring(0, 8);
            SessionState.SetString(HoofSlipRunKey, run);
            SessionState.SetString(HoofSlipReportKey, "[pending] run=" + run + " still sampling");
            new HoofSlipSampler(run, horse, hooves).Attach();
            return "sampling 4 hooves for " + HoofSlipSeconds.ToString("F1") + " s run=" + run + " speed=" +
                   horse.Speed.ToString("F2");
        }

        /// <summary>The last finished (or pending) report; never touches the horse.</summary>
        public static string ReadHoofSlip()
        {
            return SessionState.GetString(HoofSlipReportKey, "[FAIL] no hoof slip sample; call StartHoofSlip first");
        }

        /// <summary>Clears the run id; a sampler still hooked sees it gone on its next tick and unhooks.</summary>
        public static string ResetHoofSlip()
        {
            SessionState.EraseString(HoofSlipRunKey);
            SessionState.EraseString(HoofSlipReportKey);
            return "hoof slip reset";
        }

        private static Transform[] FindHooves(Transform root)
        {
            var hooves = new Transform[HoofNames.Length];
            var all = root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < HoofNames.Length; i++)
            {
                var wanted = HoofNames[i];
                hooves[i] = System.Array.Find(all, candidate => candidate.name == wanted);
                if (hooves[i] == null) return null;
            }

            return hooves;
        }

        /// <summary>Lives only as the update delegate's target; unhooks on finish, on reset, or when play ends.</summary>
        private sealed class HoofSlipSampler
        {
            private readonly string _run;
            private readonly RideableHorse _horse;
            private readonly Transform[] _hooves;
            private readonly Vector3[] _previous;
            private readonly List<float>[] _samples;
            private float _lastTime;
            private float _elapsed;
            private float _speedSum;
            private int _ticks;

            public HoofSlipSampler(string run, RideableHorse horse, Transform[] hooves)
            {
                _run = run;
                _horse = horse;
                _hooves = hooves;
                _previous = new Vector3[hooves.Length];
                _samples = new List<float>[hooves.Length];
                for (var i = 0; i < hooves.Length; i++)
                {
                    _previous[i] = hooves[i].position;
                    _samples[i] = new List<float>(256);
                }

                _lastTime = Time.time;
            }

            public void Attach()
            {
                EditorApplication.update += Tick;
            }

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
                if (_elapsed < HoofSlipSeconds) return;

                SessionState.SetString(HoofSlipReportKey, BuildReport());
                EditorApplication.update -= Tick;
            }

            private bool StillWanted()
            {
                return Application.isPlaying && _horse != null &&
                       SessionState.GetString(HoofSlipRunKey, string.Empty) == _run;
            }

            private void Sample(float deltaSeconds)
            {
                for (var i = 0; i < _hooves.Length; i++)
                {
                    var current = _hooves[i].position;
                    var delta = current - _previous[i];
                    delta.y = 0f;
                    _samples[i].Add(delta.magnitude / deltaSeconds);
                    _previous[i] = current;
                }

                _lastTime = Time.time;
                _elapsed += deltaSeconds;
                _speedSum += _horse.Speed;
                _ticks++;
            }

            private string BuildReport()
            {
                var meanSpeed = _ticks > 0 ? _speedSum / _ticks : 0f;
                var sb = new StringBuilder(320);
                sb.AppendLine("[hoofslip] run=" + _run + " ticks=" + _ticks + " seconds=" + _elapsed.ToString("F2"));
                for (var i = 0; i < _hooves.Length; i++) AppendHoof(sb, HoofNames[i], _samples[i], meanSpeed);
                sb.Append("[horse] meanSpeed=" + meanSpeed.ToString("F2") + " " + ClipRates(_horse));
                return sb.ToString();
            }

            /// <summary>Minimum and 10th percentile of horizontal hoof speed: a planted hoof reads near 0 m/s.</summary>
            private static void AppendHoof(StringBuilder sb, string name, List<float> samples, float meanSpeed)
            {
                if (samples.Count == 0)
                {
                    sb.AppendLine("[hoof] " + name + " <no samples>");
                    return;
                }

                samples.Sort();
                var p10 = samples[Mathf.Clamp(Mathf.CeilToInt(samples.Count * 0.1f) - 1, 0, samples.Count - 1)];
                var ratio = meanSpeed > 0.01f ? (p10 / meanSpeed).ToString("F2") : "n/a";
                sb.AppendLine("[hoof] " + name + " min=" + samples[0].ToString("F3") + " p10=" + p10.ToString("F3") +
                              " p10/groundSpeed=" + ratio + " samples=" + samples.Count);
            }

            /// <summary>Every gait clip's weight and playback rate from HorseGaitPlayer, read by reflection.</summary>
            private static string ClipRates(RideableHorse horse)
            {
                var player = horse != null ? horse.GetComponent<HorseGaitPlayer>() : null;
                if (player == null) return "gait=<no HorseGaitPlayer>";
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var weights = typeof(HorseGaitPlayer).GetField("_weights", flags)?.GetValue(player) as float[];
                var clips = typeof(HorseGaitPlayer).GetField("_clips", flags)?.GetValue(player) as AnimationClipPlayable[];
                if (weights == null || clips == null) return "gait=<no graph>";

                var sb = new StringBuilder("clips");
                for (var i = 0; i < weights.Length && i < clips.Length; i++)
                    sb.Append(" [" + i + "] w=" + weights[i].ToString("F2") + " rate=" + clips[i].GetSpeed().ToString("F2"));
                return sb.ToString();
            }
        }
    }
}
