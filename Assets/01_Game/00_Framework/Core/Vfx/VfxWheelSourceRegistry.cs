using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>
    ///     Fixed-capacity registration table for <see cref="IVfxWheelSource" />. Registration and removal are
    ///     idempotent and allocation-free after construction; the VFX director iterates it on its 4 Hz tick.
    /// </summary>
    public sealed class VfxWheelSourceRegistry : IVfxWheelSourceCollection
    {
        public const int Capacity = 32;

        private readonly IVfxWheelSource[] _sources = new IVfxWheelSource[Capacity];
        private int _count;

        public int Count => _count;

        public IVfxWheelSource Get(int index)
        {
            if (index < 0 || index >= _count) return null;
            return _sources[index];
        }

        /// <summary>Adds a source once. Returns false only for a null/destroyed source or a full table.</summary>
        public bool Register(IVfxWheelSource source)
        {
            if (!IsAlive(source)) return false;

            for (var i = 0; i < _count; i++)
            {
                if (ReferenceEquals(_sources[i], source)) return true;
            }

            if (_count >= Capacity) return false;
            _sources[_count] = source;
            _count++;
            return true;
        }

        /// <summary>Removes a source if present. Removing an absent source is a no-op, not an error.</summary>
        public bool Unregister(IVfxWheelSource source)
        {
            if (source == null) return false;

            for (var i = 0; i < _count; i++)
            {
                if (!ReferenceEquals(_sources[i], source)) continue;
                _count--;
                _sources[i] = _sources[_count];
                _sources[_count] = null;
                return true;
            }

            return false;
        }

        public void Clear()
        {
            for (var i = 0; i < _count; i++) _sources[i] = null;
            _count = 0;
        }

        private static bool IsAlive(IVfxWheelSource source)
        {
            if (source == null) return false;
            return !(source is Object unityObject) || unityObject != null;
        }
    }
}
