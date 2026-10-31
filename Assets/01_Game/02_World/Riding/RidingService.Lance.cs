// Scope: the couched-lance mode — latch, tip sweep, hit resolution, Riding XP, noise and re-couch.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Core;
using Zombera.Data;
using Zombera.Driving;
using Zombera.Riding;
using Zombera.Systems;

namespace Zombera.World.Riding
{
    public sealed partial class RidingService
    {
        [Header("Couched lance")]
        [Tooltip("Right-hand tip offset from the horse root, in metres.")]
        [SerializeField] private float _lanceTipRight = LanceRules.DefaultTipRight;

        [Tooltip("Forward tip offset from the horse root, in metres.")]
        [SerializeField] private float _lanceTipForward = LanceRules.DefaultTipForward;

        [Tooltip("Radius the swept tip segment tests against.")]
        [SerializeField] private float _lanceSweepRadius = LanceRules.DefaultSweepRadius;

        [Tooltip("Extra query radius so a target beside the tip is still a candidate.")]
        [SerializeField] private float _lanceCandidatePadding = 1f;

        private readonly List<Unit> _lanceCandidates = new(16);
        private readonly VehicleVictimCooldown _lanceVictimCooldown = new();

        private LanceState _lanceState;
        private bool _lanceTipInitialized;
        private float _lancePreviousTipX;
        private float _lancePreviousTipZ;
        private Unit _lanceWeaponOwner;
        private WeaponSystem _lanceWeapon;
        private WeaponData _lanceWeaponData;
        private MeleeWeaponData _lanceData;

        /// <summary>Probe seam: true while the seated rider is holding a lance couch.</summary>
        public bool LanceCouched => _horse != null && _horse.LanceCouched;

        /// <summary>Runs every frame while Playing; the re-couch timer ticks even when no lance is drawn.</summary>
        private void TickLance(float deltaSeconds)
        {
            _lanceState.Tick(deltaSeconds);

            var rider = _rider;
            var horse = _horse;
            if (rider == null || horse == null)
            {
                horse?.SetLanceCouched(false);
                return;
            }

            ResolveLanceWeapon(rider);
            _lanceWeaponData = _lanceWeapon != null ? _lanceWeapon.EquippedWeapon : null;
            _lanceData = _lanceWeaponData != null ? _lanceWeaponData.meleeWeaponData : null;
            var lanceEquipped = _lanceData != null && _lanceData.meleeClass == MeleeClass.Lance;
            var blockHeld = PlayerInputController.ReadMountedBlockHeld();
            var ready = _lanceState.IsCouchReady;
            var speed = horse.Speed;

            // The couch is the pose, not the strike: it can begin at a gallop. Speed gates the tip sweep only.
            var couched = LanceRules.CanBeginCouch(lanceEquipped, blockHeld, ready, horse.Tuning);
            horse.SetLanceCouched(couched);
            if (!couched || !LanceRules.CanStrike(couched, speed, horse.Tuning))
            {
                _lanceTipInitialized = false;
                return;
            }

            TickLanceSweep(rider, horse);
        }

        private void ResolveLanceWeapon(Unit rider)
        {
            if (ReferenceEquals(rider, _lanceWeaponOwner)) return;

            _lanceWeaponOwner = rider;
            _lanceWeapon = rider != null ? rider.GetComponent<WeaponSystem>() : null;
        }

        private void TickLanceSweep(Unit rider, RideableHorse horse)
        {
            var state = horse.State;
            LanceRules.Tip(state.X, state.Z, state.YawDegrees, _lanceTipRight, _lanceTipForward,
                out var tipX, out var tipZ);

            if (!_lanceTipInitialized)
            {
                _lancePreviousTipX = tipX;
                _lancePreviousTipZ = tipZ;
                _lanceTipInitialized = true;
            }

            if (TryResolveLanceHit(rider, horse, tipX, tipZ))
            {
                _lanceTipInitialized = false;
                return;
            }

            _lancePreviousTipX = tipX;
            _lancePreviousTipZ = tipZ;
        }

