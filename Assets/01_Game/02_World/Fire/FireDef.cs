// Scope: F1a world fire - an optional ScriptableObject override for one FireTuning preset.
using UnityEngine;
using Zombera.Fire;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Designer-facing tuning asset. It mirrors every <see cref="FireTuning" /> number and registers
    ///     itself under <see cref="_key" />, so a scene fire can keep naming the preset key while a def
    ///     asset overrides the numbers. <see cref="ToTuning" /> is built once and shared.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Fire/Fire Def", fileName = "FireDef")]
    public sealed class FireDef : ScriptableObject
    {
        [SerializeField] private string _key = "campfire";
        [SerializeField] private FireTier _tier = FireTier.Small;
        [SerializeField] [Min(0f)] private float _burnGameHoursPerFuel = 2f;
        [SerializeField] [Min(0f)] private float _igniteSeconds = 1.5f;
        [SerializeField] [Min(0f)] private float _dyingSeconds = 3f;
        [SerializeField] private bool _permanent;
        [SerializeField] [Min(0f)] private float _timedSeconds;
        [SerializeField] private bool _sheltered;
        [SerializeField] private bool _rainCanDouse = true;
        [SerializeField] [Min(0f)] private float _douseGameMinutes = 10f;
        [SerializeField] [Min(0f)] private float _dryDecayMultiplier = 4f;
        [SerializeField] [Range(0f, 1f)] private float _rainDimFactor = 0.5f;
        [SerializeField] [Min(0f)] private float _damagePerSecond;
        [SerializeField] [Min(0f)] private float _zoneRadius;
        [SerializeField] [Min(0f)] private float _burnSecondsOnContact = 5f;
        [SerializeField] [Min(0f)] private float _lightRadius;
        [SerializeField] [Range(0f, 1f)] private float _lightIntensity01;
        [SerializeField] [Min(0f)] private float _noiseRadius;

        private FireTuning _tuning;

        private void OnEnable()
        {
            Register();
        }

        private void OnValidate()
        {
            _tuning = null;
            Register();
        }

        /// <summary>Cached immutable tuning built from this asset's serialized numbers.</summary>
        public FireTuning ToTuning()
        {
            if (_tuning != null) return _tuning;

            _tuning = new FireTuning
            {
                Tier = _tier,
                BurnGameHoursPerFuel = _burnGameHoursPerFuel,
                IgniteSeconds = _igniteSeconds,
                DyingSeconds = _dyingSeconds,
                Permanent = _permanent,
                TimedSeconds = _timedSeconds,
                Sheltered = _sheltered,
                RainCanDouse = _rainCanDouse,
                DouseGameMinutes = _douseGameMinutes,
                DryDecayMultiplier = _dryDecayMultiplier,
                RainDimFactor = _rainDimFactor,
                DamagePerSecond = _damagePerSecond,
                ZoneRadius = _zoneRadius,
                BurnSecondsOnContact = _burnSecondsOnContact,
                LightRadius = _lightRadius,
                LightIntensity01 = _lightIntensity01,
                NoiseRadius = _noiseRadius,
            };

            return _tuning;
        }

        private void Register()
        {
            if (string.IsNullOrEmpty(_key)) return;

            FireTuningCatalog.Register(_key, ToTuning());
        }
    }
}
