// Runtime point light owned by one structure (campfire / fireplace / lamp / floodlight), folded into Stealth's
// LightModel via PerceptionService.RegisterPointLight (PLAN §6.6). Registration is idempotent, so a proxy<->real swap
// may call Configure again without leaking an entry. Lit-only lights (campfire/fireplace) stay unregistered until
// their IStructureLitSource reports lit and still burning.

using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Building;

namespace Zombera.World.Building
{
    /// <summary>One registered stealth point light. Registers on enable, unregisters on disable/destroy.</summary>
    [DisallowMultipleComponent]
    public sealed class StructurePointLight : MonoBehaviour
    {
        [SerializeField] private int _lightId;

        [Header("Stealth light")]
        [SerializeField] [Min(0f)] private float _radiusMeters = 6f;
        [SerializeField] [Range(0f, 1f)] private float _intensity01 = 0.7f;
        [SerializeField] [Min(0f)] private float _heightOffsetMeters = 0.5f;

        [Tooltip("Lit-only light: register only while an IStructureLitSource on this root is lit.")]
        [SerializeField] private bool _needsLit;

        private bool _registered;
        private bool _isLit;
        private float _sourceIntensity01 = 1f;

        /// <summary>Stable runtime light id (0 means "use this component's instance id").</summary>
        public int LightId => _lightId;

        /// <summary>True while an entry is live in the perception light model (slot probe).</summary>
        public bool IsRegistered => _registered;

        /// <summary>True when this light follows an <see cref="IStructureLitSource" /> instead of always shining.</summary>
        public bool NeedsLit => _needsLit;

        /// <summary>Sets the light facts with needsLit = false and re-registers when already live.</summary>
        public void Configure(int lightId, float radiusMeters, float intensity01, float heightOffsetMeters) =>
            Configure(lightId, radiusMeters, intensity01, heightOffsetMeters, false);

        /// <summary>Sets the light facts and re-registers when already live.</summary>
        public void Configure(
            int lightId, float radiusMeters, float intensity01, float heightOffsetMeters, bool needsLit)
        {
            _lightId = lightId;
            _radiusMeters = Mathf.Max(0f, radiusMeters);
            _intensity01 = Mathf.Clamp01(intensity01);
            _heightOffsetMeters = Mathf.Max(0f, heightOffsetMeters);
            _needsLit = needsLit;

            if (!_registered) return;
            Unregister();
            Register();
        }

        /// <summary>
        /// Pushes the fire's lit state into the light model: stores it clamped, drops any registered entry,
        /// then registers again only if the lit-only rules allow it.
        /// </summary>
        public void SetLit(bool lit, float intensity01)
        {
            _isLit = lit;
            _sourceIntensity01 = Mathf.Clamp01(intensity01);

            if (_registered) Unregister();
            if (isActiveAndEnabled) Register();
        }

        /// <summary>Re-pushes the current position (only needed if a host moves a lit structure).</summary>
        public void Refresh()
        {
            if (!_registered) return;
            Unregister();
            Register();
        }

        private void OnEnable() => Register();

        private void OnDisable() => Unregister();

        private void OnDestroy() => Unregister();

        private void Register()
        {
            if (_registered) return;

            // A disabled component or inactive GameObject must never register; OnEnable registers it
            // once it becomes active again.
            if (!isActiveAndEnabled) return;

            if (_needsLit)
            {
                var source = GetComponent<IStructureLitSource>();
                if (source != null)
                {
                    _isLit = source.IsLit;
                    _sourceIntensity01 = Mathf.Clamp01(source.Intensity01);
                }
            }

            if (!StructureLitLightRules.ShouldRegister(_needsLit, _isLit, _sourceIntensity01)) return;
            if (!BuildingHostState.IsWorldLive()) return;

            var service = PerceptionService.Instance;
            if (service == null) return;

            if (_lightId == 0) _lightId = GetHashCode() & int.MaxValue; // positive: station light ids are negative
            service.RegisterPointLight(
                _lightId,
                transform.position + Vector3.up * _heightOffsetMeters,
                _radiusMeters,
                StructureLitLightRules.EffectiveIntensity(_intensity01, _needsLit, _sourceIntensity01));
            _registered = true;
        }

        private void Unregister()
        {
            if (!_registered) return;
            _registered = false;

            var service = PerceptionService.Instance;
            if (service == null) return;
            service.UnregisterPointLight(_lightId);
        }
    }
}
