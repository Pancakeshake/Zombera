// Haul handler trip mechanics: job/store resolution, reservation, the two transfer legs and the
// carried-load drop used by interrupt/cancel/completion.
using System;
using Zombera.Inventory;

namespace Zombera.Jobs.Handlers
{
    public sealed partial class HaulJobHandler
    {
        private WorkResult BeginTrip(long workerId, in JobView job)
        {
            if (!HaulJobArgs.TryRead(in job, out var args))
            {
                return WorkResult.Blocked;
            }

            var state = GetOrCreateJob(in job, in args);
            if (state == null)
            {
                return WorkResult.Blocked;
            }

            if (state.Delivered >= state.Target)
            {
                ReleaseJob(state);
                return WorkResult.Done;
            }

            var want = WantedQuantity(state, workerId);
            if (want < 1)
            {
                return WorkResult.Blocked;
            }

            var trip = TakeFreeTrip();
            if (trip == null || !_resolver.TryGetWorkerBag(workerId, out var bag))
            {
                return WorkResult.Blocked;
            }

            if (!TryReserve(state.Source, args.DefId, want, ReservationKey(workerId), out var quantity, out var reservationId))
            {
                return WorkResult.Blocked;
            }

            trip.Begin(workerId, state, bag, quantity, reservationId);
            return WorkResult.Retarget;
        }

        private WorkResult LoadAtSource(HaulTrip trip)
        {
            // The owner view shows this trip's reserved units (plus free stock) to the transfer, so the
            // def-level move consumes the reservation instead of double-counting it as free stock.
            trip.Source.ReservationViewOwnerKey = ReservationKey(trip.WorkerId);
            var result = Move(trip.Source, trip.Bag, trip.DefId, trip.Quantity);
            ReleaseReservation(trip);
            if (result != ItemTransactionResult.Ok)
            {
                trip.Reset();
                return WorkResult.Blocked;
            }

            trip.Phase = HaulPhase.ToDestination;
            return WorkResult.Retarget;
        }

        private WorkResult DeliverAtDestination(HaulTrip trip, in JobView job)
        {
            var result = Move(trip.Bag, trip.Destination, trip.DefId, trip.Quantity);
            if (result != ItemTransactionResult.Ok)
            {
                // Target full: keep the load in the bag; the board's no-progress timer blocks the job.
                return WorkResult.Blocked;
            }

            var state = trip.Job;
            var workerId = trip.WorkerId;
            state.Delivered += trip.Quantity;
            trip.Reset();
            if (state.Delivered >= state.Target)
            {
                ReleaseJob(state);
                return WorkResult.Done;
            }

            return BeginTrip(workerId, in job);
        }

        private HaulJobState GetOrCreateJob(in JobView job, in HaulArgs args)
        {
            var existing = FindJob(job.Id.Value);
            if (existing != null)
            {
                return existing;
            }

            var state = TakeFreeJob();
            if (state == null)
            {
                return null;
            }

            if (!ResolveSource(in args, job.Position, out var source, out var sourcePosition) ||
                !ResolveDestination(in args, source, sourcePosition, out var destination, out var destinationPosition) ||
                ReferenceEquals(source, destination))
            {
                state.Reset();
                return null;
            }

            var unitWeight = _resolver.UnitWeightKg(args.DefId);
            if (unitWeight <= 0f)
            {
                state.Reset();
                return null;
            }

            state.Begin(job.Id.Value, in args, source, destination, sourcePosition, destinationPosition, unitWeight);
            return state;
        }

        private int WantedQuantity(HaulJobState state, long workerId)
        {
            var remaining = state.Target - state.Delivered - InFlight(state.JobId);
            if (remaining <= 0)
            {
                return 0;
            }

            var limit = (int)Math.Floor(_resolver.FreeKg(workerId) / state.UnitWeightKg);
            if (limit < 1)
            {
                return 0;
            }

            state.Source.ReservationViewOwnerKey = ReservationKey(workerId);
            var stock = state.Source.Count(state.DefId);
            if (stock < limit)
            {
                limit = stock;
            }

            if (limit < 1)
            {
                return 0;
            }

            return limit < remaining ? limit : remaining;
        }

