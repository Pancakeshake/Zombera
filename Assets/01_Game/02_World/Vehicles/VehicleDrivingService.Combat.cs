// Scope: the combat-target veto while a unit is seated, plus the 0.5 s zombie contact damage tick.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Vehicles;
using Zombera.Combat;
using Zombera.Driving;
using Zombera.Systems;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        private readonly List<Unit> _zombieContactBuffer = new(16);

        private Func<Unit, bool> _allowsTarget;
        private float _zombieContactTimer;

        /// <summary>
        ///     True unless the unit is seated; the one predicate every combat gate asks through
        ///     <see cref="CombatTargetGate" />. A seated driver cannot be meleed, shot or encountered.
        /// </summary>
        private static bool AllowsTarget(Unit unit)
        {
            return unit == null || !VehicleOccupancy.IsSeated(unit);
        }

        private void RegisterCombatGate()
        {
            if (_allowsTarget != null) return;

            _allowsTarget = AllowsTarget;
            CombatTargetGate.Register(this, _allowsTarget);
        }

        private void UnregisterCombatGate()
        {
            CombatTargetGate.Unregister(this);
            _allowsTarget = null;
        }

        /// <summary>
        ///     While seated, every half second counts alive zombies inside the car's padded footprint and
        ///     applies the accumulated contact damage. Uses the UnitManager hash with the footprint's
        ///     diagonal as the search radius, so a zombie at either bumper is included.
        /// </summary>
        private void TickZombieCarContact(float dt)
        {
            var vehicle = _vehicle;
            if (_driver == null || vehicle == null)
            {
                _zombieContactTimer = 0f;
                return;
            }

            var tuning = _drivingTuning;
            _zombieContactTimer += dt;
            if (_zombieContactTimer < tuning.ZombieCarTickSeconds) return;

            _zombieContactTimer -= tuning.ZombieCarTickSeconds;
            if (_zombieContactTimer < 0f) _zombieContactTimer = 0f;

            var manager = UnitManager.Instance;
            if (manager == null) return;

            var centre = vehicle.transform.position;
            var footprint = vehicle.Footprint;
            var padding = tuning.ZombieCarContactPadding;
            var radius = Mathf.Sqrt(
                (footprint.HalfWidth * footprint.HalfWidth) + (footprint.HalfLength * footprint.HalfLength)) + padding;
            manager.FindNearbyUnits(centre, radius, _zombieContactBuffer);

            var zombies = CountContactZombies(_zombieContactBuffer, centre, vehicle.State.Yaw, in footprint, padding);
            if (zombies <= 0) return;

            vehicle.ApplyDamage(zombies * tuning.ZombieCarDamagePerSecond * tuning.ZombieCarTickSeconds);
        }

        private static int CountContactZombies(
            List<Unit> units,
            Vector3 centre,
            float yaw,
            in VehicleFootprint footprint,
            float padding)
        {
            var count = 0;
            for (var i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                if (unit == null || !unit.IsAlive) continue;
                if (unit.Faction != UnitFaction.Zombie && unit.Role != UnitRole.Zombie) continue;

                var position = unit.transform.position;
                if (VehicleFootprintQuery.Contains(
                        position.x,
                        position.z,
                        centre.x,
                        centre.z,
                        yaw,
                        footprint.HalfWidth,
                        footprint.HalfLength,
                        padding))
                {
                    count++;
                }
            }

            return count;
        }
    }
}
