// Scope: process-wide registry of which unit is seated in which vehicle, queried by combat gates,
// perception and saves.

#region

using System;
using System.Collections.Generic;
using UnityEngine;

#endregion

namespace Zombera.Characters.Vehicles
{
    /// <summary>
    ///     Allocation-free map of the unit seated in each vehicle (one entry per unit; v1 has a driver only).
    ///     Other systems (combat gates, perception, saves) query <see cref="IsSeated" /> and
    ///     <see cref="TryGetVehicle" /> instead of searching the hierarchy.
    /// </summary>
    public static class VehicleOccupancy
    {
        private const int InitialCapacity = 4;

        private static readonly Dictionary<Unit, GameObject> _seats =
            new Dictionary<Unit, GameObject>(InitialCapacity);

        /// <summary>Raised after a unit is seated in a live vehicle.</summary>
        public static event Action<Unit, GameObject> Seated;

        /// <summary>Raised after a unit leaves a vehicle, by exiting or by being moved to another one.</summary>
        public static event Action<Unit, GameObject> Unseated;

        /// <summary>Number of units with a live vehicle; stale entries left by destroyed vehicles are ignored.</summary>
        public static int SeatedCount
        {
            get
            {
                var count = 0;
                foreach (var pair in _seats)
                {
                    if (pair.Value != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _seats.Clear();
            Seated = null;
            Unseated = null;
        }

        /// <summary>Seats <paramref name="unit" /> in <paramref name="vehicle" />; a null or destroyed pair is ignored.</summary>
        public static void Seat(Unit unit, GameObject vehicle)
        {
            if (unit == null || vehicle == null)
            {
                return;
            }

            if (_seats.TryGetValue(unit, out var previous))
            {
                if (previous == vehicle)
                {
                    return;
                }

                _seats.Remove(unit);
                Unseated?.Invoke(unit, previous);
            }

            _seats.Add(unit, vehicle);
            Seated?.Invoke(unit, vehicle);
        }

        /// <summary>Removes <paramref name="unit" />'s seat; a null or unseated unit is a no-op.</summary>
        public static void Unseat(Unit unit)
        {
            if (unit == null)
            {
                return;
            }

            if (!_seats.TryGetValue(unit, out var vehicle))
            {
                return;
            }

            _seats.Remove(unit);
            Unseated?.Invoke(unit, vehicle);
        }

        /// <summary>True only while <paramref name="unit" /> has a live vehicle; null and destroyed units are unseated.</summary>
        public static bool IsSeated(Unit unit)
        {
            if (unit == null)
            {
                return false;
            }

            return _seats.TryGetValue(unit, out var vehicle) && vehicle != null;
        }

        /// <summary>
        ///     Looks up the vehicle holding <paramref name="unit" />. A destroyed vehicle is pruned and reads as
        ///     unseated; a null or unseated unit returns false with <paramref name="vehicle" /> null.
        /// </summary>
        public static bool TryGetVehicle(Unit unit, out GameObject vehicle)
        {
            vehicle = null;
            if (unit == null)
            {
                return false;
            }

            if (!_seats.TryGetValue(unit, out var seated))
            {
                return false;
            }

            if (seated == null)
            {
                _seats.Remove(unit);
                return false;
            }

            vehicle = seated;
            return true;
        }
    }
}
