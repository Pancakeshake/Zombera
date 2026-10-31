// Scope: exposed-rider combat wiring, crash/death notifications and the 0.5 s zombie contact tick.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Riding;
using Zombera.Combat;
using Zombera.Driving;
using Zombera.Riding;
using Zombera.Systems;

namespace Zombera.World.Riding
{
    public sealed partial class RidingService
    {
        private readonly List<Unit> _zombieContactBuffer = new List<Unit>(16);

        private float _zombieContactTimer;

        /// <summary>
        ///     Every half second, each live horse counts zombies inside its padded footprint and applies the
        ///     accumulated contact damage. A seated rider splits the total; a riderless horse takes it in full.
        /// </summary>
        private void TickZombieHorseContact(float deltaSeconds)
        {
            var manager = UnitManager.Instance;
            var horses = RideableHorseRegistry.Count;
            if (manager == null || horses == 0)
            {
                _zombieContactTimer = 0f;
                return;
            }

            var tickSeconds = ResolveContactTickSeconds(horses);
            if (tickSeconds <= 0f)
            {
                _zombieContactTimer = 0f;
                return;
            }

            _zombieContactTimer += deltaSeconds;
            if (_zombieContactTimer < tickSeconds) return;

            _zombieContactTimer -= tickSeconds;
            if (_zombieContactTimer < 0f) _zombieContactTimer = 0f;

            for (var i = 0; i < horses; i++)
            {
                if (!RideableHorseRegistry.TryGetAt(i, out var horse) || horse == null || horse.IsDead) continue;
                ApplyHorseContact(horse, manager);
            }
        }

        private float ResolveContactTickSeconds(int horses)
        {
            for (var i = 0; i < horses; i++)
            {
                if (!RideableHorseRegistry.TryGetAt(i, out var horse) || horse == null || horse.IsDead) continue;
                return horse.Tuning.ContactTickSeconds;
            }

            return 0f;
        }

        private void ApplyHorseContact(RideableHorse horse, UnitManager manager)
        {
            var tuning = horse.Tuning;
            var centre = horse.transform.position;
            var padding = tuning.ContactPadding;
            var radius = Mathf.Sqrt((horse.HalfWidth * horse.HalfWidth) + (horse.HalfLength * horse.HalfLength))
                         + padding;
            manager.FindNearbyUnits(centre, radius, _zombieContactBuffer);

            var zombies = CountContactZombies(
                _zombieContactBuffer,
                centre,
                horse.State.YawDegrees,
                horse.HalfWidth,
                horse.HalfLength,
                padding);
            if (zombies <= 0) return;

            var total = zombies * tuning.ContactDamagePerZombiePerSecond * tuning.ContactTickSeconds;
            var rider = horse.Rider;
            if (rider == null)
            {
                horse.ApplyDamage(total);
                return;
            }

            ContactDamage.Split(total, tuning, out var horseShare, out var riderShare);
            horse.ApplyDamage(horseShare);
            ApplyRiderDamage(rider, riderShare, horse.gameObject);
        }

        private static int CountContactZombies(
            List<Unit> units,
            Vector3 centre,
            float yawDegrees,
            float halfWidth,
            float halfLength,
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
                        yawDegrees,
                        halfWidth,
                        halfLength,
                        padding))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>Crash throw: forced exit with placement, then the rider's scaled crash damage.</summary>
        public void NotifyHorseCrash(RideableHorse horse, float riderDamage)
        {
            if (horse == null || !ReferenceEquals(horse, _horse)) return;

            var rider = _rider;
            if (rider == null) return;

            Exit(true, true);
            ApplyRiderDamage(rider, riderDamage, horse.gameObject);
        }

        /// <summary>Zero horse health: forced exit with placement and the rider thrown, then HorseKilledEvent fires on the horse.</summary>
        public void NotifyHorseKilled(RideableHorse horse, float riderDamage)
        {
            if (horse == null || !ReferenceEquals(horse, _horse)) return;

            var rider = _rider;
            if (rider == null) return;

            Exit(true, true);
            ApplyRiderDamage(rider, riderDamage, horse.gameObject);
        }

        private static void ApplyRiderDamage(Unit rider, float amount, GameObject source)
        {
            if (rider == null || rider.Health == null || amount <= 0f) return;

            DamageSystem.ApplyDamage(rider.Health, amount, DamageType.Generic, source);
        }
    }
}
