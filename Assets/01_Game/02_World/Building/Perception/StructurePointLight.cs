// Runtime point light owned by one structure (campfire / lamp / floodlight), folded into Stealth's LightModel via
// PerceptionService.RegisterPointLight (PLAN §6.6). Registration is idempotent, so a proxy<->real swap may call
// Configure again without leaking an entry.

using UnityEngine;
using Zombera.AI.Perception;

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

        private bool _registered;

        /// <summary>Stable runtime light id (0 means "use this component's instance id").</summary>
        public int LightId => _lightId;

        /// <summary>Sets the light facts and re-registers when already live.</summary>
        public void Configure(int lightId, float radiusMeters, float intensity01, float heightOffsetMeters)
        {
            _lightId = lightId;
            _radiusMeters = Mathf.Max(0f, radiusMeters);
            _intensity01 = Mathf.Clamp01(intensity01);
            _heightOffsetMeters = Mathf.Max(0f, heightOffsetMeters);

            if (!_registered) return;
            Unregister();
            Register();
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
            if (_registered || !BuildingHostState.IsWorldLive()) return;

            var service = PerceptionService.Instance;
            if (service == null) return;

            if (_lightId == 0) _lightId = GetInstanceID();
            service.RegisterPointLight(
                _lightId,
                transform.position + Vector3.up * _heightOffsetMeters,
                _radiusMeters,
                _intensity01);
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
