using System;
using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     The list of baked civilian prefabs the crowd may materialize. Built from the
    ///     <c>Civilian_*.prefab</c> set by <c>Zombera.Editor.Crowd.CivilianCrowdCatalogBuilder</c>.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/World/Civilian Crowd Catalog", fileName = "CivilianCrowdCatalog")]
    public sealed class CivilianCrowdCatalog : ScriptableObject
    {
        /// <summary>Resources-relative path the runtime loads once.</summary>
        public const string ResourcesPath = "World/CivilianCrowdCatalog";

        private static CivilianCrowdCatalog _cached;
        private static ResourceRequest _request;
        private static bool _loadAttempted;
        private static bool _loggedMissing;

        [SerializeField] private GameObject[] _prefabs = Array.Empty<GameObject>();

        [Header("Civilian locomotion")]
        [Tooltip("Controller built by CivilianLocomotionBuilder. Empty keeps the legacy Player_Default path.")]
        [SerializeField] private RuntimeAnimatorController _civilianLocomotionController;

        [Tooltip("Natural ground speed of the walk clip, measured by CivilianLocomotionBuilder.")]
        [SerializeField] private float _walkClipSpeedMetersPerSecond = CivilianLocomotion.FallbackWalkClipSpeedMetersPerSecond;

        [Tooltip("Natural ground speed of the run clip, measured by CivilianLocomotionBuilder.")]
        [SerializeField] private float _runClipSpeedMetersPerSecond = CivilianLocomotion.FallbackRunClipSpeedMetersPerSecond;

        [Header("Traffic riders")]
        [Tooltip("One-state seated controller built by TrafficRiderBuilder. Empty keeps the prefab's own controller.")]
        [SerializeField] private RuntimeAnimatorController _riderController;

        public int Count => _prefabs?.Length ?? 0;

        public GameObject PrefabAt(int index) => _prefabs[index];

        /// <summary>
        ///     Stable id of a catalog entry: the prefab's asset name. This is the id the population layer
        ///     passes to <see cref="CrowdSimulation.EnqueueSpawn" />; null for a missing entry.
        /// </summary>
        public string BodyIdAt(int index)
        {
            if (_prefabs == null || index < 0 || index >= _prefabs.Length) return null;
            var prefab = _prefabs[index];
            return prefab != null ? prefab.name : null;
        }

        /// <summary>
        ///     Index of the entry whose <see cref="BodyIdAt" /> matches, or -1 when no entry does. Ordinal
        ///     comparison, so an id is never matched case-insensitively by accident.
        /// </summary>
        public int IndexOfBodyId(string bodyId)
        {
            if (string.IsNullOrEmpty(bodyId) || _prefabs == null) return -1;

            for (var i = 0; i < _prefabs.Length; i++)
            {
                var prefab = _prefabs[i];
                if (prefab != null && string.Equals(prefab.name, bodyId, StringComparison.Ordinal)) return i;
            }

            return -1;
        }

        /// <summary>Null until the locomotion builder has run; the visual then keeps the old controller path.</summary>
        public RuntimeAnimatorController CivilianLocomotionController => _civilianLocomotionController;

        /// <summary>Null until TrafficRiderBuilder has run; traffic riders then keep the prefab's controller.</summary>
        public RuntimeAnimatorController RiderController => _riderController;

        /// <summary>Measured walk clip speed, with the builder's fallback when the measurement failed.</summary>
        public float WalkClipSpeedMetersPerSecond => _walkClipSpeedMetersPerSecond > 0.05f
            ? _walkClipSpeedMetersPerSecond
            : CivilianLocomotion.FallbackWalkClipSpeedMetersPerSecond;

        /// <summary>Measured run clip speed, with the builder's fallback when the measurement failed.</summary>
        public float RunClipSpeedMetersPerSecond => _runClipSpeedMetersPerSecond > 0.05f
            ? _runClipSpeedMetersPerSecond
            : CivilianLocomotion.FallbackRunClipSpeedMetersPerSecond;

        /// <summary>Editor-builder hook: replaces the prefab list before the asset is saved.</summary>
        public void SetPrefabs(GameObject[] prefabs)
        {
            _prefabs = prefabs != null && prefabs.Length > 0 ? prefabs : Array.Empty<GameObject>();
        }

        /// <summary>Editor-builder hook: stores the built controller and the measured clip speeds.</summary>
        public void SetCivilianLocomotion(RuntimeAnimatorController controller, float walkClipSpeedMetersPerSecond,
            float runClipSpeedMetersPerSecond)
        {
            _civilianLocomotionController = controller;
            _walkClipSpeedMetersPerSecond = walkClipSpeedMetersPerSecond > 0.05f
                ? walkClipSpeedMetersPerSecond
                : CivilianLocomotion.FallbackWalkClipSpeedMetersPerSecond;
            _runClipSpeedMetersPerSecond = runClipSpeedMetersPerSecond > 0.05f
                ? runClipSpeedMetersPerSecond
                : CivilianLocomotion.FallbackRunClipSpeedMetersPerSecond;
        }

        /// <summary>
        ///     Starts the single catalog load without blocking the frame. Unity's async request pumps its
        ///     deserialization off the main thread, so the ~560 ms synchronous load that used to happen in
        ///     <c>CivilianCrowdSystem.Awake</c> is spread and never stalls a frame. Returns null when the load
        ///     was already started (poll <see cref="TryTakeLoaded" />) or this is not the first attempt.
        /// </summary>
        public static ResourceRequest BeginLoadFromResources()
        {
            if (_loadAttempted) return null;

            _loadAttempted = true;
            _request = Resources.LoadAsync<CivilianCrowdCatalog>(ResourcesPath);
            return _request;
        }

        /// <summary>
        ///     True once the async load has finished. <paramref name="catalog" /> is the result (null when the
        ///     asset is missing), and the missing asset is logged once.
        /// </summary>
        public static bool TryTakeLoaded(out CivilianCrowdCatalog catalog)
        {
            catalog = _cached;

            // A synchronous load already ran in this session (editor tooling). Its result is final.
            if (_request == null) return _loadAttempted;

            if (!_request.isDone) return false;

            _cached = _request.asset as CivilianCrowdCatalog;
            _request = null;
            catalog = _cached;
            LogIfMissing(catalog);
            return true;
        }

        /// <summary>True when a load has been started and its result has not been taken yet.</summary>
        public static bool IsLoadInFlight => _request != null;

        private static void LogIfMissing(CivilianCrowdCatalog catalog)
        {
            if (catalog != null || _loggedMissing) return;

            _loggedMissing = true;
            Debug.Log("[CivilianCrowdCatalog] No catalog at Resources/" + ResourcesPath +
                      "; the civilian crowd stays empty.");
        }

        /// <summary>
        ///     Loads the single catalog under <c>Resources/World</c> once, synchronously. Kept for callers
        ///     that need it immediately (editor tools); the runtime uses <see cref="BeginLoadFromResources" />.
        /// </summary>
        public static CivilianCrowdCatalog LoadFromResources()
        {
            if (_loadAttempted) return _cached;

            _loadAttempted = true;
            _cached = Resources.Load<CivilianCrowdCatalog>(ResourcesPath);
            LogIfMissing(_cached);
            return _cached;
        }
    }
}
