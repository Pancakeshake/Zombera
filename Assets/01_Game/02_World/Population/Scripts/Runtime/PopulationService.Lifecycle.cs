// PopulationService.Lifecycle.cs
// Scope: the host's session lifetime. The host is a play-session object (HideInHierarchy | NotEditable, and
// deliberately NOT DontSave), so Unity destroys it when play mode ends. The explicit teardown here is the
// belt-and-braces path for Application.quitting and ExitingPlayMode, and every static the service owns is
// cleared on domain reload so a new session never trusts the previous one's Instance or restore payload.

using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Zombera.World.Population
{
    public sealed partial class PopulationService
    {
        private static string _stashedRestore;
        private static bool _loggedDuplicateHost;

        private bool _hostTornDown;

        /// <summary>Restore payload handed over before the host bootstraps; applied as soon as it does.</summary>
        public static void StashPendingRestore(string payload)
        {
            if (Instance != null) Instance.QueueRestore(payload);
            else _stashedRestore = payload;
        }

        /// <summary>
        ///     Domain reloads keep the previous session's statics; clearing them here is what lets the bootstrap
        ///     tell a leaked host from a live one without trusting a stale Instance or restore payload.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsForDomainReload()
        {
            Instance = null;
            _stashedRestore = null;
            _loggedDuplicateHost = false;
        }

        /// <summary>
        ///     Called by the bootstrap after it destroys the hosts it swept, so a deferred play-mode Destroy can
        ///     never leave the new host staring at the old one's static and refusing to install.
        /// </summary>
        internal static void ClearInstanceOnInstall()
        {
            Instance = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                LogDuplicateHostOnce();
                DestroyHost(false);
                return;
            }

            Instance = this;
            _maxPersonsPerFrame = Mathf.Max(1, _maxPersonsPerFrame);
            _scheduler.MaxPersonsPerFrame = _maxPersonsPerFrame;
            if (!string.IsNullOrEmpty(_stashedRestore))
            {
                _pendingRestore = _stashedRestore;
                _stashedRestore = null;
            }

            Application.quitting += OnApplicationQuitting;
#if UNITY_EDITOR
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
#endif
        }

        private void OnDestroy()
        {
            Application.quitting -= OnApplicationQuitting;
#if UNITY_EDITOR
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
#endif
            _materializer?.Dispose();
            ClearOwnership();
            _bodies = null;
            if (Instance == this) Instance = null;
        }

        private void OnApplicationQuitting()
        {
            DestroyHost(false);
        }

#if UNITY_EDITOR
        private void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.ExitingPlayMode) return;
            // Unity destroys play-mode objects right after this callback; a deferred Destroy would be thrown
            // away with the session, so leave play mode with an immediate teardown.
            DestroyHost(true);
        }
#endif

        /// <summary>
        ///     Idempotent host teardown. Play mode uses Destroy; the editor's ExitingPlayMode path must use
        ///     DestroyImmediate, because that is the only call that runs before Unity tears the session down.
        /// </summary>
        private void DestroyHost(bool immediate)
        {
            if (_hostTornDown) return;
            _hostTornDown = true;
            Application.quitting -= OnApplicationQuitting;
#if UNITY_EDITOR
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
#endif
            if (immediate || !Application.isPlaying) DestroyImmediate(gameObject);
            else Destroy(gameObject);
        }

        private static void LogDuplicateHostOnce()
        {
            if (_loggedDuplicateHost) return;
            _loggedDuplicateHost = true;
            Debug.LogWarning("[Population] a second live host was created; destroying the duplicate.");
        }

        private void ResetSession()
        {
            _cities.Clear();
            ClearCityOrdinals();
            ResetPoliceReport();
            _scheduler.Clear();
            ClearOwnership();
            _materializer?.Dispose();
            _bootstrapped = false;
            _bootstrapFailed = false;
            _source = null;
            _bedrooms = null;
            _materializer = null;
            _bodies = null;
            _loggedIdOverflow = false;
            _pendingRestore = null;
            _nowSeconds = 0f;
            _nextOutbreakAt = 0f;
            _nextZoneAt = 0f;
            _nextBootstrapPollAt = 0f;
            _lastHouseCount = -1;
            _houseStableSince = 0f;
            _loggedNoHouses = false;
            _loggedNoHouseSource = false;
            Strays = null;
            Persons = 0;
            LastTickMs = 0f;
            MaxTickMs = 0f;
            TierCounts = default;
            ClockSource = "none";
            Debug.Log("[Population] session reset; waiting for the next world.");
        }
    }
}
