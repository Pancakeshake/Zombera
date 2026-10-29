// Scope: pure reference-keyed, insertion-ordered value stack for per-owner overrides.

#region

using System;
using System.Collections.Generic;

#endregion

namespace Zombera.Characters.DirectControl
{
    /// <summary>
    ///     Holds one value per owner object, keyed by reference identity and ordered by first insertion.
    ///     The top is the most recently inserted owner; re-setting an existing owner replaces its value
    ///     without moving it. A null owner is ignored.
    /// </summary>
    public sealed class OwnerKeyedStack<T>
    {
        private readonly List<Entry> _entries = new(2);

        /// <summary>Number of owners currently holding a value.</summary>
        public int Count => _entries.Count;

        /// <summary>
        ///     Adds <paramref name="value" /> for <paramref name="owner" />, or replaces the value of an
        ///     existing owner while keeping its original position. A null owner is ignored.
        /// </summary>
        public void Set(object owner, T value)
        {
            if (ReferenceEquals(owner, null)) return;

            var index = IndexOf(owner);
            if (index >= 0)
            {
                _entries[index] = new Entry(owner, value);
                return;
            }

            _entries.Add(new Entry(owner, value));
        }

        /// <summary>Removes only <paramref name="owner" />'s entry; an unknown or null owner returns false.</summary>
        public bool Remove(object owner)
        {
            if (ReferenceEquals(owner, null)) return false;

            var index = IndexOf(owner);
            if (index < 0) return false;

            _entries.RemoveAt(index);
            return true;
        }

        /// <summary>Reads the newest owner's value; returns false and default when the stack is empty.</summary>
        public bool TryPeekTop(out T value)
        {
            if (_entries.Count == 0)
            {
                value = default;
                return false;
            }

            value = _entries[_entries.Count - 1].Value;
            return true;
        }

        /// <summary>Reads a value by top-relative index, where 0 is the newest owner.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="index" /> is out of range.</exception>
        public T GetFromTop(int index)
        {
            if (index < 0 || index >= _entries.Count)
                throw new ArgumentOutOfRangeException(nameof(index));

            return _entries[_entries.Count - 1 - index].Value;
        }

        /// <summary>Removes every entry.</summary>
        public void Clear()
        {
            _entries.Clear();
        }

        /// <summary>Reference-identity lookup: <c>ReferenceEquals</c>, never a virtual or overloaded equality.</summary>
        private int IndexOf(object owner)
        {
            for (var i = 0; i < _entries.Count; i++)
                if (ReferenceEquals(_entries[i].Owner, owner))
                    return i;

            return -1;
        }

        private readonly struct Entry
        {
            public readonly object Owner;
            public readonly T Value;

            public Entry(object owner, T value)
            {
                Owner = owner;
                Value = value;
            }
        }
    }
}
