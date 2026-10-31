// Scope: allocation-free registry of live rideable horses, joined in OnEnable, never found by a scene scan.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Small process-wide registry so the interaction provider and the riding host never call
    ///     FindObjectsByType. A horse registers in <c>OnEnable</c> and unregisters in <c>OnDisable</c>.
    /// </summary>
    public static class RideableHorseRegistry
    {
        private const int InitialCapacity = 8;

        private static readonly List<RideableHorse> _horses = new List<RideableHorse>(InitialCapacity);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _horses.Clear();
        }

        public static int Count => _horses.Count;

        /// <summary>Adds a horse once; a null or destroyed horse is ignored.</summary>
        public static void Register(RideableHorse horse)
        {
            if (horse == null || _horses.Contains(horse)) return;

            _horses.Add(horse);
        }

        /// <summary>Removes a horse; an unknown or null horse is a no-op.</summary>
        public static void Unregister(RideableHorse horse)
        {
            if (horse == null) return;

            _horses.Remove(horse);
        }

        /// <summary>Indexed read used by the probe; a null entry reads as false.</summary>
        public static bool TryGetAt(int index, out RideableHorse horse)
        {
            horse = null;
            if (index < 0 || index >= _horses.Count) return false;

            horse = _horses[index];
            return horse != null;
        }

        /// <summary>True when a live horse already carries this stable id; a blank id is never a match.</summary>
        public static bool ContainsId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;

            for (var i = 0; i < _horses.Count; i++)
            {
                var horse = _horses[i];
                if (horse == null) continue;
                if (string.Equals(horse.PersistentId, id, System.StringComparison.Ordinal)) return true;
            }

            return false;
        }

        /// <summary>Live unowned strays: not owned, not dead and not ridden. Used for the stray cap.</summary>
        public static int CountUnownedLiving()
        {
            var count = 0;
            for (var i = 0; i < _horses.Count; i++)
            {
                var horse = _horses[i];
                if (horse == null || horse.Owned || horse.IsDead || horse.Rider != null) continue;
                count++;
            }

            return count;
        }

        /// <summary>
        ///     Nearest unowned, living, riderless horse within <paramref name="maxDistance" /> of the XZ point.
        ///     Dead, owned and ridden horses are skipped without allocating.
        /// </summary>
        public static bool TryFindNearestUnowned(
            float x,
            float z,
            float maxDistance,
            out RideableHorse horse,
            out float distance)
        {
            horse = null;
            distance = 0f;
            var bestSqr = maxDistance > 0f ? maxDistance * maxDistance : 0f;
            if (bestSqr <= 0f) return false;

            for (var i = 0; i < _horses.Count; i++)
            {
                var candidate = _horses[i];
                if (candidate == null || candidate.Owned || !candidate.IsAvailable) continue;

                var deltaX = candidate.transform.position.x - x;
                var deltaZ = candidate.transform.position.z - z;
                var sqr = (deltaX * deltaX) + (deltaZ * deltaZ);
                if (sqr >= bestSqr) continue;

                bestSqr = sqr;
                horse = candidate;
            }

            if (horse == null) return false;

            distance = Mathf.Sqrt(bestSqr);
            return true;
        }

        /// <summary>
        ///     Nearest free, live horse within <paramref name="maxDistance" /> of the XZ point, by squared
        ///     distance. Dead and already-ridden horses are skipped without allocating.
        /// </summary>
        public static bool TryFindNearest(
            float x,
            float z,
            float maxDistance,
            out RideableHorse horse,
            out float distance)
        {
            horse = null;
            distance = 0f;
            var bestSqr = maxDistance > 0f ? maxDistance * maxDistance : 0f;
            if (bestSqr <= 0f) return false;

            for (var i = 0; i < _horses.Count; i++)
            {
                var candidate = _horses[i];
                if (candidate == null || !candidate.IsAvailable) continue;

                var delta = candidate.transform.position - new Vector3(x, 0f, z);
                var sqr = (delta.x * delta.x) + (delta.z * delta.z);
                if (sqr >= bestSqr) continue;

                bestSqr = sqr;
                horse = candidate;
            }

            if (horse == null) return false;

            distance = Mathf.Sqrt(bestSqr);
            return true;
        }
    }
}
