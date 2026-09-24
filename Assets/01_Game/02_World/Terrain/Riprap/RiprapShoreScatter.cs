using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Riprap
{
    /// <summary>
    /// Scatters riprap (blasted-rock revetment) along the ocean waterline.
    ///
    /// Placement model
    /// ---------------
    /// A tile is scanned on a fixed candidate grid. Each candidate is resolved
    /// through <see cref="IWorldTerrainQuery"/>, and its *signed height above the
    /// water surface* is the only band test needed:
    ///
    ///     aboveWater = sample.HeightWorldY - sample.Water.SurfaceWorldY
    ///
    /// No waterline search is performed - HeightWorldY and Water.SurfaceWorldY are
    /// both already absolute, so the sign of their difference IS the shoreline.
    /// Candidates inside [_toeAboveWaterMeters, _crestAboveWaterMeters] form the
    /// berm; rock size is interpolated from large at the submerged toe to small at
    /// the dry crest, which is what makes the pile read as a graded revetment
    /// rather than a uniform line of boulders.
    ///
    /// Rendering
    /// ---------
    /// Rocks are NOT GameObjects. Instances are accumulated into CPU arrays and
    /// drawn with <c>Graphics.RenderMeshInstanced</c>, batched by library entry, so
    /// a whole shoreline costs one draw call per (mesh, material) pair. This is the
    /// first use of GPU instancing in the project, hence the deliberate separation
    /// in <c>RiprapShoreScatter.Rendering.cs</c>.
    ///
    /// Cost control
    /// ------------
    /// Every tile placement runs against an explicit operation budget that is
    /// decremented *inside* the sampling loop, and placement is capped per tile.
    /// Exhausting the budget stops the pass; it never keeps scanning.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Zombera/World/Riprap Shore Scatter")]
    public sealed partial class RiprapShoreScatter : MonoBehaviour
    {
        private const float LargeRockMinMeters = 1.00f;
        private const float SmallRockMaxMeters = 0.50f;

        [Header("Library")]
        [Tooltip("Rock prefabs (mesh + material). Built by the riprap kit under Terrain/Prefabs/Riprap.")]
        [SerializeField] private GameObject[] _rockPrefabs = Array.Empty<GameObject>();

        [Header("Shore band (signed metres above the water surface)")]
        [Tooltip("Seaward limit. Negative means the berm toe sits underwater.")]
        [SerializeField] private float _toeAboveWaterMeters = -1.10f;
        [Tooltip("Landward limit. The berm crest stops here.")]
        [SerializeField] private float _crestAboveWaterMeters = 2.20f;

        [Header("Rock grading")]
        [Tooltip("Scale multiplier at the submerged toe (heaviest course).")]
        [SerializeField] private float _toeScale = 1.00f;
        [Tooltip("Scale multiplier at the dry crest (lightest course).")]
        [SerializeField] private float _crestScale = 0.55f;
        [SerializeField] private Vector2 _scaleJitter = new Vector2(0.85f, 1.12f);

        [Header("Candidate grid")]
        [Tooltip("Spacing of the scan grid. Smaller finds more shore but costs more samples.")]
        [SerializeField] private float _candidateSpacingMeters = 1.50f;
        [Range(0f, 1f)]
        [Tooltip("Fraction of in-band candidates that actually receive a rock.")]
        [SerializeField] private float _density = 0.85f;
        [Tooltip("Reject candidates on terrain steeper than this.")]
        [SerializeField] private float _maxSlopeDegrees = 45f;

        [Header("Budget")]
        [Tooltip("Terrain samples allowed per tile placement pass.")]
        [SerializeField] private int _samplesPerTile = 6000;
        [Tooltip("Hard cap on rocks emitted per tile.")]
        [SerializeField] private int _maxRocksPerTile = 900;

        [Header("Water filter")]
        [Tooltip("Restrict riprap to ocean shoreline. Disable to also arm lakes and rivers.")]
        [SerializeField] private bool _oceanOnly = true;

        [Header("Streaming")]
        [Tooltip("Subscribe to world tile events and place per tile as it streams in.")]
        [SerializeField] private bool _followWorldTiles = true;
        [Tooltip("Explicit world builder. Preferred over the runtime lookup, per project " +
                 "convention of scene-visible references over hidden auto-wiring.")]
        [SerializeField] private WorldBuilderService _worldBuilderService;

        [Header("Determinism")]
        [SerializeField] private int _seed = 20260924;

        private readonly List<RockInstance> _instances = new List<RockInstance>(4096);
        private readonly List<RockEntry> _library = new List<RockEntry>(16);
        private readonly List<WorldTileCoord> _placedTiles = new List<WorldTileCoord>(64);

        private IWorldTerrainQuery _terrain;
        private WorldTileStreamSource _stream;
        private Action<WorldTileInfo> _tileHandler;
        private bool _libraryResolved;
        private bool _loggedMissingLibrary;
        private bool _terrainResolveAttempted;

        public int InstanceCount => _instances.Count;

        /// <summary>Read-only access to a placed instance, for verification and
        /// tooling. Returns false when the index is out of range.</summary>
        public bool TryGetInstance(int index, out Matrix4x4 matrix, out int libraryIndex)
        {
            if (index < 0 || index >= _instances.Count)
            {
                matrix = default;
                libraryIndex = -1;
                return false;
            }
            RockInstance instance = _instances[index];
            matrix = instance.Matrix;
            libraryIndex = instance.LibraryIndex;
            return true;
        }

        /// <summary>Maximum dimension of a resolved library entry, in metres.</summary>
        public float GetLibraryDimension(int libraryIndex)
        {
            if (libraryIndex < 0 || libraryIndex >= _library.Count)
            {
                return 0f;
            }
            return _library[libraryIndex].MaxDimensionMeters;
        }

        /// <summary>Rock instance keyed to a library entry. Kept as a struct so the
        /// whole list is one contiguous allocation.</summary>
        private struct RockInstance
        {
            public int LibraryIndex;
            public Matrix4x4 Matrix;
            public Vector4 Tint;
            public WorldTileCoord Tile;
        }

        private struct RockEntry
        {
            public Mesh Mesh;
            public Material Material;
            public float MaxDimensionMeters;
        }

        /// <summary>Sampling budget. Decremented inside the primitive, per the
        /// project rule that callers must not be trusted to check.</summary>
        private struct SampleBudget
        {
            private int _remaining;
            public bool Exhausted { get; private set; }

            public SampleBudget(int budget)
            {
                _remaining = budget < 0 ? 0 : budget;
                Exhausted = false;
            }

            public bool TryConsume()
            {
                if (_remaining <= 0)
                {
                    Exhausted = true;
                    return false;
                }
                _remaining--;
                return true;
            }
        }

        private void Awake()
        {
            ResolveLibrary();
        }

        private void OnEnable()
        {
            if (_followWorldTiles)
            {
                SubscribeTiles();
            }
        }

        private void OnDisable()
        {
            UnsubscribeTiles();
        }

        private void ResolveLibrary()
        {
            if (_libraryResolved)
            {
                return;
            }
            _libraryResolved = true;
            _library.Clear();

            if (_rockPrefabs == null || _rockPrefabs.Length == 0)
            {
                return;
            }

            for (int i = 0; i < _rockPrefabs.Length; i++)
            {
                GameObject prefab = _rockPrefabs[i];
                if (prefab == null)
                {
                    continue;
                }
                if (!prefab.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null)
                {
                    continue;
                }
                var renderer = prefab.GetComponent<MeshRenderer>();
                if (renderer == null || renderer.sharedMaterial == null)
                {
                    continue;
                }
                Vector3 size = filter.sharedMesh.bounds.size;
                _library.Add(new RockEntry
                {
                    Mesh = filter.sharedMesh,
                    Material = renderer.sharedMaterial,
                    MaxDimensionMeters = Mathf.Max(size.x, Mathf.Max(size.y, size.z))
                });
            }

            if (_library.Count == 0 && !_loggedMissingLibrary)
            {
                _loggedMissingLibrary = true;
                Debug.LogWarning("[RiprapShoreScatter] No usable rock prefabs resolved; nothing will be placed.", this);
            }
        }

        // ------------------------------------------------------------------
        // Placement
        // ------------------------------------------------------------------
        private bool TryResolveShorePoint(float worldX, float worldZ, ref SampleBudget budget,
                                          out WorldTerrainSample sample, out float courseT)
        {
            sample = default;
            courseT = 0f;
            if (!budget.TryConsume())
            {
                return false;
            }
            if (_terrain == null || !_terrain.TrySample(new Vector2(worldX, worldZ), out sample))
            {
                return false;
            }
            if (_oceanOnly && sample.Water.Class != WorldWaterClass.Ocean)
            {
                return false;
            }

            float aboveWater = sample.HeightWorldY - sample.Water.SurfaceWorldY;
            if (aboveWater < _toeAboveWaterMeters || aboveWater > _crestAboveWaterMeters)
            {
                return false;
            }
            if (sample.SlopeDegrees > _maxSlopeDegrees)
            {
                return false;
            }

            float span = _crestAboveWaterMeters - _toeAboveWaterMeters;
            courseT = span <= Mathf.Epsilon ? 0f : Mathf.Clamp01((aboveWater - _toeAboveWaterMeters) / span);
            return true;
        }

        /// <summary>Pick a library entry, biased large at the toe and small at the crest.</summary>
        private int PickLibraryIndex(float courseT, ref uint rng)
        {
            int large = -1;
            int medium = -1;
            int small = -1;
            int fallback = -1;

            for (int i = 0; i < _library.Count; i++)
            {
                if (fallback < 0)
                {
                    fallback = i;
                }
                float dim = _library[i].MaxDimensionMeters;
                if (dim >= LargeRockMinMeters && large < 0)
                {
                    large = i;
                }
                else if (dim < SmallRockMaxMeters && small < 0)
                {
                    small = i;
                }
                else if (medium < 0)
                {
                    medium = i;
                }
            }

            // courseT 0 = toe (want large), 1 = crest (want small)
            bool preferLarge = NextFloat(ref rng) > courseT;
            if (preferLarge)
            {
                if (large >= 0) { return large; }
                if (medium >= 0) { return medium; }
            }
            else
            {
                if (small >= 0) { return small; }
                if (medium >= 0) { return medium; }
            }
            return fallback < 0 ? 0 : fallback;
        }

        private void ScatterTile(WorldTileCoord coord, Rect tileRect)
        {
            ResolveLibrary();
            if (_library.Count == 0 || _terrain == null)
            {
                return;
            }

            var budget = new SampleBudget(_samplesPerTile);
            uint rng = Hash(coord.X, coord.Z, _seed);
            float step = Mathf.Max(0.25f, _candidateSpacingMeters);
            int nx = Mathf.Max(1, Mathf.CeilToInt(tileRect.width / step));
            int nz = Mathf.Max(1, Mathf.CeilToInt(tileRect.height / step));
            int placed = 0;

            for (int ix = 0; ix < nx; ix++)
            {
                if (budget.Exhausted || placed >= _maxRocksPerTile)
                {
                    break;
                }
                float x = tileRect.xMin + (ix + 0.5f) * step;

                for (int iz = 0; iz < nz; iz++)
                {
                    if (budget.Exhausted || placed >= _maxRocksPerTile)
                    {
                        break;
                    }
                    float z = tileRect.yMin + (iz + 0.5f) * step;

                    if (!TryResolveShorePoint(x, z, ref budget, out WorldTerrainSample sample, out float courseT))
                    {
                        continue;
                    }
                    if (NextFloat(ref rng) > _density)
                    {
                        continue;
                    }

                    AddRock(coord, sample, courseT, ref rng);
                    placed++;
                }
            }

            _placedTiles.Add(coord);
        }

        private void AddRock(WorldTileCoord coord, in WorldTerrainSample sample, float courseT, ref uint rng)
        {
            int index = PickLibraryIndex(courseT, ref rng);
            float courseScale = Mathf.Lerp(_toeScale, _crestScale, courseT);
            float jitter = Mathf.Lerp(_scaleJitter.x, _scaleJitter.y, NextFloat(ref rng));
            float scale = courseScale * jitter;

            // small offset so rocks straddle the sample point rather than sitting on it
            float ox = (NextFloat(ref rng) - 0.5f) * _candidateSpacingMeters;
            float oz = (NextFloat(ref rng) - 0.5f) * _candidateSpacingMeters;

            float tiltX = (NextFloat(ref rng) - 0.5f) * 16f;
            float tiltZ = (NextFloat(ref rng) - 0.5f) * 16f;

            // sink slightly so the base is buried and no gap shows under the rock
            float sink = -_library[index].MaxDimensionMeters * scale * 0.12f;

            var position = new Vector3(sample.WorldXZ.x + ox, sample.HeightWorldY + sink, sample.WorldXZ.y + oz);
            var rotation = Quaternion.Euler(tiltX, NextFloat(ref rng) * 360f, tiltZ);
            var matrix = Matrix4x4.TRS(position, rotation, new Vector3(scale, scale, scale));

            _instances.Add(new RockInstance
            {
                LibraryIndex = index,
                Matrix = matrix,
                Tint = TintFor(ref rng),
                Tile = coord
            });
        }

        /// <summary>Per-instance albedo tint. URP/Lit exposes _BaseColor to the
        /// instanced property block, which is what dissolves the remaining
        /// sameness between two rocks sharing one mesh.</summary>
        private Vector4 TintFor(ref uint rng)
        {
            float v = Mathf.Lerp(0.80f, 1.10f, NextFloat(ref rng));
            float warm = Mathf.Lerp(0.98f, 1.06f, NextFloat(ref rng));
            return new Vector4(v * warm, v, v / warm, 1f);
        }

        // ------------------------------------------------------------------
        // Public API
        // ------------------------------------------------------------------
        /// <summary>Place riprap across a world-space rectangle. Safe to call
        /// repeatedly; each call appends and rebuilds batches once. The rectangle's
        /// rounded centre is used as the removal key.</summary>
        public void PlaceInRect(Rect worldRectXZ, IWorldTerrainQuery terrain)
        {
            if (terrain == null)
            {
                return;
            }
            _terrain = terrain;
            _terrainResolveAttempted = true;
            var key = new WorldTileCoord(Mathf.RoundToInt(worldRectXZ.center.x),
                                         Mathf.RoundToInt(worldRectXZ.center.y));
            ScatterTile(key, worldRectXZ);
            MarkInstancesDirty();
        }

        /// <summary>Drop everything. Mirrors the Clear(scope) contract used by the
        /// other world placers.</summary>
        public void ClearAll()
        {
            _instances.Clear();
            _placedTiles.Clear();
            MarkInstancesDirty();
        }

        /// <summary>Remove every rock belonging to one tile.</summary>
        public void ClearTile(WorldTileCoord coord)
        {
            for (int i = _instances.Count - 1; i >= 0; i--)
            {
                if (_instances[i].Tile == coord)
                {
                    _instances.RemoveAt(i);
                }
            }
            _placedTiles.Remove(coord);
            MarkInstancesDirty();
        }

        private void SubscribeTiles()
        {
            if (_stream != null)
            {
                return;
            }
            _stream = WorldTileStreamSourceUtility.FindBridge();
            if (_stream == null)
            {
                return;
            }
            _tileHandler ??= HandleTileApplied;
            WorldTileStreamSourceUtility.SubscribeTileApplied(_stream, _tileHandler);
        }

        private void UnsubscribeTiles()
        {
            if (_stream == null || _tileHandler == null)
            {
                return;
            }
            WorldTileStreamSourceUtility.UnsubscribeTileApplied(_stream, _tileHandler);
            _stream = null;
        }

        private void HandleTileApplied(WorldTileInfo tile)
        {
            if (!TryEnsureTerrain())
            {
                return;
            }
            ScatterTile(tile.Coord, tile.WorldRectXZ);
            MarkInstancesDirty();
        }

        /// <summary>Resolve the terrain query once. Uses the serialized reference when
        /// present and falls back to the same lookup <c>WorldSaveProvider</c> uses.</summary>
        private bool TryEnsureTerrain()
        {
            if (_terrain != null)
            {
                return true;
            }
            if (_terrainResolveAttempted)
            {
                return false;
            }
            _terrainResolveAttempted = true;

            WorldBuilderService service = _worldBuilderService;
            if (service == null)
            {
                service = FindFirstObjectByType<WorldBuilderService>(FindObjectsInactive.Include);
            }
            if (service == null)
            {
                Debug.LogWarning("[RiprapShoreScatter] No WorldBuilderService found; " +
                                 "assign one explicitly or call PlaceInRect with a terrain query.", this);
                return false;
            }
            _terrain = service.TerrainQuery;
            return _terrain != null;
        }

        // ------------------------------------------------------------------
        // Deterministic RNG (xorshift32) - allocation free, no UnityEngine.Random
        // global state, so a tile always scatters identically.
        // ------------------------------------------------------------------
        private static uint Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393) + (uint)(y * 668265263) + (uint)(seed * 1442695041);
                h ^= h >> 13;
                h *= 1274126177u;
                h ^= h >> 16;
                return h == 0u ? 0x9E3779B9u : h;
            }
        }

        private static float NextFloat(ref uint state)
        {
            unchecked
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                return (state & 0xFFFFFFu) / 16777216f;
            }
        }
    }
}
