using System.Collections.Generic;
using UnityEngine;
using Zombera.Core.Environment;

namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     The Unity shell behind <see cref="VfxService" />. Owns pools, the core budget/LOD tables and the
    ///     impact decal/water sinks. Partial files split spawn, handles, tick and light responsibilities.
    /// </summary>
    public sealed partial class VfxDirector : MonoBehaviour, IVfxBackend, IFootstepListener
    {
        private static VfxDirector _instance;

        private VfxSettings _settings;
        private VfxKeyRegistry _keys;
        private VfxHandleTable _handleTable;
        private VfxExpiryQueue _expiry;
        private VfxBudget _budget;
        private SurfaceImpactMatrix _matrix;
        private SurfaceResolver _surfaces;
        private ColliderSurfaceCache _colliderCache;
        private TerrainSurfaceCache _terrainCache;
        private VfxDecalPool _decals;
        private RippleSourceBuffer _ripples;
        private VfxProviderResolver _resolver;
        private Transform _effectRoot;
        private Dictionary<GameObject, VfxPool> _pools;
        private Dictionary<GameObject, VfxPool> _strippedPools;
        private VfxExplosionLimiter _largeNear;
        private VfxTimedLightQueue _timedLights;

        private VfxHandle[] _liveHandles;
        private VfxKey[] _slotKeys;
        private VfxEffectDefinition[] _slotDefinitions;
        private VfxPriority[] _slotPriorities;
        private IVfxGrantListener[] _slotListeners;
        private VfxGrant[] _slotGrants;
        private VfxLodBand[] _slotBands;
        private VfxInstance[] _slotInstances;
        private Vector3[] _slotPositions;
        private Quaternion[] _slotRotations;
        private float[] _slotScales;
        private float[] _cameraDistances;
        private bool[] _slotLongLived;
        private VfxGrantChange[] _changes;

        private readonly Plane[] _planes = new Plane[6];
        private Camera _camera;
        private float _cameraRefreshAt;
        private int _frame = -1;
        private float _nextTick;
        private int _lodCursor;

        public static VfxDirector EnsureCreated()
        {
            if (_instance != null) return _instance;

            var gameObject = new GameObject("[VfxDirector]");
            Object.DontDestroyOnLoad(gameObject);
            _instance = gameObject.AddComponent<VfxDirector>();
            return _instance;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            Object.DontDestroyOnLoad(gameObject);
            Initialize();
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(VfxService.FootstepListener, this)) VfxService.SetFootstepListener(null);
            // A duplicate spawned while the singleton lives is destroyed from Awake; it must not wipe the real
            // director's globals. Only the instance that owns the globals clears them as it goes away.
            if (ReferenceEquals(_instance, this))
            {
                _instance = null;
                RippleGlobals.Reset();
            }
        }

        private void Initialize()
        {
            _settings = VfxSettings.Load();
            _settings.ApplyRuntimeQuality();

            _keys = new VfxKeyRegistry();
            _dustMotesKey = _keys.GetOrRegister("ambient.dust_motes");
            _handleTable = new VfxHandleTable(_settings.HandleCapacity);
            _expiry = new VfxExpiryQueue(_settings.HandleCapacity);
            _budget = new VfxBudget(
                _settings.BuildCaps(),
                _settings.HandleCapacity,
                _settings.MaxLights,
                _settings.GlobalOverdrawCap,
                _settings.GlobalActiveCap);

            _matrix = _settings.BuildImpactMatrix(_keys);
            _colliderCache = new ColliderSurfaceCache();
            _terrainCache = new TerrainSurfaceCache();
            _surfaces = new SurfaceResolver(_settings, _colliderCache, _terrainCache);
            _ripples = new RippleSourceBuffer();
            CreateRuntimeCollections();

            var providers = _settings.BuildProviders(_keys);
            _resolver = new VfxProviderResolver(providers, 1024);
            InitializeWheels();

            var capacity = _settings.HandleCapacity;
            _liveHandles = new VfxHandle[capacity];
            _slotKeys = new VfxKey[capacity];
            _slotDefinitions = new VfxEffectDefinition[capacity];
            _slotPriorities = new VfxPriority[capacity];
            _slotListeners = new IVfxGrantListener[capacity];
            _slotGrants = new VfxGrant[capacity];
            _slotBands = new VfxLodBand[capacity];
            _slotInstances = new VfxInstance[capacity];
            _slotPositions = new Vector3[capacity];
            _slotRotations = new Quaternion[capacity];
            _slotScales = new float[capacity];
            _cameraDistances = new float[capacity];
            _slotLongLived = new bool[capacity];
            _changes = new VfxGrantChange[capacity];

            for (var i = 0; i < capacity; i++)
            {
                _slotScales[i] = 1f;
                _cameraDistances[i] = 1000f;
            }

            if (VfxService.WaterProbe == null) VfxService.SetWaterProbe(new WaterProbeAdapter());
            VfxService.SetFootstepListener(this);
            PrewarmProviders(providers);
        }

        private void CreateRuntimeCollections()
        {
            _pools = new Dictionary<GameObject, VfxPool>(32);
            _strippedPools = new Dictionary<GameObject, VfxPool>(16);
            _largeNear = new VfxExplosionLimiter();
            _timedLights = new VfxTimedLightQueue(16);

            var poolRoot = new GameObject("[VfxPools]");
            _effectRoot = poolRoot.transform;
            _effectRoot.SetParent(transform, false);
            _decals = new VfxDecalPool(_effectRoot, _settings.DecalMaterial);
        }

        private void PrewarmProviders(IVfxProvider[] providers)
        {
            for (var i = 0; i < providers.Length; i++)
            {
                if (providers[i] is VfxPackProvider pack) PrewarmDefinitions(pack.Definitions);
                else if (providers[i] is InHouseProvider house) PrewarmDefinitions(house.Definitions);
            }
        }

        private void PrewarmDefinitions(VfxEffectDefinition[] definitions)
        {
            if (definitions == null) return;

            for (var i = 0; i < definitions.Length; i++)
            {
                var definition = definitions[i];
                if (definition == null) continue;
                GetPool(definition, VfxLodBand.Near);
                GetPool(definition, VfxLodBand.Mid);
                GetPool(definition, VfxLodBand.Far);
                if (!definition.MidIsStripped) continue;

                // The pack's second instance set is the "simple" explosion LOD: same prefab, lights and
                // distortion children off, emission halved. It is built now, not on the first explosion.
                GetPool(definition, VfxLodBand.Near, VfxVariant.Stripped);
                if (definition.MidPrefab != definition.NearPrefab)
                    GetPool(definition, VfxLodBand.Mid, VfxVariant.Stripped);
            }
        }

        private VfxPool GetPool(VfxEffectDefinition definition, VfxLodBand band)
        {
            return GetPool(definition, band, VfxVariant.Full);
        }

        private VfxPool GetPool(VfxEffectDefinition definition, VfxLodBand band, VfxVariant variant)
        {
            if (definition == null) return null;

            var prefab = definition.PrefabFor(band);
            if (prefab == null) return null;
            var pools = variant == VfxVariant.Stripped ? _strippedPools : _pools;
            if (pools.TryGetValue(prefab, out var pool)) return pool;

            pool = new VfxPool(prefab, _effectRoot, definition.Prewarm, definition.Max, variant);
            pools.Add(prefab, pool);
            return pool;
        }

        private VfxInstance TakeFromPool(VfxPool pool)
        {
            if (pool == null) return null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var createdBefore = pool.Created;
#endif
            var instance = pool.Get();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (pool.Created > createdBefore) _devPoolGrowths += pool.Created - createdBefore;
#endif
            return instance;
        }

        private float CameraDistance(Vector3 position)
        {
            var cameraPosition = _camera != null ? _camera.transform.position : Vector3.zero;
            return VfxLodPolicy.ScreenDistance(cameraPosition, position);
        }

        private float Rain => GameEnvironment.Rain01;
    }
}
