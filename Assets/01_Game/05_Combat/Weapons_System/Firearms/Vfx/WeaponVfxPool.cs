using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.Rendering;
using Zombera.Core;

namespace Zombera.Combat
{
    /// <summary>
    ///     Shared pool for firearm muzzle flashes, tracers and impact puffs. One instance per session;
    ///     every category has its own <see cref="ObjectPool{T}" />, and a shot takes and returns items
    ///     without creating anything once the pool is warm.
    /// </summary>
    public sealed class WeaponVfxPool
    {
        private const string GameSettingsTypeName = "Zombera.UI.SettingsV2.GameSettings";
        private const float BloodRefreshSeconds = 0.5f;
        private const int MuzzlePrewarm = 6;
        private const int TracerPrewarm = 8;
        private const int ImpactPrewarm = 8;
        private const int MaxPoolSize = 64;

        private static WeaponVfxPool _shared;
        private static bool _bloodResolved;
        private static bool _bloodAllowed;
        private static float _bloodNextRefresh;
        private static PropertyInfo _gameSettingsCurrent;
        private static FieldInfo _bloodAndGoreField;

        private readonly WeaponVfxSettings _settings;
        private readonly Transform _root;
        private readonly Mesh _quadMesh;
        private readonly Material _muzzleMaterial;
        private readonly Material _tracerMaterial;
        private readonly Material _dustMaterial;
        private readonly Material _bloodMaterial;
        private readonly ObjectPool<WeaponVfxPooledItem> _muzzlePool;
        private readonly ObjectPool<WeaponVfxPooledItem> _tracerPool;
        private readonly ObjectPool<WeaponVfxPooledItem> _dustPool;
        private readonly ObjectPool<WeaponVfxPooledItem> _bloodPool;
        private int _activeMuzzleLights;
        private Camera _camera;

        public static WeaponVfxPool Shared
        {
            get
            {
                if (_shared == null || !_shared.IsAlive) _shared = new WeaponVfxPool();
                return _shared;
            }
        }

        private bool IsAlive => _root != null;

        private WeaponVfxPool()
        {
            _settings = WeaponVfxSettings.Load();

            var rootObject = new GameObject("[WeaponVfxPool]");
            rootObject.hideFlags = HideFlags.DontSave;
            UnityEngine.Object.DontDestroyOnLoad(rootObject);
            _root = rootObject.transform;

            _quadMesh = WeaponVfxMaterials.CreateQuadMesh(_root);
            _muzzleMaterial = WeaponVfxMaterials.Create(_settings.muzzleColor, true, "WeaponVfxMuzzle");
            _tracerMaterial = WeaponVfxMaterials.Create(Color.white, true, "WeaponVfxTracer");
            _dustMaterial = WeaponVfxMaterials.Create(_settings.dustColor, false, "WeaponVfxDust");
            _bloodMaterial = WeaponVfxMaterials.Create(_settings.bloodColor, false, "WeaponVfxBlood");

            _muzzlePool = NewPool(CreateMuzzleItem, MuzzlePrewarm);
            _tracerPool = NewPool(CreateTracerItem, TracerPrewarm);
            _dustPool = NewPool(CreateDustItem, ImpactPrewarm);
            _bloodPool = NewPool(CreateBloodItem, ImpactPrewarm);

            Prewarm(_muzzlePool, MuzzlePrewarm);
            Prewarm(_tracerPool, TracerPrewarm);
            Prewarm(_dustPool, ImpactPrewarm);
            Prewarm(_bloodPool, ImpactPrewarm);
        }

        public void PlayMuzzleFlash(Vector3 position, Vector3 forward)
        {
            if (!WorldSessionGate.IsAllowed || _muzzlePool == null) return;

            _muzzlePool.Get().PlayMuzzle(_settings, position, forward, ResolveCamera());
        }

        public void PlayTracer(Vector3 start, Vector3 end)
        {
            if (!WorldSessionGate.IsAllowed || _tracerPool == null) return;

            _tracerPool.Get().PlayTracer(_settings, start, end);
        }