        // ---------------------------------------------------------------- resolution

        private bool ResolveSource(in HaulArgs args, JobVec2 fallback, out IItemStore source, out JobVec2 position)
        {
            if (!string.IsNullOrEmpty(args.SourceKey))
            {
                return TryGetKeyedStore(args.SourceKey, fallback, out source, out position);
            }

            source = null;
            if (!_resolver.TryFindNearestAccepting(fallback, args.FilterTag, args.DefId, null, out var key, out position))
            {
                return false;
            }

            return _resolver.TryGetStore(key, out source);
        }

        private bool ResolveDestination(
            in HaulArgs args,
            IItemStore source,
            JobVec2 sourcePosition,
            out IItemStore destination,
            out JobVec2 position)
        {
            if (!string.IsNullOrEmpty(args.DestinationKey))
            {
                return TryGetKeyedStore(args.DestinationKey, sourcePosition, out destination, out position);
            }

            destination = null;
            if (!_resolver.TryFindNearestAccepting(
                    sourcePosition,
                    args.FilterTag,
                    args.DefId,
                    source,
                    out var key,
                    out position))
            {
                return false;
            }

            return _resolver.TryGetStore(key, out destination);
        }

        private bool TryGetKeyedStore(string key, JobVec2 fallback, out IItemStore store, out JobVec2 position)
        {
            if (!_resolver.TryGetStore(key, out store))
            {
                position = default;
                return false;
            }

            if (!_resolver.TryGetStorePosition(key, out position))
            {
                position = fallback;
            }

            return true;
        }

        // ---------------------------------------------------------------- reservations

        private bool TryReserve(
            IItemStore source,
            string defId,
            int want,
            long ownerKey,
            out int quantity,
            out long reservationId)
        {
            quantity = 0;
            reservationId = 0L;
            if (source == null || want < 1 || !CanReserveByDefId(source))
            {
                return false;
            }

            source.ReservationViewOwnerKey = ownerKey;
            if (!source.TryReserve(defId, want, ownerKey, out reservationId))
            {
                return false;
            }

            quantity = want;
            return true;
        }

        // The def-id reserve is only overridden by ItemContainer; the interface's default body returns
        // false, which means "no unreserved stock" - never a successful reservation.
        private static bool CanReserveByDefId(IItemStore source) => source is ItemContainer;

        private static bool HasVisibleStock(IItemStore source, string defId, long ownerKey)
        {
            source.ReservationViewOwnerKey = ownerKey;
            return source.Count(defId) > 0;
        }

        private void ReleaseReservation(HaulTrip trip)
        {
            if (trip.ReservationId != 0L && trip.Source != null)
            {
                trip.Source.Release(trip.ReservationId);
            }

            trip.ReservationId = 0L;
        }

        // ---------------------------------------------------------------- drops

        private void DropCarried(HaulTrip trip)
        {
            if (trip.Bag == null || trip.Quantity <= 0)
            {
                return;
            }

            var target = PickDropStore(trip);
            if (target != null)
            {
                Move(trip.Bag, target, trip.DefId, trip.Quantity);
            }
        }

        private IItemStore PickDropStore(HaulTrip trip)
        {
            var state = trip.Job;
            if (state != null && state.Destination != null && state.Destination.CanAdd(trip.DefId, 1))
            {
                return state.Destination;
            }

            if (!_resolver.TryFindNearestAccepting(
                    trip.DestinationPosition,
                    trip.FilterTag,
                    trip.DefId,
                    trip.Bag,
                    out var key,
                    out _))
            {
                return null;
            }

            return _resolver.TryGetStore(key, out var store) && store.CanAdd(trip.DefId, 1) ? store : null;
        }

        private ItemTransactionResult Move(IItemStore from, IItemStore to, string defId, int quantity)
        {
            if (from == null || to == null || quantity <= 0 || ReferenceEquals(from, to))
            {
                return ItemTransactionResult.InvalidLine;
            }

            var transaction = _transaction;
            transaction.Clear();
            transaction.Add(from, to, defId, quantity);
            return ItemTransactions.TryApply(transaction, out _);
        }
    }
}
