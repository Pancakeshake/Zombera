using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>A deactivated pooled effect. Particle systems and lifetime are cached at construction.</summary>
    public sealed class VfxInstance
    {
        private readonly ParticleSystem[] _particles;
        private readonly float _lifetime;

        public VfxInstance(GameObject gameObject)
        {
            GameObject = gameObject;
            Transform = gameObject.transform;
            _particles = gameObject.GetComponentsInChildren<ParticleSystem>(true);
            _lifetime = MeasureLifetime(_particles);
        }

        public GameObject GameObject { get; }

        public Transform Transform { get; }

        public VfxPool Owner { get; set; }

        public float Lifetime => _lifetime;

        public void Play(Vector3 position, Quaternion rotation, float scale)
        {
            Transform.SetPositionAndRotation(position, rotation);
            Transform.localScale = Vector3.one * scale;
            GameObject.SetActive(true);

            for (var i = 0; i < _particles.Length; i++)
            {
                _particles[i].Clear(true);
                _particles[i].Play(true);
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
                emission.rateOverTimeMultiplier = rate01;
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
    }
}
