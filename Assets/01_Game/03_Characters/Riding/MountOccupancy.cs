// Scope: process-wide registry of which unit is riding which horse, queried by combat gates,
// interaction and saves.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Characters.Riding
{
    /// <summary>
    ///     Live motion of the horse under a rider. <see cref="MountOccupancy.TryGetMotion" /> hands this to
    ///     weapons and pose code so a mounted shot reads the mount's speed and facing instead of the rider's
    ///     disabled NavMeshAgent, which reads zero velocity. Defined beside the occupancy map so the aggregate
    ///     Runtime.Player project, which compiles this file, also sees the type.
    /// </summary>
    public interface IMountMotion
    {
        /// <summary>Mount speed over its gallop top speed, clamped to 0..1.</summary>
        float SpeedRatio { get; }

        /// <summary>Spread multiplier from <see cref="Zombera.Riding.MountedAccuracy" />; 1 when halted.</summary>
        float GunSpreadMultiplier { get; }

        /// <summary>Horse yaw in Unity degrees: 0 faces +Z, 90 faces +X; wrapped to [0, 360).</summary>
        float YawDegrees { get; }
    }

    /// <summary>
    ///     Allocation-free map of the unit riding each horse (one entry per unit; v1 has one rider only).
    ///     Other systems (combat gates, interaction, saves) query <see cref="IsRiding" /> and
    ///     <see cref="TryGetHorse" /> instead of searching the hierarchy. Runtime only: reset on subsystem
    ///     registration, so a domain reload never leaves a stale seat.
    /// </summary>
    public static class MountOccupancy
    {
        private const int InitialCapacity = 4;

        private static readonly Dictionary<Unit, GameObject> _mounts =
            new Dictionary<Unit, GameObject>(InitialCapacity);

        /// <summary>Raised after a unit is seated on a live horse.</summary>
        public static event Action<Unit, GameObject> Mounted;

        /// <summary>Raised after a unit leaves a horse, by dismounting or by being moved to another one.</summary>
        public static event Action<Unit, GameObject> Dismounted;

        /// <summary>Number of units with a live horse; stale entries left by destroyed horses are ignored.</summary>
        public static int SeatedCount
        {
            get
            {
                var count = 0;
                foreach (var pair in _mounts)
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
            _mounts.Clear();
            Mounted = null;
            Dismounted = null;
        }

        /// <summary>Seats <paramref name="unit" /> on <paramref name="horse" />; a null or destroyed pair is ignored.</summary>
        public static void Seat(Unit unit, GameObject horse)
        {
            if (unit == null || horse == null)
            {
                return;
            }

            if (_mounts.TryGetValue(unit, out var previous))
            {
                if (previous == horse)
                {
                    return;
                }

                _mounts.Remove(unit);
                Dismounted?.Invoke(unit, previous);
            }

            _mounts.Add(unit, horse);
            Mounted?.Invoke(unit, horse);
        }

        /// <summary>Removes <paramref name="unit" />'s mount; a null or unseated unit is a no-op.</summary>
        public static void Unseat(Unit unit)
        {
            if (unit == null)
            {
                return;
            }

            if (!_mounts.TryGetValue(unit, out var horse))
            {
                return;
            }

            _mounts.Remove(unit);
            Dismounted?.Invoke(unit, horse);
        }

        /// <summary>True only while <paramref name="unit" /> has a live horse; null and destroyed units are unseated.</summary>
        public static bool IsRiding(Unit unit)
        {
            if (unit == null)
            {
                return false;
            }

            return _mounts.TryGetValue(unit, out var horse) && horse != null;
        }

        /// <summary>
        ///     Motion of the horse holding <paramref name="unit" />. False on foot, on a destroyed horse, or when
        ///     the horse has no <see cref="IMountMotion" />; the caller then keeps its on-foot behaviour.
        /// </summary>
        public static bool TryGetMotion(Unit unit, out IMountMotion motion)
        {
            motion = null;
            if (!TryGetHorse(unit, out var horse)) return false;

            motion = horse.GetComponent<IMountMotion>();
            return motion != null;
        }

        /// <summary>
        ///     Looks up the horse holding <paramref name="unit" />. A destroyed horse is pruned and reads as
        ///     unseated; a null or unseated unit returns false with <paramref name="horse" /> null.
        /// </summary>
        public static bool TryGetHorse(Unit unit, out GameObject horse)
        {
            horse = null;
            if (unit == null)
            {
                return false;
            }

            if (!_mounts.TryGetValue(unit, out var seated))
            {
                return false;
            }

            if (seated == null)
            {
                _mounts.Remove(unit);
                return false;
            }

            horse = seated;
            return true;
        }
    }
}
