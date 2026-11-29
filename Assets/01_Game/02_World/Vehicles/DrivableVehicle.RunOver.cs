// Scope: run-over resolution for Units (zombies, NPCs and squad members) at the car's post-step footprint.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Vehicles;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Driving;
using Zombera.Systems;

namespace Zombera.World.Vehicles
{
    public sealed partial class DrivableVehicle
    {
        private readonly List<Unit> _runOverUnits = new(16);
        private readonly VehicleVictimCooldown _victimCooldown = new();

        /// <summary>Units hit by this car over its lifetime, reported by the driving probe.</summary>
        public int UnitHitCount;

        /// <summary>Civilians hit by this car over its lifetime, reported by the driving probe.</summary>
        public int CivilianHitCount;

        /// <summary>Name of the last victim hit; only written on a hit, never per frame.</summary>
        public string LastVictimName = string.Empty;

        /// <summary>True when the last victim hit died from the impact.</summary>
        public bool LastKilled;

        /// <summary>
        ///     Scans units near the post-step pose while the car is fast enough and resolves one hit per
        ///     victim per cooldown window. Uses the UnitManager spatial hash rather than physics because it
        ///     returns unit roots directly (no collider walk) and the query reuses a preallocated list.
        /// </summary>
        private void TickRunOver(float impactSpeed)
        {
            if (impactSpeed < _drivingTuning.VictimMinSpeed) return;

            var driver = _driver;
            if (driver == null) return;

            var manager = UnitManager.Instance;
            if (manager == null) return;

            var centre = SweepCentre(out var halfTravel);
            var padding = _drivingTuning.VictimFootprintPadding;
            var radius = Mathf.Sqrt(
                (_footprint.HalfWidth * _footprint.HalfWidth) + (_footprint.HalfLength * _footprint.HalfLength)) + padding + halfTravel;
            manager.FindNearbyUnits(centre, radius, _runOverUnits);

            var now = Time.time;
            var count = _runOverUnits.Count;
            for (var i = 0; i < count; i++)
            {
                var unit = _runOverUnits[i];
                if (!IsRunOverCandidate(unit, driver, padding)) continue;

                var key = unit.GetHashCode();
                if (_victimCooldown.IsCooling(key, now)) continue;

                _victimCooldown.Mark(key, now, _drivingTuning.VictimRehitSeconds);
                ResolveUnitVictim(unit, driver, impactSpeed);
                if (_driver == null) return;
            }
        }

        private bool IsRunOverCandidate(Unit unit, Unit driver, float padding)
        {
            if (unit == null || ReferenceEquals(unit, driver)) return false;
            if (!unit.IsAlive) return false;

            return InSweptFootprint(unit.transform.position, padding);
        }

        /// <summary>
        /// Midpoint of this frame's move from the pre-step pose to the current one, with half the travel, so a
        /// spatial query around it reaches every body the swept footprint can cover.
        /// </summary>
        private Vector3 SweepCentre(out float halfTravel)
        {
            var moveX = _state.X - _preStepState.X;
            var moveZ = _state.Z - _preStepState.Z;
            halfTravel = 0.5f * Mathf.Sqrt((moveX * moveX) + (moveZ * moveZ));
            return new Vector3(_preStepState.X + (moveX * 0.5f), transform.position.y, _preStepState.Z + (moveZ * 0.5f));
        }

        // Tests the footprint swept over the whole frame: up to 8 fixed steps per frame can carry a fast car
        // further than its own length, and the post-step pose alone then steps over a body.
        private bool InSweptFootprint(Vector3 position, float padding)
        {
            return VehicleFootprintQuery.SweptContains(
                position.x,
                position.z,
                _preStepState.X,
                _preStepState.Z,
                _state.X,
                _state.Z,
                _state.Yaw,
                _footprint.HalfWidth,
                _footprint.HalfLength,
                padding);
        }

        private void ResolveUnitVictim(Unit unit, Unit driver, float impactSpeed)
        {
            var victimName = unit.name;
            var victimPosition = unit.transform.position;
            var controller = unit.Controller;
            var outcome = CrashRules.ResolveVictim(impactSpeed, in _effects, _drivingTuning);
            var health = unit.Health;
            if (outcome.VictimDamage > 0f)
            {
                DamageSystem.ApplyDamage(health, outcome.VictimDamage, DamageType.Generic, driver.gameObject);
            }

            var killed = health != null && health.IsDead;
            if (outcome.Knockdown) ApplyVictimKnockback(controller, impactSpeed);

            _state.ForwardSpeed *= outcome.SpeedRetention;
            ApplyDamage(outcome.CarDamage);

            UnitHitCount++;
            LastVictimName = victimName;
            _lastImpactSpeed = impactSpeed;
            LastKilled = killed;
            PublishVehicleHit(driver, unit, victimPosition, impactSpeed, killed, false, -1);
        }

        private void ApplyVictimKnockback(UnitController controller, float impactSpeed)
        {
            if (controller == null) return;

            var velocityX = _state.VelocityX;
            var velocityZ = _state.VelocityZ;
            var magnitude = Mathf.Sqrt((velocityX * velocityX) + (velocityZ * velocityZ));
            if (magnitude < 0.0001f) return;

            var scale = impactSpeed * _drivingTuning.VictimKnockbackPerMps / magnitude;
            controller.ApplyKnockback(new Vector3(velocityX * scale, 0f, velocityZ * scale));
        }

        private void PublishVehicleHit(
            Unit driver,
            Unit victim,
            Vector3 point,
            float impactSpeed,
            bool killed,
            bool isCivilian,
            int civilianId)
        {
            CoreEventBus.PublishGlobal(new VehicleHitEvent
            {
                Driver = driver,
                Victim = victim,
                VehicleKey = gameObject.GetHashCode(),
                Point = point,
                ImpactSpeed = impactSpeed,
                Killed = killed,
                IsCivilian = isCivilian,
                CivilianId = civilianId
            });
        }
    }
}
