// Fortification host (PLAN §3.2, coordination.md "House Interiors FINAL").
//
// Records are keyed by (HouseOwnershipStore.BuildStableKey, OpeningKind, index) — never a runtime house id. The
// host translates that key into a pose through HouseRegistry.TryGetDoorWorld / TryGetWindowWorld /
// TryGetWallSegmentWorld and re-poses on every HouseRegistered event, which is what a proxy<->real swap raises.
// House Interiors owns the door barricade bool and the house mesh; we own the record, hp/tier and the visual, and
// the visual is spawned through IFortificationPieceResolver (real prefabs arrive in B3).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.Interiors;

namespace Zombera.World.Building
{
    /// <summary>Scene-visible owner of fortification records and their re-attach on house registration.</summary>
    [DisallowMultipleComponent]
    public sealed class FortificationHost : MonoBehaviour
    {
        private static bool _autoCreateLogged;
        private static FortificationHost _instance;

        [Header("Pieces (B3 prefabs)")]
        [SerializeField] private PrefabFortificationPieceResolver _pieceResolver;

        [SerializeField] private Transform _pieceRoot;

        [Header("Pose (PLAN §3.2)")]
        [SerializeField] [Min(0f)] private float _windowSillHeightMeters = 1.2f;
        [SerializeField] [Min(0f)] private float _openingOutsetMeters = 0.08f;
        [SerializeField] [Min(0f)] private float _wallPlateCentreHeightMeters = 1.5f;
        [SerializeField] [Min(0f)] private float _wallPlateOutsetMeters = 0.05f;

        private readonly Dictionary<FortificationKey, FortificationEntry> _entries = new(64);

        // Runtime caches only: HouseRegistry has no key->id lookup, so the id is remembered from registration and
        // used once to pose. Records themselves never store it.
        private readonly Dictionary<string, int> _houseIdByKey = new(64);
        private readonly Dictionary<int, string> _keyByHouseId = new(64);

        private Transform _runtimePieceRoot;

        /// <summary>The live host, or null before the world creates one.</summary>
        public static FortificationHost Instance => _instance;

        /// <summary>Number of live fortification records.</summary>
        public int Count => _entries.Count;

        /// <summary>Idempotent one-time auto-add for hosts that cannot hold a scene reference.</summary>
        public static FortificationHost EnsureInstance()
        {
            if (_instance != null) return _instance;
            return BuildingHostState.CreateHost<FortificationHost>("[FortificationHost]", ref _autoCreateLogged);
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Debug.LogWarning("[FortificationHost] duplicate host ignored; one per world is expected.", this);
                enabled = false;
                return;
            }

            _instance = this;
        }

        private void OnEnable()
        {
            HouseRegistry.HouseRegistered += OnHouseRegistered;
            HouseRegistry.HouseUnregistered += OnHouseUnregistered;
            ReposeCached();
        }

        private void OnDisable()
        {
            HouseRegistry.HouseRegistered -= OnHouseRegistered;
            HouseRegistry.HouseUnregistered -= OnHouseUnregistered;
        }

        private void OnDestroy()
        {
            HouseRegistry.HouseRegistered -= OnHouseRegistered;
            HouseRegistry.HouseUnregistered -= OnHouseUnregistered;
            DestroyAllPieces();
            if (_instance == this) _instance = null;
        }

        // ---------------------------------------------------------------- attach

        /// <summary>Barricades one door by stable key; queues the pending bool when the house is not registered.</summary>
        public bool TryAttachDoorBarricade(
            string houseKey,
            int doorIndex,
            byte tier,
            float hp,
            out FortificationRecord record,
            StructureId structureId = default,
            int liveHouseId = 0) =>
            TryAttach(new FortificationKey(houseKey, OpeningKind.Door, doorIndex), tier, hp, structureId,
                liveHouseId, out record);

        /// <summary>Boards one window; the pose needs a live house and is re-applied on every registration.</summary>
        public bool TryAttachWindowBoards(
            string houseKey,
            int windowIndex,
            byte tier,
            float hp,
            out FortificationRecord record,
            StructureId structureId = default,
            int liveHouseId = 0) =>
            TryAttach(new FortificationKey(houseKey, OpeningKind.Window, windowIndex), tier, hp, structureId,
                liveHouseId, out record);

        /// <summary>Plates one exterior solid wall segment; the pose needs a live house.</summary>
        public bool TryAttachWallPlate(
            string houseKey,
            int wallSegmentIndex,
            byte tier,
            float hp,
            out FortificationRecord record,
            StructureId structureId = default,
            int liveHouseId = 0) =>
            TryAttach(new FortificationKey(houseKey, OpeningKind.WallSegment, wallSegmentIndex), tier, hp,
                structureId, liveHouseId, out record);

