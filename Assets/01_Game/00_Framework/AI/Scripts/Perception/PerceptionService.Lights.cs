// PerceptionService — runtime point lights (lamps, torches, flashlights, vehicle lights) folded into SampleLight01
// through the core LightModel point-light path. Fixed capacity, no allocation after Awake.
using UnityEngine;
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        [Header("Interior lights")]
        [SerializeField] [Min(0)] private int _pointLightCapacity = 64;

        private int[] _pointLightIds;
        private PointLight[] _pointLights;
        private int _pointLightCount;
        private bool _pointLightFullLogged;

        private void AllocateStealthLights()
        {
            var capacity = _pointLightCapacity < 0 ? 0 : _pointLightCapacity;
            _pointLightIds = new int[capacity];
            _pointLights = new PointLight[capacity];
            _pointLightCount = 0;
        }

        /// <summary>
        ///     Registers or updates one runtime point light. Silently updates an existing id; when the fixed array is
        ///     full the newest light is refused and a warning is logged once (never a per-frame allocation).
        /// </summary>
        public void RegisterPointLight(int id, Vector3 position, float radius, float intensity01)
        {
            if (_pointLights == null) AllocateStealthLights();

            var index = FindPointLight(id);
            if (index < 0)
            {
                if (_pointLightCount >= _pointLights.Length)
                {
                    if (!_pointLightFullLogged)
                    {
                        _pointLightFullLogged = true;
                        Debug.LogWarning(
                            $"[PerceptionService] point-light table full ({_pointLights.Length}); further lights are ignored.",
                            this);
                    }

                    return;
                }

                index = _pointLightCount;
                _pointLightIds[index] = id;
                _pointLightCount++;
            }

            _pointLights[index] = new PointLight
            {
                Position = new PVec2(position.x, position.z),
                Radius = radius > 0f ? radius : 0f,
                Intensity01 = Mathf.Clamp01(intensity01)
            };
        }

        /// <summary>Removes a point light by id; an unknown id is ignored (swap-remove keeps the array compact).</summary>
        public void UnregisterPointLight(int id)
        {
            if (_pointLights == null) return;

            var index = FindPointLight(id);
            if (index < 0) return;

            var last = _pointLightCount - 1;
            _pointLightIds[index] = _pointLightIds[last];
            _pointLights[index] = _pointLights[last];
            _pointLightIds[last] = 0;
            _pointLights[last] = default;
            _pointLightCount = last;
        }

        private int FindPointLight(int id)
        {
            for (var i = 0; i < _pointLightCount; i++)
            {
                if (_pointLightIds[i] == id) return i;
            }

            return -1;
        }

        /// <summary>Drops every runtime light (world exit / scene teardown).</summary>
        private void ResetStealthLights()
        {
            if (_pointLights == null) return;

            for (var i = 0; i < _pointLightCount; i++)
            {
                _pointLightIds[i] = 0;
                _pointLights[i] = default;
            }

            _pointLightCount = 0;
            _pointLightFullLogged = false;
        }
    }
}
