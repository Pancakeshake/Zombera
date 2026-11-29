using System;
using System.Collections.Generic;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Zombera.Tests.Inventory")]
#endif

namespace Zombera.Inventory
{
    public sealed partial class ItemContainer
    {
        internal struct Reservation
        {
            public long Id;
            public long InstanceId;
            public int Quantity;
            public long OwnerKey;
        }

        public bool TryReserve(
            in ItemStackKey key,
            long instanceId,
            int qty,
            long ownerKey,
            out long reservationId)
        {
            reservationId = 0L;
            if (qty <= 0 || !FindReservable(key, instanceId, qty, out var item))
            {
                return false;
            }

            reservationId = AllocateReservationId();
            _reservations.Add(new Reservation
            {
                Id = reservationId,
                InstanceId = item.InstanceId,
                Quantity = qty,
                OwnerKey = ownerKey
            });
            BumpVersion();
            return true;
        }

        /// <summary>
        /// Reserves a plain def id across every matching stack: clean stacks (no stolen
        /// provenance) first, then stolen ones, and within each tier by quality ascending and
        /// then insertion order. The single id releases every stack it touched.
        /// </summary>
        public bool TryReserve(string defId, int qty, long ownerKey, out long reservationId)
        {
            reservationId = 0L;
            if (qty <= 0 || string.IsNullOrEmpty(defId))
            {
                return false;
            }

            var order = new List<int>();
            CollectReserveOrder(defId, order);
            if (TotalAvailable(order) < qty)
            {
                return false;
            }

            reservationId = AllocateReservationId();
            ReserveAcross(order, qty, ownerKey, reservationId);
            BumpVersion();
            return true;
        }

        public void Release(long reservationId)
        {
            var released = false;
            for (var i = _reservations.Count - 1; i >= 0; i--)
            {
                if (_reservations[i].Id != reservationId)
                {
                    continue;
                }

                _reservations.RemoveAt(i);
                released = true;
            }

            if (released)
            {
                BumpVersion();
            }
        }

        private long AllocateReservationId()
        {
            if (_nextReservationId < long.MaxValue)
            {
                return _nextReservationId++;
            }

            var id = long.MaxValue;
            while (ReservationIdInUse(id))
            {
                id--;
            }

            return id;
        }

        private bool ReservationIdInUse(long id)
        {
            for (var i = 0; i < _reservations.Count; i++)
            {
                if (_reservations[i].Id == id)
                {
                    return true;
                }
            }

            return false;
        }

        private void CollectReserveOrder(string defId, List<int> order)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].DefId, defId, StringComparison.Ordinal))
                {
                    order.Add(i);
                }
            }

            for (var i = 1; i < order.Count; i++)
            {
                var current = order[i];
                var j = i - 1;
                while (j >= 0 && CompareReserveOrder(order[j], current) > 0)
                {
                    order[j + 1] = order[j];
                    j--;
                }

                order[j + 1] = current;
            }
        }

        private int CompareReserveOrder(int leftIndex, int rightIndex)
        {
            var left = _items[leftIndex];
            var right = _items[rightIndex];
            var leftTier = left.StolenFromOwnerKey == 0L ? 0 : 1;
            var rightTier = right.StolenFromOwnerKey == 0L ? 0 : 1;
            if (leftTier != rightTier)
            {
                return leftTier < rightTier ? -1 : 1;
            }

            return ((byte)left.Quality).CompareTo((byte)right.Quality);
        }

        private int TotalAvailable(List<int> order)
        {
            var total = 0;
            for (var i = 0; i < order.Count; i++)
            {
                var item = _items[order[i]];
                var available = item.Quantity - ReservedTotal(item.InstanceId);
                if (available > 0)
                {
                    total += available;
                }
            }

            return total;
        }

        private void ReserveAcross(List<int> order, int qty, long ownerKey, long reservationId)
        {
            var remaining = qty;
            for (var i = 0; i < order.Count && remaining > 0; i++)
            {
                var item = _items[order[i]];
                var available = item.Quantity - ReservedTotal(item.InstanceId);
                if (available <= 0)
                {
                    continue;
                }

                var take = Math.Min(available, remaining);
                _reservations.Add(new Reservation
                {
                    Id = reservationId,
                    InstanceId = item.InstanceId,
                    Quantity = take,
                    OwnerKey = ownerKey
                });
                remaining -= take;
            }
        }

        internal int VisibleQuantity(ItemInstance item)
        {
            if (item == null || _reservationViewOwnerKey == 0L)
            {
                return item == null ? 0 : item.Quantity;
            }

            var hidden = 0;
            for (var i = 0; i < _reservations.Count; i++)
            {
                var reservation = _reservations[i];
                if (reservation.InstanceId == item.InstanceId &&
                    reservation.OwnerKey != _reservationViewOwnerKey)
                {
                    hidden += reservation.Quantity;
                }
            }

            var visible = item.Quantity - hidden;
            return visible < 0 ? 0 : visible;
        }

        private bool FindReservable(in ItemStackKey key, long instanceId, int qty, out ItemInstance item)
        {
            if (instanceId != 0L)
            {
                if (!TryGetItem(instanceId, out item))
                {
                    return false;
                }

                return (string.IsNullOrEmpty(key.DefId) || Matches(item, key)) &&
                    item.Quantity - ReservedTotal(instanceId) >= qty;
            }

            for (var i = 0; i < _items.Count; i++)
            {
                var candidate = _items[i];
                if (Matches(candidate, key) && candidate.Quantity - ReservedTotal(candidate.InstanceId) >= qty)
                {
                    item = candidate;
                    return true;
                }
            }

            item = null;
            return false;
        }

        private int ReservedTotal(long instanceId)
        {
            var total = 0;
            for (var i = 0; i < _reservations.Count; i++)
            {
                if (_reservations[i].InstanceId == instanceId)
                {
                    total += _reservations[i].Quantity;
                }
            }

            return total;
        }

        private void ConsumeReservations(long instanceId, int qty, long viewerKey)
        {
            var remaining = qty;
            for (var i = _reservations.Count - 1; i >= 0 && remaining > 0; i--)
            {
                var reservation = _reservations[i];
                if (reservation.InstanceId != instanceId)
                {
                    continue;
                }

                if (viewerKey != 0L && reservation.OwnerKey != viewerKey)
                {
                    continue;
                }

                var take = Math.Min(reservation.Quantity, remaining);
                reservation.Quantity -= take;
                remaining -= take;
                if (reservation.Quantity <= 0)
                {
                    _reservations.RemoveAt(i);
                }
                else
                {
                    _reservations[i] = reservation;
                }
            }
        }
    }
}
