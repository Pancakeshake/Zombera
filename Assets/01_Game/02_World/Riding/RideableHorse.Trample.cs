// Scope: the canter-plus trample — padded front-half scan, speed-scaled damage, knockback and 10% speed loss.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Driving;
using Zombera.Riding;
using Zombera.Systems;

namespace Zombera.World.Riding
{
    public sealed partial class RideableHorse
    {
        private readonly List<Unit> _trampleBuffer = new(16);
        private readonly VehicleVictimCooldown _trampleCooldown = new();

        /// <summary>Bodies trampled by this horse over its lifetime; the probe reports it.</summary>
        public int TrampleHitCount;

        /// <summary>Name of the last trampled body; only written on a hit.</summary>
        public string LastTrampleVictimName = string.Empty;

        /// <summary>
        ///     Looks only at the padded front half while cantering or galloping. Friendly units and the squad are
        ///     skipped before the footprint test, so they neither take damage nor slow the horse. This path
        ///     never calls the crash or death handlers: a trample cannot throw the rider.
        /// </summary>
        private void TickTrample()
        {
            if (IsDead || _rider == null) return;
            if (!TrampleRules.CanTrample(_state.Gait, _state.Speed, _tuning)) return;

            var manager = UnitManager.Instance;
            if (manager == null) return;

            var centre = transform.position;
            var padding = _tuning.TrampleFootprintPadding;
            var radius = Mathf.Sqrt((_halfWidth * _halfWidth) + (_halfLength * _halfLength)) + padding;
            manager.FindNearbyUnits(centre, radius, _trampleBuffer);

            var now = Time.time;
            var count = _trampleBuffer.Count;
            for (var i = 0; i < count; i++)
            {
                var unit = _trampleBuffer[i];
                if (unit == null) continue;

                var key = unit.GetInstanceID();
                var cooling = _trampleCooldown.IsCooling(key, now);
                if (!TrampleRules.IsValidHit(unit.IsAlive, ReferenceEquals(unit, _rider),
                        IsFriendlyTrampleTarget(unit), cooling)) continue;

                var position = unit.transform.position;
                if (!TrampleRules.InFrontHalf(position.x, position.z, centre.x, centre.z,
                        _state.YawDegrees, _halfWidth, _halfLength, padding)) continue;

                _trampleCooldown.Mark(key, now, _tuning.TrampleRehitSeconds);
                ResolveTrampleHit(unit);
            }
        }

        /// <summary>The squad and the player are never trampled; neutral survivors are fair game.</summary>
        private static bool IsFriendlyTrampleTarget(Unit unit)
        {
            return unit.Role is UnitRole.Player or UnitRole.SquadMember;
        }

        private void ResolveTrampleHit(Unit victim)
        {
            var rider = _rider;
            if (rider == null) return;

            var speed = _state.Speed;
            var damage = TrampleRules.Damage(speed, _tuning);
            if (damage > 0f && victim.Health != null)
                DamageSystem.ApplyDamage(victim.Health, damage, DamageType.Generic, rider.gameObject);

            var velocity = VelocityXZ;
            var magnitude = velocity.magnitude;
            if (magnitude > 0.0001f)
            {
                var knockback = velocity * (TrampleRules.KnockbackSpeed(speed, _tuning) / magnitude);
                victim.Controller?.ApplyKnockback(knockback);
            }

            _state.Speed = TrampleRules.SpeedAfterHit(_state.Speed, _tuning);
            TrampleHitCount++;
            LastTrampleVictimName = victim.name;
        }
    }
}