        public void PlayImpact(Vector3 point, Vector3 normal, bool onUnit)
        {
            if (!WorldSessionGate.IsAllowed) return;
            if (onUnit)
            {
                if (!IsBloodAllowed() || _bloodPool == null) return;

                _bloodPool.Get().PlayImpact(_settings, point, normal, true, ResolveCamera());
                return;
            }

            if (_dustPool == null) return;
            _dustPool.Get().PlayImpact(_settings, point, normal, false, ResolveCamera());
        }

        internal bool TryAcquireMuzzleLight()
        {
            if (_activeMuzzleLights >= Mathf.Max(0, _settings.maxConcurrentMuzzleLights)) return false;

            _activeMuzzleLights++;
            return true;
        }

        internal void ReleaseMuzzleLight()
        {
            if (_activeMuzzleLights > 0) _activeMuzzleLights--;
        }

        private Camera ResolveCamera()
        {
            if (_camera == null) _camera = Camera.main;
            return _camera;
        }

        private static ObjectPool<WeaponVfxPooledItem> NewPool(
            Func<WeaponVfxPooledItem> create,
            int capacity)
        {
            return new ObjectPool<WeaponVfxPooledItem>(
                create, TakeItem, ReleaseItem, DestroyItem, false, capacity, MaxPoolSize);
        }

        private static void Prewarm(ObjectPool<WeaponVfxPooledItem> pool, int count)
        {
            for (var i = 0; i < count; i++)
            {
                var item = pool.Get();
                pool.Release(item);
            }
        }

        private static void TakeItem(WeaponVfxPooledItem item)
        {
            if (item != null) item.gameObject.SetActive(true);
        }

        private static void ReleaseItem(WeaponVfxPooledItem item)
        {
            if (item != null) item.gameObject.SetActive(false);
        }

        private static void DestroyItem(WeaponVfxPooledItem item)
        {
            if (item != null) UnityEngine.Object.Destroy(item.gameObject);
        }

        private WeaponVfxPooledItem CreateMuzzleItem()
        {
            if (_settings.muzzleFlashPrefab != null)
                return CreatePrefabItem(_settings.muzzleFlashPrefab, WeaponVfxKind.MuzzleFlash, _muzzlePool, false);

            return CreateQuadItem("WeaponVfxMuzzle", _muzzleMaterial, WeaponVfxKind.MuzzleFlash, _muzzlePool, true, true);
        }

        private WeaponVfxPooledItem CreateTracerItem()
        {
            if (_settings.tracerPrefab != null)
                return CreatePrefabItem(_settings.tracerPrefab, WeaponVfxKind.Tracer, _tracerPool, true);

            var itemObject = new GameObject("WeaponVfxTracer");
            itemObject.transform.SetParent(_root, false);

            var line = itemObject.AddComponent<LineRenderer>();
            line.sharedMaterial = _tracerMaterial;
            line.useWorldSpace = true;
            line.positionCount = 0;
            line.widthMultiplier = Mathf.Max(0.001f, _settings.tracerWidth);
            line.enabled = false;

            var item = itemObject.AddComponent<WeaponVfxPooledItem>();
            item.Configure(this, _tracerPool, WeaponVfxKind.Tracer, null, line, null, false);
            return item;
        }

        private WeaponVfxPooledItem CreateDustItem()
        {
            if (_settings.impactDustPrefab != null)
                return CreatePrefabItem(_settings.impactDustPrefab, WeaponVfxKind.ImpactDust, _dustPool, false);

            return CreateQuadItem("WeaponVfxDust", _dustMaterial, WeaponVfxKind.ImpactDust, _dustPool, true, false);
        }

        private WeaponVfxPooledItem CreateBloodItem()
        {
            if (_settings.impactBloodPrefab != null)
                return CreatePrefabItem(_settings.impactBloodPrefab, WeaponVfxKind.ImpactBlood, _bloodPool, false);

            return CreateQuadItem("WeaponVfxBlood", _bloodMaterial, WeaponVfxKind.ImpactBlood, _bloodPool, true, false);
        }