        private bool TryAttach(
            FortificationKey key,
            byte tier,
            float hp,
            StructureId structureId,
            int liveHouseId,
            out FortificationRecord record)
        {
            record = null;
            if (!key.IsValid || !BuildingHostState.IsWorldLive()) return false;
            if (_entries.ContainsKey(key)) return false;

            record = new FortificationRecord(key.HouseKey, key.OpeningKind, key.Index, structureId, tier,
                Mathf.Max(0f, hp));
            var entry = new FortificationEntry(key, record);
            _entries.Add(key, entry);

            if (key.OpeningKind == OpeningKind.Door)
            {
                ApplyDoorBarricade(key, true);
                entry.BarricadeApplied = true;
            }

            PoseIfPossible(entry, liveHouseId);
            return true;
        }

        // ---------------------------------------------------------------- remove

        /// <summary>Clears a deconstructed piece; a door barricade bool is cleared too (PLAN §3.2).</summary>
        public bool RemoveDeconstructed(string houseKey, OpeningKind kind, int index) =>
            RemoveEntry(new FortificationKey(houseKey, kind, index));

        /// <summary>Clears a breached piece (hp reached 0); the record is removed and the door bool released.</summary>
        public bool RemoveBreached(string houseKey, OpeningKind kind, int index) =>
            RemoveEntry(new FortificationKey(houseKey, kind, index));

        private bool RemoveEntry(FortificationKey key)
        {
            if (!_entries.TryGetValue(key, out var entry)) return false;

            _entries.Remove(key);
            if (key.OpeningKind == OpeningKind.Door)
            {
                ApplyDoorBarricade(key, false);
                entry.BarricadeApplied = false;
            }

            DestroyPiece(entry);
            return true;
        }

        /// <summary>Reads a record without exposing the dictionary.</summary>
        public bool TryGetRecord(string houseKey, OpeningKind kind, int index, out FortificationRecord record)
        {
            if (_entries.TryGetValue(new FortificationKey(houseKey, kind, index), out var entry))
            {
                record = entry.Record;
                return true;
            }

            record = null;
            return false;
        }

        // ---------------------------------------------------------------- house lifecycle re-attach

        private void OnHouseRegistered(int houseId)
        {
            var key = HouseRegistry.GetHouseSaveKey(houseId);
            if (string.IsNullOrEmpty(key)) return;

            _houseIdByKey[key] = houseId;
            _keyByHouseId[houseId] = key;
            foreach (var entry in _entries.Values) Reattach(entry, key, houseId);
        }

        /// <summary>Re-enable path: the cache survived, so every record can be posed again without an event.</summary>
        private void ReposeCached()
        {
            foreach (var entry in _entries.Values)
            {
                if (_houseIdByKey.TryGetValue(entry.Key.HouseKey, out var houseId)) Pose(entry, houseId);
            }
        }

        private void Reattach(FortificationEntry entry, string houseKey, int houseId)
        {
            if (!string.Equals(entry.Key.HouseKey, houseKey, StringComparison.Ordinal)) return;

            if (entry.Key.OpeningKind == OpeningKind.Door) ApplyDoorBarricade(entry.Key, true);
            Pose(entry, houseId);
        }

        private void OnHouseUnregistered(int houseId)
        {
            if (!_keyByHouseId.TryGetValue(houseId, out var key)) return;

            _keyByHouseId.Remove(houseId);
            _houseIdByKey.Remove(key);
            foreach (var entry in _entries.Values)
            {
                if (string.Equals(entry.Key.HouseKey, key, StringComparison.Ordinal)) DestroyPiece(entry);
            }
        }

        private static void ApplyDoorBarricade(FortificationKey key, bool barricaded)
        {
            if (HouseRegistry.SetDoorBarricaded(key.HouseKey, key.Index, barricaded)) return;
            HouseRegistry.SetPendingDoorBarricade(key.HouseKey, key.Index, barricaded);
        }

        // ---------------------------------------------------------------- pose

        private void PoseIfPossible(FortificationEntry entry, int liveHouseId)
        {
            var houseId = ResolveHouseId(entry.Key.HouseKey, liveHouseId);
            if (houseId == 0) return;
            Pose(entry, houseId);
        }