        private bool TryResolveLanceHit(Unit rider, RideableHorse horse, float tipX, float tipZ)
        {
            var manager = UnitManager.Instance;
            if (manager == null) return false;

            var reach = Mathf.Sqrt((_lanceTipRight * _lanceTipRight) + (_lanceTipForward * _lanceTipForward));
            var radius = reach + _lanceSweepRadius + Mathf.Max(0f, _lanceCandidatePadding);
            manager.FindNearbyUnits(horse.transform.position, radius, _lanceCandidates);

            var now = Time.time;
            for (var i = 0; i < _lanceCandidates.Count; i++)
            {
                var unit = _lanceCandidates[i];
                if (unit == null) continue;

                var key = unit.GetInstanceID();
                var cooling = _lanceVictimCooldown.IsCooling(key, now);
                var permitted = CombatPermission.CanAttack(rider, unit);
                if (!LanceRules.IsValidHit(unit.IsAlive, ReferenceEquals(unit, rider), permitted, cooling))
                    continue;

                var position = unit.transform.position;
                if (!LanceRules.SweepHits(_lancePreviousTipX, _lancePreviousTipZ, tipX, tipZ,
                        position.x, position.z, _lanceSweepRadius)) continue;

                _lanceVictimCooldown.Mark(key, now, horse.Tuning.LanceVictimRehitSeconds);
                ApplyLanceHit(rider, horse, unit);
                return true;
            }

            return false;
        }

        private void ApplyLanceHit(Unit rider, RideableHorse horse, Unit victim)
        {
            var tuning = horse.Tuning;
            var effects = horse.Effects;
            var strength = rider.Stats != null ? rider.Stats.GetStrengthDamageMultiplier() : 1f;
            var speed = horse.Speed;
            var damage = LanceModel.Damage(_lanceWeaponData.baseDamage, speed, tuning, strength, in effects);
            var wasAlive = victim.IsAlive;
            var health = victim.Health;
            var healthBefore = health != null ? health.CurrentHealth : 0f;

            if (damage > 0f && health != null)
            {
                // DamageSystem pays Ranged XP only, so this Melee call cannot double-pay combat XP. Riding has
                // no base key, so RecordConfirmedHit below is the one Riding payment for this hit.
                DamageSystem.ApplyDamage(health, damage, rider.Stats, DamageType.Melee, rider.gameObject);
            }

            var dealtDamage = health != null && health.CurrentHealth < healthBefore;
            if (wasAlive && dealtDamage && rider.Stats != null)
            {
                rider.Stats.RecordConfirmedHit(
                    UnitStatKey.Riding, victim.GetInstanceID(), true, tuning.LanceHitXp, Time.time);
            }

            ApplyLanceKnockback(horse, victim, speed);

            horse.ApplyLanceSpeedLoss();
            _lanceState.OnHit(tuning);
            _lanceTipInitialized = false;
            horse.SetLanceCouched(false);
            PublishLanceNoise(rider, victim, tuning);
        }

        private static void ApplyLanceKnockback(RideableHorse horse, Unit victim, float speed)
        {
            var velocity = horse.VelocityXZ;
            var magnitude = velocity.magnitude;
            if (magnitude <= 0.0001f) return;

            var knockback = velocity * (LanceRules.KnockbackSpeed(speed, horse.Tuning) / magnitude);
            victim.Controller?.ApplyKnockback(knockback);
        }

        private static void PublishLanceNoise(Unit rider, Unit victim, HorseTuning tuning)
        {
            if (tuning.LanceNoiseRadius <= 0f) return;

            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = victim.transform.position,
                Radius = tuning.LanceNoiseRadius,
                NoiseType = NoiseType.Generic,
                Source = rider.gameObject
            });
        }

        /// <summary>Drops the latch, the tip history and the per-victim table when the saddle empties.</summary>
        private void ResetLanceState()
        {
            _lanceState = default;
            _lanceTipInitialized = false;
            _lanceVictimCooldown.Clear();
            _lanceWeaponOwner = null;
            _lanceWeapon = null;
            _lanceWeaponData = null;
            _lanceData = null;
            if (_horse != null) _horse.SetLanceCouched(false);
        }
    }
}
