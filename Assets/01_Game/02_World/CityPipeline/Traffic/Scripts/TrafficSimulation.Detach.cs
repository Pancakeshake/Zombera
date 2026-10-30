using System.Collections.Generic;

namespace Zombera.World.Traffic
{
    // The carjack seam of the pure simulation: a bound car leaves without a despawn report, because the
    // host keeps its instance instead of recycling it. A directed car queues the failure its service
    // already listens for, published once on the next step exactly like a pending spawn event.
    public sealed partial class TrafficSimulation
    {
        private readonly List<int> _pendingDirectedFailures = new();

        /// <summary>
        ///     Removes one active car from the simulation. The lane, reservation, spacing/neighbour and
        ///     pool state are freed exactly like a despawn, but the car is never added to
        ///     <see cref="DespawnedThisStep" /> because the host keeps the instance. A directed car queues
        ///     one <c>DirectedCarFailed</c> for the next step, and any arrival/failure already queued for
        ///     the id is dropped, so a detached car never reports again. False when the id is not active.
        /// </summary>
        public bool TryRemoveCar(int carId)
        {
            for (var i = 0; i < _cars.Count; i++)
            {
                if (_cars[i].Id != carId) continue;
                DetachCarAt(i);
                return true;
            }

            return false;
        }

        private void DetachCarAt(int index)
        {
            var car = _cars[index];
            PurgeDetachedReports(car.Id);
            if (car.IsDirected)
            {
                DirectedFailuresTotal++;
                _pendingDirectedFailures.Add(car.Id);
            }

            RemoveCarAt(index, TrafficDespawnReason.Detached, reportDespawn: false);
        }

        /// <summary>Drops the queued reports for an id the host now owns, so none can surface later.</summary>
        private void PurgeDetachedReports(int carId)
        {
            for (var i = _arrived.Count - 1; i >= 0; i--)
            {
                if (_arrived[i].CarId == carId) _arrived.RemoveAt(i);
            }

            RemoveId(_directedFailures, carId);
            RemoveId(_failedDirectedIds, carId);
            RemoveId(_pendingDirectedFailures, carId);
        }

        private static void RemoveId(List<int> ids, int carId)
        {
            for (var i = ids.Count - 1; i >= 0; i--)
            {
                if (ids[i] == carId) ids.RemoveAt(i);
            }
        }

        /// <summary>Publishes a detach's directed failure into the step's list, once, after the clear.</summary>
        private void PublishPendingDirectedFailures()
        {
            for (var i = 0; i < _pendingDirectedFailures.Count; i++)
                _directedFailures.Add(_pendingDirectedFailures[i]);
            _pendingDirectedFailures.Clear();
        }
    }
}
