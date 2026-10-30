using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>
    /// Rollback journal with reusable entry slots. A pooled journal keeps its entries and state
    /// arrays between calls; <see cref="Reset" /> drops every stored reference so a finished
    /// transaction cannot pin a store or its items.
    /// </summary>
    internal sealed class ItemTransactionJournal
    {
        private readonly List<Entry> _entries = new List<Entry>();
        private int _count;

        public void Snapshot(IItemStore store)
        {
            if (store == null || Contains(store))
            {
                return;
            }

            var entry = EntryAt(_count);
            _count++;
            entry.Store = store;
            if (store is ItemContainer container)
            {
                if (entry.Container == null)
                {
                    entry.Container = new ItemContainer.ContainerState();
                }

                container.CaptureState(entry.Container);
                return;
            }

            if (entry.Generic == null)
            {
                entry.Generic = new GenericStoreState();
            }

            entry.Generic.Capture(store);
        }

        public void Rewind()
        {
            for (var i = _count - 1; i >= 0; i--)
            {
                var entry = _entries[i];
                if (entry.Store is ItemContainer container)
                {
                    container.RestoreState(entry.Container);
                    continue;
                }

                entry.Generic?.Restore(entry.Store);
            }
        }

        /// <summary>Clears the journal while keeping entry objects and their buffers for reuse.</summary>
        public void Reset()
        {
            for (var i = 0; i < _count; i++)
            {
                var entry = _entries[i];
                entry.Store = null;
                entry.Container?.ClearReferences();
                entry.Generic?.ClearReferences();
            }

            _count = 0;
        }

        private bool Contains(IItemStore store)
        {
            for (var i = 0; i < _count; i++)
            {
                if (ReferenceEquals(_entries[i].Store, store))
                {
                    return true;
                }
            }

            return false;
        }

        private Entry EntryAt(int index)
        {
            if (index < _entries.Count)
            {
                return _entries[index];
            }

            var entry = new Entry();
            _entries.Add(entry);
            return entry;
        }

        private sealed class Entry
        {
            public IItemStore Store;
            public ItemContainer.ContainerState Container;
            public GenericStoreState Generic;
        }
    }

    /// <summary>Reusable capture for non-container stores; the store still supplies its own copy.</summary>
    internal sealed class GenericStoreState
    {
        private readonly List<ItemInstance> _buffer = new List<ItemInstance>();
        private readonly List<ItemInstance> _removed = new List<ItemInstance>();

        public ItemInstance[] Items = Array.Empty<ItemInstance>();
        public ItemSnapshot[] Snapshots = Array.Empty<ItemSnapshot>();
        public int Count;

        public void Capture(IItemStore store)
        {
            _buffer.Clear();
            store.CopyInstances(_buffer);
            EnsureCapacity(_buffer.Count);
            Count = _buffer.Count;
            for (var i = 0; i < Count; i++)
            {
                var item = _buffer[i];
                Items[i] = item;
                Snapshots[i] = ItemSnapshot.Of(item);
            }

            _buffer.Clear();
        }

        public void Restore(IItemStore store)
        {
            _removed.Clear();
            store.RemoveAll(_removed);
            _removed.Clear();
            for (var i = 0; i < Count; i++)
            {
                var item = Items[i];
                Snapshots[i].RestoreTo(item);
                store.TryAdd(item, out _);
            }
        }

        public void ClearReferences()
        {
            for (var i = 0; i < Items.Length; i++)
            {
                Items[i] = null;
            }

            _buffer.Clear();
            _removed.Clear();
            Count = 0;
        }

        private void EnsureCapacity(int count)
        {
            if (Items.Length < count)
            {
                Items = new ItemInstance[count];
                Snapshots = new ItemSnapshot[count];
            }
        }
    }
}
