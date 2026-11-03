// Scope: F0 fire core - fixed-capacity circle set for fire hazard and safe-point queries.
using System;

namespace Zombera.Fire
{
    /// <summary>
    /// Query-only circles. Insertion order is stable so a caller can rely on the id it gets back.
    /// Every query is allocation-free and uses plain x/z floats.
    /// </summary>
    public sealed class FireHazardSet
    {
        private const int MaxPushPasses = 4;
        private const float ZeroDistance = 1e-6f;

        private readonly int[] _ids;
        private readonly float[] _centerXs;
        private readonly float[] _centerZs;
        private readonly float[] _radii;
        private int _count;

        public FireHazardSet(int capacity = 64)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));

            _ids = new int[capacity];
            _centerXs = new float[capacity];
            _centerZs = new float[capacity];
            _radii = new float[capacity];
        }

        public int Count => _count;

        public int Capacity => _ids.Length;

        /// <summary>Inserts a new circle or updates the circle with the same id. False when full.</summary>
        public bool Set(int id, float x, float z, float radius)
        {
            var safeRadius = radius > 0f ? radius : 0f;

            for (var i = 0; i < _count; i++)
            {
                if (_ids[i] != id) continue;

                _centerXs[i] = x;
                _centerZs[i] = z;
                _radii[i] = safeRadius;
                return true;
            }

            if (_count >= _ids.Length) return false;

            _ids[_count] = id;
            _centerXs[_count] = x;
            _centerZs[_count] = z;
            _radii[_count] = safeRadius;
            _count++;
            return true;
        }

        public bool Remove(int id)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_ids[i] != id) continue;

                RemoveAtSwap(i);
                return true;
            }

            return false;
        }

        public bool IsInside(float x, float z, out int id)
        {
            for (var i = 0; i < _count; i++)
            {
                var dx = x - _centerXs[i];
                var dz = z - _centerZs[i];
                var radius = _radii[i];
                if (dx * dx + dz * dz > radius * radius) continue;

                id = _ids[i];
                return true;
            }

            id = 0;
            return false;
        }

        /// <summary>
        /// Radially pushes the point out of every circle that contains it, repeating at most four
        /// times so overlapping circles get a chance to settle. A centre point is pushed along +x.
        /// </summary>
        public void NearestSafePoint(float fromX, float fromZ, float margin, out float x, out float z)
        {
            x = fromX;
            z = fromZ;
            var safeMargin = margin > 0f ? margin : 0f;

            for (var pass = 0; pass < MaxPushPasses; pass++)
            {
                if (!PushPass(safeMargin, ref x, ref z)) return;
            }
        }

        private bool PushPass(float margin, ref float x, ref float z)
        {
            var moved = false;
            for (var i = 0; i < _count; i++)
            {
                moved |= PushOutOf(i, margin, ref x, ref z);
            }

            return moved;
        }

        private bool PushOutOf(int index, float margin, ref float x, ref float z)
        {
            var dx = x - _centerXs[index];
            var dz = z - _centerZs[index];
            var radius = _radii[index];
            var distanceSq = dx * dx + dz * dz;
            if (distanceSq > radius * radius) return false;

            var distance = (float)Math.Sqrt(distanceSq);
            if (distance <= ZeroDistance)
            {
                dx = 1f;
                dz = 0f;
                distance = 1f;
            }

            var required = radius + margin;
            if (required <= distance) return false;

            var scale = required / distance;
            x = _centerXs[index] + dx * scale;
            z = _centerZs[index] + dz * scale;
            return true;
        }

        private void RemoveAtSwap(int index)
        {
            var last = _count - 1;
            if (index != last)
            {
                _ids[index] = _ids[last];
                _centerXs[index] = _centerXs[last];
                _centerZs[index] = _centerZs[last];
                _radii[index] = _radii[last];
            }

            _count = last;
        }
    }
}
