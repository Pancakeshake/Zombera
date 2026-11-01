// Tuning for the casing system. A settings asset is OPTIONAL: every value has a code default, and
// Load() falls back to a runtime instance when Resources/CasingSettings.asset is absent, so this
// patch needs no editor import. Serialized field names are stable for a later asset.
using UnityEngine;

namespace Zombera.Combat.Firearms
{
    [CreateAssetMenu(menuName = "Zombera/Data/Casing Settings", fileName = "CasingSettings")]
    public sealed class CasingSettings : ScriptableObject
    {
        [Tooltip("Piles within this XZ distance of each other merge. Also the grid cell size.")]
        [Min(0.5f)] public float mergeRadius = 2f;

        [Tooltip("Hard cap on live pile records; the smallest fresh-protected pile is evicted.")]
        [Min(1)] public int pileCap = 512;

        [Tooltip("Fixed flight slots. 64 measured a peak of 35 in every scenario.")]
        [Min(1)] public int flightPoolSize = 64;

        [Tooltip("A pile that received a casing this recently is never evicted.")]
        [Min(0f)] public float freshnessGraceSeconds = 5f;

        [Tooltip("Piles farther than this from the camera are not drawn and do not fly.")]
        [Min(1f)] public float drawRadius = 60f;

        [Tooltip("Eject speed used when the WeaponData value is zero.")]
        [Min(0f)] public float defaultEjectSpeed = 2.4f;

        private static CasingSettings _loaded;

        /// <summary>Resources asset if one exists, otherwise code defaults. Called once, cached.</summary>
        public static CasingSettings Load()
        {
            if (_loaded != null)
            {
                return _loaded;
            }

            _loaded = Resources.Load<CasingSettings>("CasingSettings");
            if (_loaded == null)
            {
                _loaded = CreateInstance<CasingSettings>();
                _loaded.name = "CasingSettings (code defaults)";
            }

            return _loaded;
        }

        /// <summary>Test/teardown hook; also lets a later patch install an asset without a reload.</summary>
        public static void SetForTests(CasingSettings settings)
        {
            _loaded = settings;
        }
    }
}
