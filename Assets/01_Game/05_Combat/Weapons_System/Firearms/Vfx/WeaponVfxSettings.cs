using UnityEngine;

namespace Zombera.Combat
{
    /// <summary>
    ///     All firearm VFX tuning in one place: timings, colours, sizes and optional prefab overrides.
    /// </summary>
    /// <remarks>
    ///     The asset lives in Resources so the pooled shot path can resolve it without a scene reference.
    ///     When the asset is absent <see cref="Load" /> returns a procedural default, so a missing asset
    ///     changes how the effect looks but never stops a shot. That procedural default is owned by the
    ///     pool and destroyed by <see cref="ResetCached" /> so it cannot outlive a play session.
    /// </remarks>
    [CreateAssetMenu(menuName = "Zombera/Combat/Weapon VFX Settings", fileName = "WeaponVfxSettings")]
    public sealed class WeaponVfxSettings : ScriptableObject
    {
        private const string ResourcePath = "WeaponVfxSettings";

        // Optional authored effects. Null means the pool builds a procedural default once.
        public GameObject muzzleFlashPrefab;
        public GameObject tracerPrefab;
        public GameObject impactDustPrefab;
        public GameObject impactBloodPrefab;

        public float muzzleFlashSeconds = 0.05f;
        public float muzzleLightSeconds = 0.04f;
        public int maxConcurrentMuzzleLights = 4;
        public float muzzleLightIntensity = 3f;
        public float muzzleLightRange = 4f;
        public float muzzleScale = 0.18f;
        public Color muzzleColor = new Color(1f, 0.78f, 0.35f, 1f);

        public float tracerSeconds = 0.06f;
        public float tracerWidth = 0.03f;
        public Color tracerColor = new Color(1f, 0.85f, 0.45f, 0.9f);
        public int tracerEveryNRounds = 3;

        public float impactSeconds = 0.45f;
        public float impactScale = 0.25f;
        public float bloodSeconds = 0.4f;
        public float bloodScale = 0.22f;
        public Color dustColor = new Color(0.62f, 0.58f, 0.5f, 0.8f);
        public Color bloodColor = new Color(0.45f, 0.03f, 0.03f, 0.9f);

        private static WeaponVfxSettings _cached;
        private static bool _cachedIsProcedural;

        /// <summary>Resources asset, or a procedural default. Never null.</summary>
        public static WeaponVfxSettings Load()
        {
            if (_cached != null) return _cached;

            _cached = Resources.Load<WeaponVfxSettings>(ResourcePath);
            if (_cached != null)
            {
                _cachedIsProcedural = false;
                return _cached;
            }

            _cached = CreateInstance<WeaponVfxSettings>();
            _cached.name = "WeaponVfxSettings (Procedural Default)";
            _cachedIsProcedural = true;
            return _cached;
        }

        /// <summary>
        ///     Drops the cache and destroys the procedural default (never the Resources asset). Called by
        ///     the pool reset so the settings object cannot outlive the pool that owns it.
        /// </summary>
        public static void ResetCached()
        {
            if (_cached != null && _cachedIsProcedural)
            {
                if (Application.isPlaying) Destroy(_cached);
                else DestroyImmediate(_cached);
            }

            _cached = null;
            _cachedIsProcedural = false;
        }
    }
}