        private WeaponVfxPooledItem CreateQuadItem(
            string name,
            Material material,
            WeaponVfxKind kind,
            ObjectPool<WeaponVfxPooledItem> pool,
            bool billboard,
            bool withLight)
        {
            var itemObject = new GameObject(name);
            itemObject.transform.SetParent(_root, false);

            var filter = itemObject.AddComponent<MeshFilter>();
            filter.sharedMesh = _quadMesh;

            var renderer = itemObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;

            var light = withLight ? CreateMuzzleLight(itemObject.transform) : null;
            var item = itemObject.AddComponent<WeaponVfxPooledItem>();
            item.Configure(this, pool, kind, renderer, null, light, billboard);
            itemObject.SetActive(false);
            return item;
        }

        private static Light CreateMuzzleLight(Transform parent)
        {
            var lightObject = new GameObject("MuzzleLight");
            lightObject.transform.SetParent(parent, false);
            lightObject.transform.localPosition = new Vector3(0f, 0f, 0.02f);

            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.enabled = false;
            return light;
        }

        private WeaponVfxPooledItem CreatePrefabItem(
            GameObject prefab,
            WeaponVfxKind kind,
            ObjectPool<WeaponVfxPooledItem> pool,
            bool addLineRenderer)
        {
            var instance = UnityEngine.Object.Instantiate(prefab, _root, false);
            instance.name = prefab.name;

            var line = instance.GetComponentInChildren<LineRenderer>(true);
            if (addLineRenderer && line == null)
            {
                line = instance.AddComponent<LineRenderer>();
                line.sharedMaterial = _tracerMaterial;
                line.useWorldSpace = true;
            }

            if (line != null) line.enabled = false;

            var renderer = instance.GetComponentInChildren<Renderer>(true);
            if (renderer != null) renderer.enabled = false;

            var light = instance.GetComponentInChildren<Light>(true);
            if (light != null) light.enabled = false;

            var item = instance.GetComponent<WeaponVfxPooledItem>();
            if (item == null) item = instance.AddComponent<WeaponVfxPooledItem>();
            item.Configure(this, pool, kind, renderer, line, light, false);
            instance.SetActive(false);
            return item;
        }

        /// <summary>
        ///     Reads <c>GameSettings.Current.BloodAndGore</c> without a compile-time reference.
        /// </summary>
        /// <remarks>
        ///     <c>Zombera.UI</c> references <c>Zombera.Gameplay</c>, not the other way round, so a direct
        ///     reference here would be circular. The accessors are resolved once and then read at most
        ///     twice a second, which keeps boxing off the per-shot path. A missing type or a null
        ///     <c>Current</c> means no blood, exactly like the setting being off.
        /// </remarks>
        private static bool IsBloodAllowed()
        {
            if (!_bloodResolved) ResolveBloodAccessors();
            if (_gameSettingsCurrent == null || _bloodAndGoreField == null) return false;

            var now = Time.unscaledTime;
            if (now < _bloodNextRefresh) return _bloodAllowed;

            _bloodNextRefresh = now + BloodRefreshSeconds;
            ReadBloodSetting();
            return _bloodAllowed;
        }

        private static void ReadBloodSetting()
        {
            try
            {
                var settings = _gameSettingsCurrent.GetValue(null);
                _bloodAllowed = settings != null && (int)_bloodAndGoreField.GetValue(settings) > 0;
            }
            catch (Exception)
            {
                _bloodAllowed = false;
            }
        }

        private static void ResolveBloodAccessors()
        {
            _bloodResolved = true;
            try
            {
                var type = FindGameSettingsType();
                if (type == null) return;

                _gameSettingsCurrent = type.GetProperty("Current", BindingFlags.Public | BindingFlags.Static);
                _bloodAndGoreField = type.GetField("BloodAndGore", BindingFlags.Public | BindingFlags.Instance);

                if (_gameSettingsCurrent != null && _gameSettingsCurrent.PropertyType != type)
                    _gameSettingsCurrent = null;
                if (_bloodAndGoreField != null && _bloodAndGoreField.FieldType != typeof(int))
                    _bloodAndGoreField = null;
            }
            catch (Exception)
            {
                _gameSettingsCurrent = null;
                _bloodAndGoreField = null;
            }
        }

        private static Type FindGameSettingsType()
        {
            var type = Type.GetType(GameSettingsTypeName + ", Zombera.UI", false);
            if (type != null) return type;

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                type = assemblies[i].GetType(GameSettingsTypeName, false);
                if (type != null) return type;
            }

            return null;
        }
    }
}
