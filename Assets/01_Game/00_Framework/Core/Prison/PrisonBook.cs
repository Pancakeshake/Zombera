// Scope: prisoner storage with an index map and swap-remove; sentences live in the partial file.
using System;
using System.Collections.Generic;

namespace Zombera.Prison
{
    /// <summary>Holds Person-kind prisoners in save order and squad sentences as timers only.</summary>
    public sealed partial class PrisonBook
    {
        // Array-backed rather than List<T>: At must return a writable ref, and List<T> cannot.
        private PrisonerRecord[] _prisoners = new PrisonerRecord[4];
        private int _count;
        private readonly Dictionary<PrisonerKey, int> _indexByKey = new Dictionary<PrisonerKey, int>();

        /// <summary>Number of held Person-kind prisoners.</summary>
        public int Count
        {
            get { return _count; }
        }

        /// <summary>Adds a prisoner; refuses squad members and duplicate keys.</summary>
        public bool Add(in PrisonerRecord r)
        {
            if (r.Key.Kind == PrisonerKind.SquadMember || _indexByKey.ContainsKey(r.Key))
            {
                return false;
            }

            if (_count == _prisoners.Length)
            {
                Grow();
            }

            _indexByKey.Add(r.Key, _count);
            _prisoners[_count] = r;
            _count++;
            return true;
        }

        /// <summary>Removes a prisoner with swap-remove and keeps the index map correct.</summary>
        public bool Remove(PrisonerKey k)
        {
            int index;
            if (!_indexByKey.TryGetValue(k, out index))
            {
                return false;
            }

            var last = _count - 1;
            _prisoners[index] = _prisoners[last];
            _prisoners[last] = default;
            _count = last;
            _indexByKey.Remove(k);
            if (index != last)
            {
                _indexByKey[_prisoners[index].Key] = index;
            }

            return true;
        }

        /// <summary>True when the key is held as a prisoner.</summary>
        public bool Contains(PrisonerKey k)
        {
            return _indexByKey.ContainsKey(k);
        }

        /// <summary>Writable reference to the record at a storage index.</summary>
        public ref PrisonerRecord At(int i)
        {
            return ref _prisoners[i];
        }

        /// <summary>Finds the storage index for a key.</summary>
        public bool TryGetIndex(PrisonerKey k, out int index)
        {
            return _indexByKey.TryGetValue(k, out index);
        }

        /// <summary>Empties prisoners and sentences; restore always calls this first.</summary>
        public void Clear()
        {
            Array.Clear(_prisoners, 0, _count);
            _count = 0;
            _indexByKey.Clear();
            ClearSentences();
        }

        private void Grow()
        {
            var next = new PrisonerRecord[_prisoners.Length * 2];
            Array.Copy(_prisoners, next, _count);
            _prisoners = next;
        }
    }
}
