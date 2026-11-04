using System;
using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>
    ///     Fixed-capacity anchor list for one tile. The array is allocated once (Unity serializes it); Add,
    ///     CopyTo and the indexer never allocate. Capacity is deliberately small because a tile needs a
    ///     handful of anchors, not one per prop.
    /// </summary>
    [Serializable]
    public sealed class AmbientVfxAnchorList
    {
        public const int DefaultCapacity = 8;

        [SerializeField] private AmbientVfxAnchor[] _anchors;
        [SerializeField] private int _count;

        public AmbientVfxAnchorList()
            : this(DefaultCapacity)
        {
        }

        public AmbientVfxAnchorList(int capacity)
        {
            _anchors = new AmbientVfxAnchor[capacity < 1 ? 1 : capacity];
            _count = 0;
        }

        public int Count => _count;

        public int Capacity => _anchors != null ? _anchors.Length : 0;

        public bool IsFull => _count >= Capacity;

        public AmbientVfxAnchor this[int index] => _anchors[index];

        /// <summary>Appends one anchor. False means the fixed capacity is full; nothing is overwritten.</summary>
        public bool Add(in AmbientVfxAnchor anchor)
        {
            if (_anchors == null || _count >= _anchors.Length) return false;
            _anchors[_count] = anchor;
            _count++;
            return true;
        }

        public void Clear() => _count = 0;

        /// <summary>Copies into a caller buffer; returns the copied count so the caller can bound a loop.</summary>
        public int CopyTo(AmbientVfxAnchor[] target)
        {
            if (target == null) return 0;
            var count = _count < target.Length ? _count : target.Length;
            for (var i = 0; i < count; i++) target[i] = _anchors[i];
            return count;
        }
    }
}
