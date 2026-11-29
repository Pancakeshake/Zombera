#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.IO;
using UnityEngine;
using Zombera.Core;
using Zombera.Vfx;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>
    ///     Built-player VFX GPU A/B driver. Arms only with <c>-zomberaVfxAb=on|off</c>, waits for the session to reach
    ///     Playing, then runs the deterministic scripted combat scene from <see cref="VfxAbTimeline" />: 12 zombie
    ///     proxies, a four-shooter squad firing on the timeline, three timed explosions, and a fixed camera path.
    ///     Gameplay is identical in both runs; only <see cref="VfxQualityState.SpawningEnabled" /> differs, so the
    ///     director admits no new effects in the off run and the analyzer measures the same work minus VFX. Every
    ///     frame records FrameTimingManager gpuMs, the timeline marker and the live per-category counts.
    /// </summary>
    public sealed partial class VfxAbDriver : MonoBehaviour
    {
        private const int MaxDueEvents = 64;
        private const int ZombieLayer = 8;
        private const float ShotRange = 80f;
        /// <summary>SessionState key the editor play-test harness writes '|'-separated switches into.</summary>
        public const string EditorArgsKey = "Zombera.PlayTest.VfxAbArgs";
        private const string MuzzleKeyId ="weapon.barrel_smoke";

        private readonly VfxAbEvent[] _due = new VfxAbEvent[MaxDueEvents];
        private readonly int[] _categoryCounts = new int[VfxCategoryCaps.CategoryCount];
        private readonly FrameTiming[] _timing = new FrameTiming[1];

        private VfxAbOptions _options;
        private VfxAbTimeline _timeline;
        private VfxAbCapture _capture;
        private Camera _camera;
        private Transform[] _zombies;
        private Transform[] _squad;
        private Vector3[] _zombieStart;
        private VfxKey _muzzleKey;
        private VfxKey[] _explosionKeys;
        private int _eventCursor;
        private int _frame;
        private int _gameplayEvents;
        private int _vfxAttempts;
        private int _vfxAdmitted;
        private int _explosionAdmitted;
        private float _startTime;
        private bool _written;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!VfxAbOptions.TryParse(ReadArgs(), out var options))
            {
                if (!string.IsNullOrEmpty(options.Error)) Debug.LogWarning("[VfxAb] " + options.Error);
                return;
            }

            if (!options.Enabled) return;

            var root = new GameObject("~VfxAbDriver");
            root.hideFlags = HideFlags.DontSave;
            DontDestroyOnLoad(root);
            var driver = root.AddComponent<VfxAbDriver>();
            if (driver == null)
            {
                Destroy(root);
                return;
            }

            driver._options = options;
        }

        private void Start()
        {
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            while (!GameManagerGateway.HasInstance
                   || GameManagerGateway.Instance == null
                   || GameManagerGateway.Instance.CurrentState != GameState.Playing)
            {
                yield return null;
            }

            VfxDirector.EnsureCreated();
            VfxQualityState.SpawningEnabled = _options.Mode == VfxAbMode.On;
            if (_options.InWorld) yield return WaitForSoakedRain();
            _timeline = VfxAbTimeline.Create(_options.Seed);
            CacheKeys();
            BuildScene();
            Debug.Log("[VfxAb] armed mode=" + ModeText + " seed=" + _options.Seed +
                      " timeline=" + _timeline.Signature +
                      " captureSeconds=" + _timeline.CaptureEnd.ToString("F1") +
                      " spawningEnabled=" + VfxQualityState.SpawningEnabled);

            yield return null;
            _startTime = Time.unscaledTime;
            _capture = new VfxAbCapture(ModeText, _options.Seed, Screen.width, Screen.height, _timeline);

            while (true)
            {
                var time = Time.unscaledTime - _startTime;
                if (time >= _timeline.CaptureEnd) break;

                ProcessDueEvents(time);
                UpdateZombies(time);
                UpdateCamera(time);
                RecordFrame(time);
                yield return null;
            }

            // Close the timeline on a frame that has processed every scheduled event, so A and B always
            // report the same gameplay/vfx totals even if their last rendered frame landed just before the end.
            ProcessDueEvents(_timeline.CaptureEnd);
            RecordFrame(_timeline.CaptureEnd);
            WriteCapture();
            Debug.Log("[VfxAb] complete frames=" + _capture.FrameCount +
                      " gameplayEvents=" + _gameplayEvents +
                      " vfxAttempts=" + _vfxAttempts +
                      " vfxAdmitted=" + _vfxAdmitted +
                      " explosionAdmitted=" + _explosionAdmitted);
            enabled = false;
        }

        private void OnApplicationQuit()
        {
            WriteCapture();
        }

        private void OnDestroy()
        {
            WriteCapture();
        }

        private void CacheKeys()
        {
            _muzzleKey = VfxService.Key(MuzzleKeyId);
            var explosions = _timeline.Explosions;
            _explosionKeys = new VfxKey[explosions.Length];
            for (var i = 0; i < explosions.Length; i++)
                _explosionKeys[i] = VfxService.Key(explosions[i].EffectKey);
        }

        private void ProcessDueEvents(float time)
        {
            var events = _timeline.Events;
            var count = 0;
            while (_eventCursor < events.Length && events[_eventCursor].Time <= time)
            {
                if (count < MaxDueEvents) _due[count++] = events[_eventCursor];
                _eventCursor++;
            }

            for (var i = 0; i < count; i++) ProcessEvent(in _due[i]);
        }

        private void ProcessEvent(in VfxAbEvent scheduled)
        {
            switch (scheduled.Kind)
            {
                case VfxAbEventKind.ZombieSpawn:
                    _gameplayEvents++;
                    break;
                case VfxAbEventKind.SquadShot:
                    FireShot(in scheduled);
                    break;
                case VfxAbEventKind.Explosion:
                    Detonate(in scheduled);
                    break;
            }
        }

        private void FireShot(in VfxAbEvent scheduled)
        {
            _gameplayEvents++;
            var muzzle = MuzzlePosition(scheduled.Index);
            var aim = ZombieChest(scheduled.Target) + _yaw * new Vector3(scheduled.SpreadX, scheduled.SpreadY, 0f);
            var direction = aim - muzzle;
            var point = aim;
            var normal = Vector3.up;
            var surface = SurfaceKind.Flesh;
            Collider hitCollider = null;

            if (Physics.Raycast(muzzle, direction.normalized, out var hit, ShotRange, ~0, QueryTriggerInteraction.Ignore))
            {
                point = hit.point;
                normal = hit.normal;
                hitCollider = hit.collider;
                surface = hit.collider.gameObject.layer == ZombieLayer ? SurfaceKind.Flesh : SurfaceKind.Concrete;
            }

            var impact = new VfxImpact(
                point, normal, hitCollider, surface, ImpactClass.Bullet, 1f, VfxPriority.ActiveCombat);
            AccountAttempt(VfxService.PlayImpact(in impact));
            AccountAttempt(VfxService.PlayOneShot(
                _muzzleKey, muzzle, Quaternion.LookRotation(direction), VfxPriority.ActiveCombat, 1f));
        }

        private void Detonate(in VfxAbEvent scheduled)
        {
            _gameplayEvents++;
            var index = scheduled.Index % _explosionKeys.Length;
            var position = OnGround(ToWorld(new Vector3(scheduled.SpreadX, 0f, scheduled.SpreadY)), 0.4f);
            var admitted = VfxService.PlayOneShot(
                _explosionKeys[index], position, Quaternion.identity, VfxPriority.Critical, 1f);
            AccountAttempt(admitted);
            if (admitted) _explosionAdmitted++;
        }

        private void AccountAttempt(bool admitted)
        {
            _vfxAttempts++;
            if (admitted) _vfxAdmitted++;
        }

        private void UpdateZombies(float time)
        {
            for (var i = 0; i < _zombies.Length; i++)
            {
                var start = _zombieStart[i];
                var z = Mathf.Max(-1.5f, start.z - (0.28f + 0.02f * i) * time);
                var x = start.x + Mathf.Sin(time * 0.8f + i * 0.7f) * 0.35f;
                var position = new Vector3(x, 1f, z);
                var zombie = _zombies[i];
                zombie.position = ToWorld(position);
                zombie.rotation = _yaw * Quaternion.LookRotation(new Vector3(0f, 1f, -3.5f) - position, Vector3.up);
            }
        }

        private void UpdateCamera(float time)
        {
            if (_options.InWorld) return;
            var pose = VfxAbCameraPath.At(time, new Vector3(0f, 0f, 5f));
            _camera.transform.SetPositionAndRotation(
                pose.Position, Quaternion.LookRotation(pose.Forward, Vector3.up));
        }

        private void RecordFrame(float time)
        {
            _frame++;
            for (var i = 0; i < _categoryCounts.Length; i++) _categoryCounts[i] = 0;
            VfxDirector.CopyCategoryActive(_categoryCounts);
            _capture.AddFrame(
                _frame,
                time,
                ReadGpuMs(),
                _timeline.MarkerAt(time),
                _gameplayEvents,
                _vfxAttempts,
                _vfxAdmitted,
                _explosionAdmitted,
                _categoryCounts);
        }

        private float? ReadGpuMs()
        {
#if UNITY_EDITOR
            // The editor only snapshots frame timings on request; the dev player is left as measured before.
            FrameTimingManager.CaptureFrameTimings();
#endif
            var count = FrameTimingManager.GetLatestTimings(1u, _timing);
            if (count == 0) return null;
            var gpuMs = (float)_timing[0].gpuFrameTime;
            if (gpuMs <= 0f || float.IsNaN(gpuMs) || float.IsInfinity(gpuMs)) return null;
            return gpuMs;
        }

        private void WriteCapture()
        {
            if (_written || _capture == null) return;
            _written = true;

            var path = _options.CapturePath;
            if (string.IsNullOrEmpty(path))
                path = Path.Combine(Application.persistentDataPath, "gpuab-" + ModeText + ".jsonl");

            if (_capture.WriteTo(path))
                Debug.Log("[VfxAb] capture=" + path + " frames=" + _capture.FrameCount);
            else
                Debug.LogError("[VfxAb] capture write failed path=" + path + " reason=" + _capture.LastError);
        }

        private string ModeText => _options.Mode == VfxAbMode.On ? "on" : "off";

        private static string[] ReadArgs()
        {
#if UNITY_EDITOR
            // The play-test harness arms editor runs through SessionState; erase it so the next play is normal.
            var armed = UnityEditor.SessionState.GetString(EditorArgsKey, string.Empty);
            UnityEditor.SessionState.EraseString(EditorArgsKey);
            if (armed.Length > 0) return armed.Split('|');
#endif
            return System.Environment.GetCommandLineArgs();
        }

        private Vector3 MuzzlePosition(int shooter)
        {
            return _squad[shooter].position + _yaw * new Vector3(0f, 0.4f, 0.6f);
        }

        private Vector3 ZombieChest(int zombie)
        {
            return _zombies[zombie].position + new Vector3(0f, 0.25f, 0f);
        }
    }
}
#endif
