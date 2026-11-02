using System.Collections.Generic;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     One-car-per-junction reservations, with a timeout so a car that never reaches the far side
    ///     cannot block a junction for the rest of the session. Pure and clock-injected: every method takes
    ///     the current time, so the timeout rule is testable without a running game.
    /// </summary>
    public sealed class TrafficJunctionReservations
    {
        private readonly struct Reservation
        {
            public readonly int CarId;
            public readonly float GrantedAtSeconds;

            public Reservation(int carId, float grantedAtSeconds)
            {
                CarId = carId;
                GrantedAtSeconds = grantedAtSeconds;
            }
        }

        private readonly Dictionary<int, Reservation> _byNode = new(8);

        /// <summary>Nodes currently reserved by a live (non-expired) car.</summary>
        public int Count => _byNode.Count;

        /// <summary>Reservations stolen from a car because the timeout elapsed. Diagnostic only.</summary>
        public int ExpiredGrantCount { get; private set; }

        /// <summary>
        ///     Grants <paramref name="nodeId" /> to <paramref name="carId" /> when the node is free, already
        ///     held by the same car, or held by a reservation older than <paramref name="timeoutSeconds" />.
        /// </summary>
        public bool TryReserve(int nodeId, int carId, float nowSeconds, float timeoutSeconds)
        {
            if (nodeId < 0 || carId < 0) return false;

            if (!_byNode.TryGetValue(nodeId, out var existing))
            {
                _byNode[nodeId] = new Reservation(carId, nowSeconds);
                return true;
            }

            if (existing.CarId == carId)
            {
                _byNode[nodeId] = new Reservation(carId, existing.GrantedAtSeconds);
                return true;
            }

            if (!IsExpired(existing, nowSeconds, timeoutSeconds)) return false;

            ExpiredGrantCount++;
            _byNode[nodeId] = new Reservation(carId, nowSeconds);
            return true;
        }

        /// <summary>True when <paramref name="carId" /> holds a live reservation for the node.</summary>
        public bool IsHeldBy(int nodeId, int carId, float nowSeconds, float timeoutSeconds)
        {
            return _byNode.TryGetValue(nodeId, out var existing)
                   && existing.CarId == carId
                   && !IsExpired(existing, nowSeconds, timeoutSeconds);
        }

        /// <summary>True when another car holds a live reservation for the node.</summary>
        public bool IsHeldByOther(int nodeId, int carId, float nowSeconds, float timeoutSeconds)
        {
            return _byNode.TryGetValue(nodeId, out var existing)
                   && existing.CarId != carId
                   && !IsExpired(existing, nowSeconds, timeoutSeconds);
        }

        /// <summary>Releases the node when this car is the holder; a stale release is a no-op.</summary>
        public void Release(int nodeId, int carId)
        {
            if (nodeId < 0) return;
            if (!_byNode.TryGetValue(nodeId, out var existing)) return;
            if (existing.CarId != carId) return;
            _byNode.Remove(nodeId);
        }

        /// <summary>Releases every live node; used when the graph is rebuilt or traffic is torn down.</summary>
        public void Clear()
        {
            _byNode.Clear();
        }

        /// <summary>
        ///     True when a reservation has aged past the timeout. A timeout of zero or less disables expiry,
        ///     which is the "hold until released" configuration.
        /// </summary>
        public static bool IsExpired(float grantedAtSeconds, float nowSeconds, float timeoutSeconds)
        {
            if (timeoutSeconds <= 0f) return false;
            return nowSeconds - grantedAtSeconds >= timeoutSeconds;
        }

        private static bool IsExpired(Reservation reservation, float nowSeconds, float timeoutSeconds)
        {
            return IsExpired(reservation.GrantedAtSeconds, nowSeconds, timeoutSeconds);
        }
    }
}
