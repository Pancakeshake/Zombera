using System;

namespace Zombera.Inventory
{
    /// <summary>Value snapshot of an item's mutable fields, so journals need no clone allocations.</summary>
    internal struct ItemSnapshot
    {
        public int Quantity;
        public ItemQuality Quality;
        public float Condition;
        public float MaxCondition;
        public int LoadedRounds;
        public long StolenFromOwnerKey;
        public ItemFlags Flags;

        public static ItemSnapshot Of(ItemInstance item)
        {
            return new ItemSnapshot
            {
                Quantity = item.Quantity,
                Quality = item.Quality,
                Condition = item.Condition,
                MaxCondition = item.MaxCondition,
                LoadedRounds = item.LoadedRounds,
                StolenFromOwnerKey = item.StolenFromOwnerKey,
                Flags = item.Flags
            };
        }

        public void RestoreTo(ItemInstance item)
        {
            item.Quantity = Quantity;
            item.Quality = Quality;
            item.Condition = Condition;
            item.MaxCondition = MaxCondition;
            item.LoadedRounds = LoadedRounds;
            item.StolenFromOwnerKey = StolenFromOwnerKey;
            item.Flags = Flags;
        }
    }

    public sealed partial class ItemContainer
    {
        /// <summary>Reusable rollback capture: arrays grow once and are then rented per mutation.</summary>
        internal sealed class ContainerState
        {
            public int Version;
            public long NextReservationId;
            public long ReservationViewOwnerKey;
            public ItemInstance[] OriginalItems = Array.Empty<ItemInstance>();
            public ItemSnapshot[] Snapshots = Array.Empty<ItemSnapshot>();
            public Reservation[] Reservations = Array.Empty<Reservation>();
            public int ItemCount;
            public int ReservationCount;

            public void EnsureCapacity(int itemCount, int reservationCount)
            {
                if (OriginalItems.Length < itemCount)
                {
                    OriginalItems = new ItemInstance[itemCount];
                    Snapshots = new ItemSnapshot[itemCount];
                }

                if (Reservations.Length < reservationCount)
                {
                    Reservations = new Reservation[reservationCount];
                }
            }

            public void ClearReferences()
            {
                for (var i = 0; i < OriginalItems.Length; i++)
                {
                    OriginalItems[i] = null;
                }

                ItemCount = 0;
                ReservationCount = 0;
            }
        }

        internal ContainerState CaptureState()
        {
            var state = new ContainerState();
            CaptureState(state);
            return state;
        }

        internal void CaptureState(ContainerState state)
        {
            if (state == null)
            {
                return;
            }

            state.EnsureCapacity(_items.Count, _reservations.Count);
            state.Version = _version;
            state.NextReservationId = _nextReservationId;
            state.ReservationViewOwnerKey = _reservationViewOwnerKey;
            state.ItemCount = _items.Count;
            for (var i = 0; i < _items.Count; i++)
            {
                state.OriginalItems[i] = _items[i];
                state.Snapshots[i] = ItemSnapshot.Of(_items[i]);
            }

            state.ReservationCount = _reservations.Count;
            for (var i = 0; i < _reservations.Count; i++)
            {
                state.Reservations[i] = _reservations[i];
            }
        }

        internal void RestoreState(ContainerState state)
        {
            if (state == null)
            {
                return;
            }

            _items.Clear();
            for (var i = 0; i < state.ItemCount; i++)
            {
                var original = state.OriginalItems[i];
                state.Snapshots[i].RestoreTo(original);
                _items.Add(original);
            }

            _reservations.Clear();
            for (var i = 0; i < state.ReservationCount; i++)
            {
                _reservations.Add(state.Reservations[i]);
            }

            _version = state.Version;
            _nextReservationId = state.NextReservationId;
            _reservationViewOwnerKey = state.ReservationViewOwnerKey;
            RecalculateUsage();
        }
    }
}
