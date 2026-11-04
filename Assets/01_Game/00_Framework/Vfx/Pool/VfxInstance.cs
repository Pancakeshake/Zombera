using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     A deactivated pooled effect. Particle systems, lights and distortion nodes are cached at construction.
    ///     Pack lights are always disabled at prewarm; a budget grant enables exactly one. The stripped set has its
    ///     distortion nodes off and emission at half rate.
    /// </summary>
    public sealed class VfxInstance
    {
        private readonly ParticleSystem[] _particles;
        private readonly Light[] _lights;
        private readonly GameObject[] _distortionObjects;
        private readonly Renderer[] _distortionRenderers;
        private readonly int _budgetLightIndex;
        private readonly float _emissionScale;
        private readonly float _lifetime;
        private readonly VfxVariant _variant;

        public VfxInstance(GameObject gameObject)
            : this(gameObject, VfxVariant.Full)
        {
        }

        public VfxInstance(GameObject gameObject, VfxVariant variant)
        {
            GameObject = gameObject;
            Transform = gameObject.transform;
            _variant = variant;
            _emissionScale = VfxStrippedRules.EmissionScale(variant);
            _particles = gameObject.GetComponentsInChildren<ParticleSystem>(true);
            _lifetime = MeasureLifetime(_particles);
            _lights = gameObject.GetComponentsInChildren<Light>(true);
            _budgetLightIndex = SelectBudgetLight(_lights);
            DisableLights(_lights);
            CacheDistortion(gameObject, out var distortionObjects, out var distortionRenderers);
            _distortionObjects = distortionObjects;
            _distortionRenderers = distortionRenderers;
            if (variant == VfxVariant.Stripped)
            {
                SetDistortionActive(false);
                for (var i = 0; i < _particles.Length; i++) ApplyEmissionScale(_particles[i], _emissionScale);
            }
        }

        public GameObject GameObject { get; }

        public Transform Transform { get; }

        public VfxPool Owner { get; set; }

        public float Lifetime => _lifetime;

        public VfxVariant Variant => _variant;

        public void Play(Vector3 position, Quaternion rotation, float scale)
        {
            Play(position, rotation, scale, true);
        }

        /// <summary>
        ///     <paramref name="distortionAllowed" /> is Near-only and haze-gated. A stripped instance ignores it:
        ///     its distortion set was disabled at construction and stays off.
        /// </summary>
        public void Play(Vector3 position, Quaternion rotation, float scale, bool distortionAllowed)
        {
            Transform.SetPositionAndRotation(position, rotation);
            Transform.localScale = Vector3.one * scale;
            if (_variant == VfxVariant.Full) SetDistortionActive(distortionAllowed);
            GameObject.SetActive(true);

            for (var i = 0; i < _particles.Length; i++)
            {
                if (!_particles[i].gameObject.activeInHierarchy) continue;
                _particles[i].Clear(true);
                _particles[i].Play(true);
            }
        }

        /// <summary>Enables or revokes the one budget light this instance may show.</summary>
        public void SetBudgetLight(bool on)
        {
            for (var i = 0; i < _lights.Length; i++)
            {
                if (_lights[i] == null) continue;
                _lights[i].enabled = on && i == _budgetLightIndex;
            }
        }

        public void StopEmitting()
        {
            for (var i = 0; i < _particles.Length; i++)
            {
                if (_particles[i] != null) _particles[i].Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        public void Stop()
        {
            SetBudgetLight(false);
            for (var i = 0; i < _particles.Length; i++)
            {
                if (_particles[i] != null) _particles[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            GameObject.SetActive(false);
        }

        public void SetScale(float scale)
        {
            Transform.localScale = Vector3.one * scale;
        }

        public void SetRate(float rate01)
        {
            for (var i = 0; i < _particles.Length; i++)
            {
                var emission = _particles[i].emission;
                emission.rateOverTimeMultiplier = rate01 * _emissionScale;
            }
        }

        public static float MeasureLifetime(GameObject prefab)
        {
            if (prefab == null) return 1f;
            var systems = prefab.GetComponentsInChildren<ParticleSystem>(true);
            return MeasureLifetime(systems);
        }

        private static float MeasureLifetime(ParticleSystem[] systems)
        {
            var longest = 1f;
            for (var i = 0; i < systems.Length; i++)
            {
                var main = systems[i].main;
                var life = main.duration + main.startLifetime.constantMax;
                if (life > longest) longest = life;
            }

            return longest;
        }

        private void SetDistortionActive(bool active)
        {
            for (var i = 0; i < _distortionObjects.Length; i++)
            {
                if (_distortionObjects[i] != null) _distortionObjects[i].SetActive(active);
            }

            for (var i = 0; i < _distortionRenderers.Length; i++)
            {
                if (_distortionRenderers[i] != null) _distortionRenderers[i].enabled = active;
            }
        }

        private static void CacheDistortion(
            GameObject root,
            out GameObject[] objects,
            out Renderer[] rootRenderers)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var objectList = new List<GameObject>(4);
            var rendererList = new List<Renderer>(2);
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (!UsesDistortion(renderer)) continue;
                if (renderer.gameObject == root)
                {
                    rendererList.Add(renderer);
                    continue;
                }

                var child = renderer.gameObject;
                if (!objectList.Contains(child)) objectList.Add(child);
            }

            objects = objectList.ToArray();
            rootRenderers = rendererList.ToArray();
        }

        private static bool UsesDistortion(Renderer renderer)
        {
            var materials = renderer.sharedMaterials;
            for (var i = 0; i < materials.Length; i++)
            {
                var material = materials[i];
                if (material == null) continue;
                var shaderName = material.shader != null ? material.shader.name : string.Empty;
                if (VfxStrippedRules.IsDistortionMaterial(material.name, shaderName)) return true;
            }

            return false;
        }

        private static int SelectBudgetLight(Light[] lights)
        {
            var best = -1;
            var bestRange = -1f;
            for (var i = 0; i < lights.Length; i++)
            {
                if (lights[i] == null || lights[i].range <= bestRange) continue;
                best = i;
                bestRange = lights[i].range;
            }

            return best;
        }

        private static void DisableLights(Light[] lights)
        {
            for (var i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null) lights[i].enabled = false;
            }
        }

        private static void ApplyEmissionScale(ParticleSystem system, float scale)
        {
            if (system == null || scale >= 1f) return;

            var emission = system.emission;
            emission.rateOverTimeMultiplier *= scale;
            emission.rateOverDistanceMultiplier *= scale;
            var count = emission.burstCount;
            if (count <= 0) return;

            var bursts = new ParticleSystem.Burst[count];
            emission.GetBursts(bursts);
            for (var i = 0; i < bursts.Length; i++)
            {
                var burst = bursts[i];
                var min = (short)Mathf.Max(1, Mathf.RoundToInt(burst.minCount * scale));
                var max = (short)Mathf.Max(min, Mathf.RoundToInt(burst.maxCount * scale));
                bursts[i] = new ParticleSystem.Burst(
                    burst.time, min, max, burst.cycleCount, burst.repeatInterval);
            }

            emission.SetBursts(bursts);
        }
    }
}
