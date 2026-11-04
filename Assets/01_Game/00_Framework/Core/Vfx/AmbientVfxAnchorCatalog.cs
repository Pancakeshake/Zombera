using System;
using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>Reads the per-tile list a World Builder run produced. Implemented by the serialized catalog.</summary>
    public interface IAmbientVfxAnchorProvider
    {
        bool TryGetAnchors(AmbientVfxTileKey tile, out AmbientVfxAnchorList anchors);
    }

    /// <summary>
    ///     Runtime-side tile signals, kept independent of World Builder types so the consumer is testable with a
    ///     fake. The Bridges host raises it from IWorldTileGameplayEvents / WorldTileStreamSource.
    /// </summary>
    public interface IAmbientVfxAnchorEvents
    {
        event Action<AmbientVfxTileKey> ContentReady;

        event Action<AmbientVfxTileKey> TileUnloading;
    }

    /// <summary>
    ///     Acquisition seam. The shipped implementation forwards to <see cref="VfxService" />; tests and probes
    ///     can count handles without a director.
    /// </summary>
    public interface IAmbientVfxAnchorBackend
    {
        VfxKey Key(string keyId);

        bool TryAcquire(
            VfxKey key,
            Vector3 position,
            Quaternion rotation,
            VfxPriority priority,
            out VfxHandle handle);

        void Release(VfxHandle handle, float fadeOutSeconds);
    }

    /// <summary>
    ///     Per-tile anchor set produced by the stage and carried by World Builder output. Plain serializable
    ///     arrays only: no scene objects, no dictionaries (Unity cannot serialize them), no per-lookup garbage.
    /// </summary>
    [Serializable]
    public sealed class AmbientVfxAnchorCatalog : IAmbientVfxAnchorProvider
    {
        [SerializeField] private AmbientVfxTileKey[] _tileKeys = new AmbientVfxTileKey[0];
        [SerializeField] private AmbientVfxAnchorList[] _tiles = new AmbientVfxAnchorList[0];
        [SerializeField] private int _count;

        public int TileCount => _count;

        public int AnchorCount
        {
            get
            {
                var total = 0;
                for (var i = 0; i < _count; i++) total += _tiles[i] != null ? _tiles[i].Count : 0;
                return total;
            }
        }

        public bool TryGetAnchors(AmbientVfxTileKey tile, out AmbientVfxAnchorList anchors)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_tileKeys[i] != tile) continue;
                anchors = _tiles[i];
                return anchors != null;
            }

            anchors = null;
            return false;
        }

        /// <summary>Returns the tile's list, adding it on first use. Growth is build-time only.</summary>
        public AmbientVfxAnchorList GetOrAdd(AmbientVfxTileKey tile, int capacity = AmbientVfxAnchorList.DefaultCapacity)
        {
            if (TryGetAnchors(tile, out var existing)) return existing;

            if (_count >= _tileKeys.Length) Grow(_count + 1);
            var list = new AmbientVfxAnchorList(capacity);
            _tileKeys[_count] = tile;
            _tiles[_count] = list;
            _count++;
            return list;
        }

        public void Clear()
        {
            for (var i = 0; i < _count; i++) _tiles[i] = null;
            _count = 0;
        }

        private void Grow(int minimum)
        {
            var size = _tileKeys.Length < 4 ? 4 : _tileKeys.Length * 2;
            while (size < minimum) size *= 2;
            Array.Resize(ref _tileKeys, size);
            Array.Resize(ref _tiles, size);
        }
    }
}
