using Zombera.Vfx;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Fixed-capacity queue of one-shot handles whose budget light must be released at a later time.</summary>
    public sealed class VfxTimedLightQueue
    {
        private readonly VfxHandle[] _handles;
        private readonly float[] _dueAt;
        private int _count;

        public VfxTimedLightQueue(int capacity)
        {
            var size = capacity < 1 ? 1 : capacity;
            _handles = new VfxHandle[size];
            _dueAt = new float[size];
        }

        public int Count => _count;

        public int Capacity => _handles.Length;

        public bool TryAdd(VfxHandle handle, float dueAt)
        {
            if (!handle.IsValid || _count >= _handles.Length) return false;
            _handles[_count] = handle;
            _dueAt[_count] = dueAt;
            _count++;
            return true;
        }

        /// <summary>Removes the earliest due entry; false when nothing is due. Oldest first on ties.</summary>
        public bool TryPopDue(float now, out VfxHandle handle)
        {
            handle = default;
            var best = -1;
            for (var i = 0; i < _count; i++)
            {
                if (_dueAt[i] > now) continue;
                if (best < 0 || _dueAt[i] < _dueAt[best]) best = i;
            }

            if (best < 0) return false;
            handle = _handles[best];
            _count--;
            _handles[best] = _handles[_count];
            _dueAt[best] = _dueAt[_count];
            _handles[_count] = default;
            _dueAt[_count] = 0f;
            return true;
        }

        public void Clear()
        {
            for (var i = 0; i < _count; i++)
            {
                _handles[i] = default;
                _dueAt[i] = 0f;
            }

            _count = 0;
        }
    }
}
