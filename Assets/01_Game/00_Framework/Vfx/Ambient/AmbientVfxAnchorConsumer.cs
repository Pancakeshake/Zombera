using System;
using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     Registers the World Builder's per-tile anchor lists on tile ContentReady and releases them when the
    ///     tile unloads. Event-driven on purpose: there is no scene scan and no per-frame array sweep. All
    ///     storage is fixed at construction, and <see cref="Tick" /> is a steady-state no-op so a consumer tick
    ///     is allocation-free.
    ///
    ///     Caps are layered: the ambient budget (12 live handles from this consumer, leaving room for the six
    ///     corpse flies and the dust-mote emitter under the category's 20), a kind cap (flies 4, steam 4,
    ///     smoke 6) and a per-tile cap (4). Garbage clouds also take a permit from
    ///     <see cref="AmbientVfxFlyBudget" />, the same six-permit pool corpse flies use, so the design's
    ///     "cap 6" holds across both producers.
    /// </summary>
    public sealed class AmbientVfxAnchorConsumer : IDisposable
    {
        public const int MaxLiveHandles = 12;
        public const int MaxGarbageHandles = 4;
        public const int MaxVentHandles = 4;
        public const int MaxSmokeHandles = 6;
        public const int MaxHandlesPerTile = 4;

        public const float GarbageRangeMeters = 40f;
        public const float VentMaxDistanceMeters = 60f;
        public const float SmokeMinDistanceMeters = 150f;

        private const int TileCapacity = 64;
        private const int EntryCapacity = 32;
        private const float ReleaseFadeSeconds = 1f;

        private readonly IAmbientVfxAnchorEvents _events;
        private readonly IAmbientVfxAnchorProvider _provider;
        private readonly IAmbientVfxAnchorBackend _backend;
        private readonly Func<Vector3> _cameraPosition;
        private readonly Action<string> _log;

        private readonly AmbientVfxTileKey[] _tiles = new AmbientVfxTileKey[TileCapacity];
        private readonly VfxHandle[] _handles = new VfxHandle[EntryCapacity];
        private readonly AmbientVfxTileKey[] _handleTiles = new AmbientVfxTileKey[EntryCapacity];
        private readonly AmbientVfxKind[] _handleKinds = new AmbientVfxKind[EntryCapacity];

        private int _tileCount;
        private int _handleCount;
        private VfxKey _fliesKey;
        private VfxKey _steamKey;
        private VfxKey _smokeKey;
        private bool _keysCached;
        private bool _disposed;
        private bool _loggedRegistered;
        private bool _loggedMissing;
        private float _lastTick;

        public AmbientVfxAnchorConsumer(
            IAmbientVfxAnchorEvents events,
            IAmbientVfxAnchorProvider provider,
            IAmbientVfxAnchorBackend backend,
            Func<Vector3> cameraPosition = null,
            Action<string> log = null)
        {
            _events = events;
            _provider = provider;
            _backend = backend;
            _cameraPosition = cameraPosition;
            _log = log;

            if (_events == null) return;
            _events.ContentReady += HandleContentReady;
            _events.TileUnloading += HandleTileUnloading;
        }

        public int LiveHandleCount => _handleCount;

        public int RegisteredTileCount => _tileCount;

        public float LastTick => _lastTick;

        public bool IsTileRegistered(AmbientVfxTileKey tile)
        {
            for (var i = 0; i < _tileCount; i++)
            {
                if (_tiles[i] == tile) return true;
            }

            return false;
        }

        public int LiveHandleCountOf(AmbientVfxKind kind)
        {
            var count = 0;
            for (var i = 0; i < _handleCount; i++)
            {
                if (_handleKinds[i] == kind) count++;
            }

            return count;
        }

        public bool TryGetHandle(AmbientVfxTileKey tile, AmbientVfxKind kind, out VfxHandle handle)
        {
            for (var i = 0; i < _handleCount; i++)
            {
                if (_handleTiles[i] != tile || _handleKinds[i] != kind) continue;
                handle = _handles[i];
                return handle.IsValid;
            }

            handle = default;
            return false;
        }

        /// <summary>Steady-state maintenance: anchors are static, so this only anchors the diagnostic clock.</summary>
        public void Tick(float now) => _lastTick = now;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_events != null)
            {
                _events.ContentReady -= HandleContentReady;
                _events.TileUnloading -= HandleTileUnloading;
            }

            ReleaseAll();
            _tileCount = 0;
        }

        private void HandleContentReady(AmbientVfxTileKey tile)
        {
            if (_disposed || IsTileRegistered(tile)) return;
            TrackTile(tile);
            if (_provider == null || !_provider.TryGetAnchors(tile, out var anchors) || anchors == null)
            {
                LogMissingOnce(tile);
                return;
            }

            var hasCamera = TryGetCamera(out var camera);
            for (var i = 0; i < anchors.Count; i++)
            {
                if (CountHandlesForTile(tile) >= MaxHandlesPerTile) break;
                var anchor = anchors[i];
                if (!CanAcquire(anchor.Kind, anchor.Position, camera, hasCamera)) continue;
                if (!TryAcquire(anchor, out var handle)) continue;
                if (AddEntry(tile, anchor.Kind, handle)) LogRegisteredOnce();
                else ReleaseHandle(handle, anchor.Kind);
            }
        }

        private void HandleTileUnloading(AmbientVfxTileKey tile)
        {
            if (_disposed) return;
            ReleaseTile(tile);
            UntrackTile(tile);
        }

        private bool TryAcquire(in AmbientVfxAnchor anchor, out VfxHandle handle)
        {
            handle = default;
            if (_backend == null || _handleCount >= MaxLiveHandles) return false;
            if (LiveHandleCountOf(anchor.Kind) >= MaxForKind(anchor.Kind)) return false;
            if (!TryGetKey(anchor.Kind, out var key)) return false;

            var reservedFly = anchor.Kind == AmbientVfxKind.Garbage;
            if (reservedFly && !AmbientVfxFlyBudget.TryReserve()) return false;

            var rotation = YawRotation(anchor.Yaw);
            if (_backend.TryAcquire(key, anchor.Position, rotation, VfxPriority.Ambient, out handle)) return true;

            if (reservedFly) AmbientVfxFlyBudget.Release();
            return false;
        }

        private bool TryGetKey(AmbientVfxKind kind, out VfxKey key)
        {
            if (!_keysCached)
            {
                _fliesKey = _backend.Key(AmbientVfxAnchorRules.KeyFor(AmbientVfxKind.Garbage));
                _steamKey = _backend.Key(AmbientVfxAnchorRules.KeyFor(AmbientVfxKind.Vent));
                _smokeKey = _backend.Key(AmbientVfxAnchorRules.KeyFor(AmbientVfxKind.BurningCity));
                _keysCached = true;
            }

            switch (kind)
            {
                case AmbientVfxKind.Garbage: key = _fliesKey; return true;
                case AmbientVfxKind.Vent: key = _steamKey; return true;
                case AmbientVfxKind.BurningCity: key = _smokeKey; return true;
                default: key = default; return false;
            }
        }

        private bool CanAcquire(AmbientVfxKind kind, Vector3 position, Vector3 camera, bool hasCamera)
        {
            if (!hasCamera) return true;
            var distance = VfxLodPolicy.ScreenDistance(camera, position);
            switch (kind)
            {
                case AmbientVfxKind.Garbage: return distance <= GarbageRangeMeters;
                case AmbientVfxKind.Vent: return distance <= VentMaxDistanceMeters;
                case AmbientVfxKind.BurningCity: return distance >= SmokeMinDistanceMeters;
                default: return false;
            }
        }

        private bool TryGetCamera(out Vector3 position)
        {
            if (_cameraPosition == null)
            {
                position = default;
                return false;
            }

            position = _cameraPosition();
            return true;
        }

        private bool AddEntry(AmbientVfxTileKey tile, AmbientVfxKind kind, VfxHandle handle)
        {
            for (var i = 0; i < EntryCapacity; i++)
            {
                if (_handles[i].IsValid) continue;
                _handles[i] = handle;
                _handleTiles[i] = tile;
                _handleKinds[i] = kind;
                _handleCount++;
                return true;
            }

            return false;
        }

        private void ReleaseHandle(VfxHandle handle, AmbientVfxKind kind)
        {
            if (kind == AmbientVfxKind.Garbage) AmbientVfxFlyBudget.Release();
            if (_backend != null) _backend.Release(handle, ReleaseFadeSeconds);
        }

        private void ReleaseTile(AmbientVfxTileKey tile)
        {
            var index = 0;
            while (index < _handleCount)
            {
                if (_handleTiles[index] != tile)
                {
                    index++;
                    continue;
                }

                ReleaseEntry(index);
            }
        }

        private void ReleaseAll()
        {
            for (var i = 0; i < _handleCount; i++) ReleaseHandle(_handles[i], _handleKinds[i]);
            ClearEntries();
        }

        private void ReleaseEntry(int index)
        {
            ReleaseHandle(_handles[index], _handleKinds[index]);
            _handleCount--;
            _handles[index] = _handles[_handleCount];
            _handleTiles[index] = _handleTiles[_handleCount];
            _handleKinds[index] = _handleKinds[_handleCount];
            _handles[_handleCount] = default;
            _handleTiles[_handleCount] = default;
            _handleKinds[_handleCount] = default;
        }

        private void ClearEntries()
        {
            for (var i = 0; i < EntryCapacity; i++)
            {
                _handles[i] = default;
                _handleTiles[i] = default;
                _handleKinds[i] = default;
            }

            _handleCount = 0;
        }

        private int CountHandlesForTile(AmbientVfxTileKey tile)
        {
            var count = 0;
            for (var i = 0; i < _handleCount; i++)
            {
                if (_handleTiles[i] == tile) count++;
            }

            return count;
        }

        private void TrackTile(AmbientVfxTileKey tile)
        {
            if (_tileCount >= TileCapacity) return;
            _tiles[_tileCount] = tile;
            _tileCount++;
        }

        private void UntrackTile(AmbientVfxTileKey tile)
        {
            for (var i = 0; i < _tileCount; i++)
            {
                if (_tiles[i] != tile) continue;
                _tileCount--;
                _tiles[i] = _tiles[_tileCount];
                _tiles[_tileCount] = default;
                return;
            }
        }

        private static int MaxForKind(AmbientVfxKind kind)
        {
            switch (kind)
            {
                case AmbientVfxKind.Garbage: return MaxGarbageHandles;
                case AmbientVfxKind.Vent: return MaxVentHandles;
                case AmbientVfxKind.BurningCity: return MaxSmokeHandles;
                default: return 0;
            }
        }

        /// <summary>
        ///     Builds the yaw rotation with plain trigonometry instead of Quaternion.Euler. The constructor is
        ///     pure (and callable in the offline test host), while Euler/AngleAxis are Unity ECall methods.
        /// </summary>
        private static Quaternion YawRotation(float yawDegrees)
        {
            var halfRadians = yawDegrees * 0.5f * (float)(Math.PI / 180.0);
            var sin = (float)Math.Sin(halfRadians);
            var cos = (float)Math.Cos(halfRadians);
            return new Quaternion(0f, sin, 0f, cos);
        }

        private void LogRegisteredOnce()
        {
            if (_loggedRegistered) return;
            _loggedRegistered = true;
            _log?.Invoke("[Vfx] Ambient anchors active; live handles are capped at " + MaxLiveHandles + ".");
        }

        private void LogMissingOnce(AmbientVfxTileKey tile)
        {
            if (_loggedMissing) return;
            _loggedMissing = true;
            _log?.Invoke("[Vfx] Ambient anchors: no anchor list for tile " + tile + ".");
        }
    }
}
