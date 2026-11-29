using UnityEngine;

namespace Zombera.Characters.Modular
{
    /// <summary>
    ///     Lightweight rigidbody behaviour attached to spawned severed heads and limbs.
    ///     Supports attaching headwear/hair clones so hats/helmets fly off with a decapitated head.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SeveredLimbBehaviour : MonoBehaviour
    {
        [SerializeField] private Rigidbody _rigidbody;
        [SerializeField] private Transform _accessoryMount;
        [SerializeField] [Min(1f)] private float _lifetimeSeconds = 25f;
        [SerializeField] [Min(0.1f)] private float _angularImpulseScale = 14f;

        private float _despawnAt;
        private bool _armed;

        public Transform AccessoryMount => _accessoryMount != null ? _accessoryMount : transform;

        public void Launch(Vector3 linearImpulse, float lifetimeOverride = -1f)
        {
            EnsurePhysics();

            _rigidbody.isKinematic = false;
            _rigidbody.linearVelocity = Vector3.zero;
            _rigidbody.angularVelocity = Vector3.zero;

            var clampedImpulse = linearImpulse.sqrMagnitude < 0.01f
                ? (Vector3.up * 2.2f + Random.insideUnitSphere * 1.4f)
                : linearImpulse;

            _rigidbody.AddForce(clampedImpulse, ForceMode.Impulse);
            _rigidbody.AddTorque(Random.insideUnitSphere * _angularImpulseScale, ForceMode.Impulse);

            var ttl = lifetimeOverride > 0f ? lifetimeOverride : _lifetimeSeconds;
            _despawnAt = Time.time + ttl;
            _armed = true;
        }

        public void SetRendererPropertyBlock(MaterialPropertyBlock block)
        {
            if (block == null) return;

            var renderers = GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
                renderers[i].SetPropertyBlock(block);
        }

        private void Update()
        {
            if (!_armed || Time.time < _despawnAt) return;
            _armed = false;
            Destroy(gameObject);
        }

        private void EnsurePhysics()
        {
            if (_rigidbody == null)
            {
                _rigidbody = GetComponent<Rigidbody>();
                if (_rigidbody == null)
                {
                    _rigidbody = gameObject.AddComponent<Rigidbody>();
                    _rigidbody.mass = 3.2f;
                    _rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                }
            }

            if (GetComponentInChildren<Collider>() == null)
            {
                var sphere = gameObject.AddComponent<SphereCollider>();
                sphere.radius = 0.11f;
            }
        }
    }
}

