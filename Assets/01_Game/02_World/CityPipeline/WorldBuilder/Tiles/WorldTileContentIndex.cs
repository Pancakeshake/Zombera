using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder.Tiles
{
    /// <summary>
    ///     Records which generated GameObjects belong to which world tile, so a tile can be switched on or
    ///     off as a unit without destroying anything. It is the single owner of tile activation of build
    ///     content: everything else (the grouping pass, the spawn-region A/B lever) only decides WHAT belongs
    ///     to a tile, never when that tile is visible.
    ///
    ///     The index is serialized on the builder root so the assignment survives a scene save, and it is
    ///     deliberately split per KIND rather than per object: terrains follow a padded keep rect while
    ///     content and spanning objects follow the unpadded one, because hiding the ground one tile early
    ///     leaves a visible edge at the city boundary.
    /// </summary>
    public sealed class WorldTileContentIndex : MonoBehaviour
    {
        /// <summary>Every bucket the grouping pass creates is named "Tile_{X}_{Z}".</summary>
        public const string BucketPrefix = "Tile_";

        private const float DefaultTileSizeMeters = 1000f;

        [SerializeField] private Vector2 _originXZ;
        [SerializeField] private float _tileSizeMeters = DefaultTileSizeMeters;
        [SerializeField] private List<TileEntry> _tiles = new();
        [SerializeField] private List<SpanningEntry> _spanning = new();

        // Transient, rebuilt lazily. Deliberately not serialized: a dictionary is not a Unity serializable
        // type, and the lists above are the asset of record.
        private Dictionary<WorldTileCoord, TileEntry> _byCoord;

        /// <summary>
        ///     Increments whenever the recorded MEMBERSHIP changes: configure, clear, add terrain/content/spanning.
        ///     The NavMesh blocker registry rebuilds on a change of this value and does nothing otherwise, so it
        ///     never polls.
        /// </summary>
        /// <remarks>
        ///     Activation is deliberately NOT a change. Toggling a content root's active state does not alter which
        ///     colliders belong to the tile - the registry is activation-independent by design - so a version bump
        ///     there would rebuild a 50k-collider registry on every streaming pass for no new information.
        /// </remarks>
        public int Version { get; private set; }

        /// <summary>World XZ of the min corner of tile (0,0).</summary>
        public Vector2 OriginXZ => _originXZ;

        /// <summary>Side length of one tile, 1000 m by default.</summary>
        public float TileSizeMeters => _tileSizeMeters;

        /// <summary>Tiles with at least one live terrain or content member.</summary>
        public int TileCount
        {
            get
            {
                var count = 0;
                for (var i = 0; i < _tiles.Count; i++)
                {
                    if (HasLiveMember(_tiles[i])) { count++; }
                }
                return count;
            }
        }

        /// <summary>Live terrain + content members across every tile.</summary>
        public int MemberCount
        {
            get
            {
                var count = 0;
                for (var i = 0; i < _tiles.Count; i++)
                {
                    count += CountLive(_tiles[i].Terrains);
                    count += CountLive(_tiles[i].Content);
                }
                return count;
            }
        }

        /// <summary>Live spanning objects (objects whose own bounds may cross a tile seam).</summary>
        public int SpanningCount
        {
            get
            {
                var count = 0;
                for (var i = 0; i < _spanning.Count; i++)
                {
                    if (_spanning[i].Target != null) { count++; }
                }
                return count;
            }
        }

        /// <summary>
        ///     Recorded tile entries, one per bucket the grouping pass created. This is the raw list count, so
        ///     entries whose members were all destroyed still count; <see cref="TileCount" /> is the live count.
        /// </summary>
        public int TileEntryCount => _tiles.Count;

        /// <summary>Coordinate of one recorded tile entry, or the default coord when the index is out of range.</summary>
        public WorldTileCoord GetTileCoord(int entryIndex)
        {
            if (entryIndex < 0 || entryIndex >= _tiles.Count) { return default; }
            return _tiles[entryIndex].Coord;
        }

        /// <summary>
        ///     Clears <paramref name="buffer" /> and copies the live terrain members of one tile entry into it.
        ///     A null buffer or an out-of-range index leaves the buffer empty. The caller owns the buffer.
        /// </summary>
        public void CopyTerrains(int entryIndex, List<GameObject> buffer)
        {
            if (buffer == null) { return; }
            buffer.Clear();
            if (entryIndex < 0 || entryIndex >= _tiles.Count) { return; }
            CopyLive(_tiles[entryIndex].Terrains, buffer);
        }

        /// <summary>
        ///     Clears <paramref name="buffer" /> and copies the live content members of one tile entry into it.
        ///     A null buffer or an out-of-range index leaves the buffer empty. The caller owns the buffer.
        /// </summary>
        public void CopyContent(int entryIndex, List<GameObject> buffer)
        {
            if (buffer == null) { return; }
            buffer.Clear();
            if (entryIndex < 0 || entryIndex >= _tiles.Count) { return; }
            CopyLive(_tiles[entryIndex].Content, buffer);
        }

        /// <summary>Recorded spanning entries, including any whose target has since been destroyed.</summary>
        public int SpanningEntryCount => _spanning.Count;

        /// <summary>
        ///     The object and world bounds of one spanning entry. Returns null (with default bounds) when the
        ///     index is out of range, and a null object when the recorded object has been destroyed.
        /// </summary>
        public GameObject GetSpanning(int spanningIndex, out Rect boundsXZ)
        {
            boundsXZ = default;
            if (spanningIndex < 0 || spanningIndex >= _spanning.Count) { return null; }
            var entry = _spanning[spanningIndex];
            boundsXZ = entry.BoundsXZ;
            return entry.Target;
        }

        /// <summary>Sets the grid origin and tile size, discarding everything recorded so far.</summary>
        public void Configure(Vector2 originXZ, float tileSizeMeters)
        {
            Clear();
            _originXZ = originXZ;
            if (tileSizeMeters > 0f) { _tileSizeMeters = tileSizeMeters; }
            Version++;
        }

        /// <summary>Forgets every assignment. The origin and tile size are kept.</summary>
        public void Clear()
        {
            _tiles.Clear();
            _spanning.Clear();
            _byCoord = null;
            Version++;
        }

        /// <summary>Tile containing a world position, by flooring the offset from the origin.</summary>
        public WorldTileCoord CoordOf(Vector3 worldPosition)
        {
            var size = TileSizeOrFallback();
            var x = Mathf.FloorToInt((worldPosition.x - _originXZ.x) / size);
            var z = Mathf.FloorToInt((worldPosition.z - _originXZ.y) / size);
            return new WorldTileCoord(x, z);
        }

        /// <summary>The world XZ rectangle covered by one tile.</summary>
        public Rect TileRect(WorldTileCoord coord)
        {
            var size = TileSizeOrFallback();
            var xMin = _originXZ.x + coord.X * size;
            var zMin = _originXZ.y + coord.Z * size;
            return Rect.MinMaxRect(xMin, zMin, xMin + size, zMin + size);
        }

        /// <summary>
        ///     Adds a terrain tile. Terrains are not reparented; this only records the assignment. No duplicate
        ///     check: the grouping pass always starts from <see cref="Configure" />, and a per-add List.Contains
        ///     is quadratic in a tile holding thousands of road parts.
        /// </summary>
        public void AddTerrain(WorldTileCoord coord, GameObject terrainObject)
        {
            if (terrainObject == null) { return; }
            GetOrCreateTile(coord).Terrains.Add(terrainObject);
            Version++;
        }

        /// <summary>Adds a content object to a tile. Same no-duplicate-check contract as AddTerrain.</summary>
        public void AddContent(WorldTileCoord coord, GameObject contentObject)
        {
            if (contentObject == null) { return; }
            GetOrCreateTile(coord).Content.Add(contentObject);
            Version++;
        }

        /// <summary>Adds an object that crosses tile seams; it is tested by its own bounds, not by a tile.</summary>
        public void AddSpanning(GameObject spanningObject, Rect worldBoundsXZ)
        {
            if (spanningObject == null) { return; }
            _spanning.Add(new SpanningEntry(spanningObject, worldBoundsXZ));
            Version++;
        }

        /// <summary>
        ///     Activates content and spanning objects whose tile / bounds overlap <paramref name="keep" />,
        ///     and terrain whose tile overlaps that rect grown by <paramref name="terrainMarginMeters" />.
        ///     Nothing is destroyed; SetActive is only called when the state actually changes.
        /// </summary>
        public string ApplyKeepRect(Rect keep, float terrainMarginMeters)
        {
            var terrainKeep = Grow(keep, terrainMarginMeters);
            var tilesActive = ApplyTiles(keep, terrainKeep,
                out var contentOff, out var terrainOff, out var missing);

            ApplySpanning(keep, out var spanningOff, out var spanningMissing);
            missing += spanningMissing;

            var sb = new StringBuilder(128);
            sb.Append("tiles=").Append(tilesActive).Append('/').Append(TileCount);
            sb.Append(" contentOff=").Append(contentOff);
            sb.Append(" terrainOff=").Append(terrainOff);
            sb.Append(" spanningOff=").Append(spanningOff);
            sb.Append(" missing=").Append(missing);
            return sb.ToString();
        }

        /// <summary>Turns every live member and spanning object back on. Nothing is destroyed.</summary>
        public string ActivateAll()
        {
            var reactivated = 0;
            var missing = 0;

            for (var i = 0; i < _tiles.Count; i++)
            {
                ActivateMembers(_tiles[i].Terrains, ref reactivated, ref missing);
                ActivateMembers(_tiles[i].Content, ref reactivated, ref missing);
            }

            for (var i = 0; i < _spanning.Count; i++)
            {
                ActivateOne(_spanning[i].Target, ref reactivated, ref missing);
            }

            return "reactivated=" + reactivated + " missing=" + missing;
        }

        private int ApplyTiles(
            Rect keep, Rect terrainKeep, out int contentOff, out int terrainOff, out int missing)
        {
            var activeContentTiles = 0;
            contentOff = 0;
            terrainOff = 0;
            missing = 0;

            for (var i = 0; i < _tiles.Count; i++)
            {
                var entry = _tiles[i];
                var rect = TileRect(entry.Coord);
                var keepContent = rect.Overlaps(keep);
                var liveContent = ApplyMembers(entry.Content, keepContent, ref contentOff, ref missing);
                if (keepContent && liveContent > 0) { activeContentTiles++; }

                ApplyMembers(entry.Terrains, rect.Overlaps(terrainKeep), ref terrainOff, ref missing);
            }
            return activeContentTiles;
        }

        /// <summary>Applies one desired state to a member list; returns how many members were still alive.</summary>
        private static int ApplyMembers(
            List<GameObject> members, bool active, ref int switchedOff, ref int missing)
        {
            var live = 0;
            for (var i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member == null) { missing++; continue; }
                live++;

                if (member.activeSelf == active) { continue; }
                member.SetActive(active);
                if (!active) { switchedOff++; }
            }
            return live;
        }

        private void ApplySpanning(Rect keep, out int switchedOff, out int missing)
        {
            switchedOff = 0;
            missing = 0;

            for (var i = 0; i < _spanning.Count; i++)
            {
                var entry = _spanning[i];
                if (entry.Target == null) { missing++; continue; }

                var active = entry.BoundsXZ.Overlaps(keep);
                if (entry.Target.activeSelf == active) { continue; }
                entry.Target.SetActive(active);
                if (!active) { switchedOff++; }
            }
        }

        private static void ActivateMembers(
            List<GameObject> members, ref int reactivated, ref int missing)
        {
            for (var i = 0; i < members.Count; i++)
            {
                ActivateOne(members[i], ref reactivated, ref missing);
            }
        }

        private static void ActivateOne(GameObject target, ref int reactivated, ref int missing)
        {
            if (target == null) { missing++; return; }
            if (target.activeSelf) { return; }
            target.SetActive(true);
            reactivated++;
        }

        private static Rect Grow(Rect rect, float margin) =>
            Rect.MinMaxRect(rect.xMin - margin, rect.yMin - margin,
                            rect.xMax + margin, rect.yMax + margin);

        private float TileSizeOrFallback() =>
            _tileSizeMeters > 0f ? _tileSizeMeters : DefaultTileSizeMeters;

        private TileEntry GetOrCreateTile(WorldTileCoord coord)
        {
            if (_byCoord == null) { RebuildLookup(); }
            if (_byCoord.TryGetValue(coord, out var existing)) { return existing; }

            var entry = new TileEntry(coord.X, coord.Z);
            _tiles.Add(entry);
            _byCoord.Add(coord, entry);
            return entry;
        }

        private void RebuildLookup()
        {
            _byCoord = new Dictionary<WorldTileCoord, TileEntry>(_tiles.Count);
            for (var i = 0; i < _tiles.Count; i++)
            {
                var entry = _tiles[i];
                _byCoord[entry.Coord] = entry;
            }
        }

        private static bool HasLiveMember(TileEntry entry) =>
            CountLive(entry.Terrains) + CountLive(entry.Content) > 0;

        /// <summary>Appends the live members of one list to a caller-owned buffer.</summary>
        private static void CopyLive(List<GameObject> members, List<GameObject> buffer)
        {
            for (var i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member != null) { buffer.Add(member); }
            }
        }

        private static int CountLive(List<GameObject> members)
        {
            var count = 0;
            for (var i = 0; i < members.Count; i++)
            {
                if (members[i] != null) { count++; }
            }
            return count;
        }

        [Serializable]
        private sealed class TileEntry
        {
            [SerializeField] private int _x;
            [SerializeField] private int _z;
            [SerializeField] private List<GameObject> _terrains = new();
            [SerializeField] private List<GameObject> _content = new();

            public TileEntry() { }

            public TileEntry(int x, int z)
            {
                _x = x;
                _z = z;
            }

            public WorldTileCoord Coord => new(_x, _z);
            public List<GameObject> Terrains => _terrains;
            public List<GameObject> Content => _content;
        }

        [Serializable]
        private sealed class SpanningEntry
        {
            [SerializeField] private GameObject _target;
            [SerializeField] private Rect _boundsXZ;

            public SpanningEntry() { }

            public SpanningEntry(GameObject target, Rect boundsXZ)
            {
                _target = target;
                _boundsXZ = boundsXZ;
            }

            public GameObject Target => _target;
            public Rect BoundsXZ => _boundsXZ;
        }
    }
}
