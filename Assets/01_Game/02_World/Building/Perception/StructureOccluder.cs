// Perception transmission of one structure root (PLAN §7.4 + coordination.md "Stealth FINAL").
//
// The base values come from BuildPieceDef.Occluder; damage raises them through DamageStateThresholds, and a gate
// additionally reports IsOpen while its leaf stands open. Stealth resolves this via
// collider.GetComponentInParent<IPerceptionOccluder>(), so it must live on the structure ROOT (or on a collider's
// parent), not on a child visual.

using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.Perception;

namespace Zombera.World.Building
{
    /// <summary>
    ///     One structure's sight/sound transmission. Values are cached: the <see cref="IPerceptionOccluder" />
    ///     properties are read inside the perception ray loop, so they must not recompute damage bands per call.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StructureOccluder : MonoBehaviour, IPerceptionOccluder
    {
        [Header("Base profile (from the piece def)")]
        [SerializeField] [Range(0f, 1f)] private float _baseSightTransmission01;

        [SerializeField] [Range(0f, 1f)] private float _baseSoundTransmission01;

        [SerializeField] private bool _baseOpen;

        [Header("Gate leaf")]
        [SerializeField] private bool _isGate;
        [SerializeField] private Transform _gateLeaf;
        [SerializeField] [Min(0f)] private float _gateOpenAngleDegrees = 60f;

        private float _sightTransmission01;
        private float _soundTransmission01;
        private float _hpFraction = 1f;
        private bool _damageOpen;
        private bool _gateOpen;
        private StructureHealth _health;

        /// <inheritdoc />
        public float SightTransmission01 => _sightTransmission01;

        /// <inheritdoc />
        public float SoundTransmission01 => _soundTransmission01;

        /// <inheritdoc />
        public bool IsOpen => _baseOpen || _damageOpen || (_isGate && GateLeafIsOpen());

        /// <summary>Copies the piece's occluder profile and starts from an intact damage band.</summary>
        public void Configure(OccluderProfile profile, bool isGate = false)
        {
            _baseSightTransmission01 = Mathf.Clamp01(profile.SightTransmission01);
            _baseSoundTransmission01 = Mathf.Clamp01(profile.SoundTransmission01);
            _baseOpen = profile.IsOpen;
            _isGate = isGate;
            _gateOpen = false;
            ApplyDamageFraction(1f);
        }

        /// <summary>Gate controller hook; B3's gate prefab pushes its leaf state here.</summary>
        public void SetGateOpen(bool open) => _gateOpen = open;

        /// <summary>Optional leaf check for a gate whose controller only animates the transform.</summary>
        public void BindGateLeaf(Transform leaf, float openAngleDegrees = 60f)
        {
            _gateLeaf = leaf;
            _gateOpenAngleDegrees = Mathf.Max(0f, openAngleDegrees);
            _isGate = leaf != null;
        }

        /// <summary>Binds the authoritative structure health and mirrors every damage change into the bands.</summary>
        public void Bind(StructureHealth health)
        {
            if (_health == health) return;

            Unbind();
            _health = health;
            if (_health == null) return;

            _health.Damaged += OnDamaged;
            _health.Destroyed += OnHealthDestroyed;
            ApplyHealth(_health.CurrentHealth, _health.MaxHealth);
        }

        /// <summary>Manual path for tests and for hosts that do not own a <see cref="StructureHealth" />.</summary>
        public void ApplyDamageFraction(float hpFraction)
        {
            _hpFraction = Mathf.Clamp01(hpFraction);
            var state = DamageStateThresholds.Classify(_hpFraction);
            var damage = DamageStateThresholds.Transmission(state);
            _sightTransmission01 = Mathf.Max(_baseSightTransmission01, damage.SightTransmission01);
            _soundTransmission01 = Mathf.Max(_baseSoundTransmission01, damage.SoundTransmission01);
            _damageOpen = damage.IsOpen;
        }

        /// <summary>Absolute HP overload; a non-positive max is treated as undamaged rather than dividing by zero.</summary>
        public void ApplyHealth(float currentHp, float maxHp)
        {
            ApplyDamageFraction(maxHp > 0f ? currentHp / maxHp : 1f);
        }

        /// <summary>
        ///     Re-reads the bound <see cref="StructureHealth" />. Repair/upgrade hosts call this after <c>Heal</c>,
        ///     which (unlike <c>TakeDamage</c>) raises no event.
        /// </summary>
        public void RefreshFromHealth()
        {
            if (_health == null) return;
            ApplyHealth(_health.CurrentHealth, _health.MaxHealth);
        }

        private void OnDamaged(float amount, GameObject source)
        {
            if (_health == null) return;
            ApplyHealth(_health.CurrentHealth, _health.MaxHealth);
        }

        private void OnHealthDestroyed() => ApplyDamageFraction(0f);

        private bool GateLeafIsOpen()
        {
            if (_gateOpen) return true;
            if (_gateLeaf == null) return false;

            var yaw = Mathf.Abs(Mathf.DeltaAngle(0f, _gateLeaf.localEulerAngles.y));
            return yaw >= _gateOpenAngleDegrees;
        }

        private void Unbind()
        {
            if (_health == null) return;
            _health.Damaged -= OnDamaged;
            _health.Destroyed -= OnHealthDestroyed;
            _health = null;
        }

        private void OnDestroy() => Unbind();
    }
}
