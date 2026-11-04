// C6 deployed trap: a runtime-built component with a trigger collider and a primitive stand-in visual.
// No prefab, no scene/asset edit; built once and idempotent. Update only advances the fuse and reads
// Time.time, so it allocates nothing and never scans physics.
using UnityEngine;
using Zombera.Characters;
using Zombera.Crafting;

namespace Zombera.Inventory.Crafting
{
    [DisallowMultipleComponent]
    public sealed class DeployedTrap : MonoBehaviour
    {
        private static bool _loggedBuild;

        [SerializeField] private string _defId = string.Empty;
        [SerializeField] private float _armDelaySeconds = TrapTuning.ArmDelaySeconds;
        [SerializeField] private float _fuseSeconds = TrapTuning.FirecrackerFuseSeconds;
        [SerializeField] private float _spikeDamage = TrapTuning.SpikeDamage;
        [SerializeField] private float _spikeSlowSeconds = TrapTuning.SpikeSlowSeconds;

        private TrapDefinition _definition;
        private CraftingWorld _world;
        private string _trapId = string.Empty;
        private bool _built;
        private bool _spent;
        private float _armAt;
        private float _fuseAt;
        private float _lastNoiseAt = float.NegativeInfinity;
        private float _nextSpikeAt;

        public string TrapId
        {
            get { return _trapId; }
        }

        public bool IsSpent
        {
            get { return _spent; }
        }

        public void Initialize(CraftingWorld world, DeployedTrapState state)
        {
            if (state == null || _spent)
            {
                return;
            }

            _world = world;
            _trapId = state.trapId ?? string.Empty;
            _defId = state.defId ?? string.Empty;
            if (!TrapCatalog.TryGet(_defId, out _definition))
            {
                _spent = true;
                return;
            }

            transform.position = new Vector3(state.x, state.y, state.z);
            transform.rotation = Quaternion.Euler(0f, state.yaw, 0f);
            EnsureBuilt();
            _armAt = Time.time + _armDelaySeconds;
            _fuseAt = Time.time + _fuseSeconds;
        }

        private void Update()
        {
            if (_spent || !_definition.UsesFuse)
            {
                return;
            }

            if (Time.time < _fuseAt)
            {
                return;
            }

            PublishNoise();
            Consume();
        }

        private void OnTriggerEnter(Collider other)
        {
            if (_spent || !_definition.UsesTrigger || Time.time < _armAt || other == null)
            {
                return;
            }

            var damageable = other.GetComponentInParent<IDamageable>();
            if (damageable == null || damageable.IsDead)
            {
                return;
            }

            if (_definition.Kind == TrapKind.Spike)
            {
                if (Time.time < _nextSpikeAt)
                {
                    return;
                }

                _nextSpikeAt = Time.time + TrapTuning.SpikeRetriggerSeconds;
                damageable.TakeDamage(_spikeDamage, gameObject);
                var controller = other.GetComponentInParent<UnitController>();
                if (controller != null)
                {
                    controller.BeginMoveSpeedRamp(_spikeSlowSeconds, 0.35f);
                }

                PublishNoise();
                return;
            }

            PublishNoise();
            Consume();
        }

        private void PublishNoise()
        {
            if (!TrapNoiseRules.CanPublish(Time.time, _lastNoiseAt))
            {
                return;
            }

            _lastNoiseAt = Time.time;
            var position = transform.position;
            var plan = TrapNoiseRules.PlanFor(_definition, _trapId, position.x, position.y, position.z);
            TrapNoisePublisher.Publish(plan, gameObject);
        }

        private void Consume()
        {
            if (_spent)
            {
                return;
            }

            _spent = true;
            if (_world != null)
            {
                _world.Traps.Remove(_trapId);
            }

            Destroy(gameObject);
        }

        /// <summary>Idempotent build: one trigger collider and one primitive visual, never a second set.</summary>
        private void EnsureBuilt()
        {
            if (_built)
            {
                return;
            }

            _built = true;
            var trigger = gameObject.AddComponent<SphereCollider>();
            trigger.isTrigger = true;
            trigger.radius = _definition.Kind == TrapKind.Spike ? 0.45f : 0.65f;

            var visual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            visual.name = "TrapStandIn";
            visual.transform.SetParent(transform, false);
            visual.transform.localScale = _definition.Kind == TrapKind.Spike
                ? new Vector3(0.4f, 0.08f, 0.4f)
                : new Vector3(0.3f, 0.15f, 0.3f);
            var visualCollider = visual.GetComponent<Collider>();
            if (visualCollider != null)
            {
                Destroy(visualCollider);
            }

            if (_loggedBuild)
            {
                return;
            }

            _loggedBuild = true;
            Debug.Log("[DeployedTrap] built runtime stand-in (collider + primitive) for trap components.");
        }
    }
}