        /// <summary>Prefers the caller's live id (validated against the key), then the registration cache.</summary>
        private int ResolveHouseId(string houseKey, int hint)
        {
            if (hint > 0 &&
                string.Equals(HouseRegistry.GetHouseSaveKey(hint), houseKey, StringComparison.Ordinal)) return hint;
            return _houseIdByKey.TryGetValue(houseKey, out var cached) ? cached : 0;
        }

        private void Pose(FortificationEntry entry, int houseId)
        {
            if (!TryGetPose(entry, houseId, out var position, out var rotation, out var scale)) return;

            var piece = EnsurePiece(entry);
            if (piece == null) return;

            piece.transform.SetPositionAndRotation(position, rotation);
            piece.transform.localScale = scale;
            entry.HasPose = true;
        }

        private bool TryGetPose(
            FortificationEntry entry,
            int houseId,
            out Vector3 position,
            out Quaternion rotation,
            out Vector3 scale)
        {
            switch (entry.Key.OpeningKind)
            {
                case OpeningKind.Window:
                    scale = Vector3.one;
                    return TryGetWindowPose(entry.Key.Index, houseId, out position, out rotation);
                case OpeningKind.WallSegment:
                    return TryGetWallPose(entry.Key.Index, houseId, out position, out rotation, out scale);
                case OpeningKind.Door:
                    scale = Vector3.one;
                    return TryGetDoorPose(entry.Key.Index, houseId, out position, out rotation);
                default:
                    position = Vector3.zero;
                    rotation = Quaternion.identity;
                    scale = Vector3.one;
                    return false;
            }
        }

        private bool TryGetDoorPose(int doorIndex, int houseId, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (!TryGetInstance(houseId, out var instance)) return false;
            if (!instance.TryGetDoorWorld(doorIndex, out var centre, out var outward)) return false;

            position = centre + outward * _openingOutsetMeters;
            rotation = FacingRotation(-outward);
            return true;
        }

        private bool TryGetWindowPose(int windowIndex, int houseId, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (!HouseRegistry.TryGetWindowWorld(houseId, windowIndex, out var centre, out var outward)) return false;

            position = centre + Vector3.up * _windowSillHeightMeters + outward * _openingOutsetMeters;
            rotation = FacingRotation(-outward);
            return true;
        }

        private bool TryGetWallPose(
            int wallIndex,
            int houseId,
            out Vector3 position,
            out Quaternion rotation,
            out Vector3 scale)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            scale = Vector3.one;
            if (!HouseRegistry.TryGetWallSegmentWorld(houseId, wallIndex, out var centre, out var outward,
                    out var width)) return false;

            position = centre + Vector3.up * _wallPlateCentreHeightMeters + outward * _wallPlateOutsetMeters;
            rotation = FacingRotation(outward);
            scale = new Vector3(Mathf.Max(0.01f, width), 1f, 1f);
            return true;
        }

        private static bool TryGetInstance(int houseId, out HouseInstance instance)
        {
            instance = null;
            if (!HouseRegistry.TryGetHouse(houseId, out var handle)) return false;
            instance = handle.Instance;
            return instance != null;
        }

        private static Quaternion FacingRotation(Vector3 forward) =>
            forward.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(forward.normalized, Vector3.up) : Quaternion.identity;

        // ---------------------------------------------------------------- visuals

        private GameObject EnsurePiece(FortificationEntry entry)
        {
            if (entry.Piece != null) return entry.Piece;

            IFortificationPieceResolver resolver = _pieceResolver;
            if (resolver == null || !resolver.TryResolve(entry.Key.OpeningKind, out var prefab) || prefab == null)
                return null;

            var piece = Instantiate(prefab, EnsurePieceRoot());
            piece.name = "Fortify_" + entry.Key.OpeningKind + "_" + entry.Key.Index;
            entry.Piece = piece;
            return piece;
        }

        private Transform EnsurePieceRoot()
        {
            if (_pieceRoot != null) return _pieceRoot;
            if (_runtimePieceRoot != null) return _runtimePieceRoot;

            var go = new GameObject("Fortifications");
            go.transform.SetParent(transform, false);
            _runtimePieceRoot = go.transform;
            Debug.Log("[FortificationHost] created a runtime 'Fortifications' root; assign _pieceRoot to control it.",
                this);
            return _runtimePieceRoot;
        }

        private static void DestroyPiece(FortificationEntry entry)
        {
            if (entry.Piece != null) Destroy(entry.Piece);
            entry.Piece = null;
            entry.HasPose = false;
        }

        private void DestroyAllPieces()
        {
            foreach (var entry in _entries.Values) DestroyPiece(entry);
            _entries.Clear();
            _houseIdByKey.Clear();
            _keyByHouseId.Clear();
        }
    }
}
