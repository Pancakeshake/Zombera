using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>16-entry ring of shader ripple sources: float4(x, z, startTime, strength).</summary>
    public sealed class RippleSourceBuffer
    {
        public const int Capacity = 16;

        private readonly float[] _x;
        private readonly float[] _z;
        private readonly float[] _startTime;
        private readonly float[] _strength;
        private int _next;
        private int _count;

        public RippleSourceBuffer()
        {
            _x = new float[Capacity];
            _z = new float[Capacity];
            _startTime = new float[Capacity];
            _strength = new float[Capacity];
        }

        public int Count => _count;

        public int NextSlot => _next;

        public void Push(float x, float z, float startTime, float strength)
        {
            _x[_next] = x;
            _z[_next] = z;
            _startTime[_next] = startTime;
            _strength[_next] = strength;

            _next++;
            if (_next >= Capacity) _next = 0;
            if (_count < Capacity) _count++;
        }

        public void Push(Vector3 position, float startTime, float strength)
        {
            Push(position.x, position.z, startTime, strength);
        }

        /// <summary>Fills all 16 shader slots in ring order. No allocation.</summary>
        public void CopyTo(Vector4[] destination)
        {
            if (destination == null || destination.Length < Capacity) return;

            for (var i = 0; i < Capacity; i++)
            {
                destination[i] = new Vector4(_x[i], _z[i], _startTime[i], _strength[i]);
            }
        }

        public int CountLive(float now, float lifetime)
        {
            var live = 0;
            for (var i = 0; i < Capacity; i++)
            {
                if (_strength[i] <= 0f) continue;
                var age = now - _startTime[i];
                if (age >= 0f && age <= lifetime) live++;
            }

            return live;
        }

        public void Clear()
        {
            for (var i = 0; i < Capacity; i++)
            {
                _x[i] = 0f;
                _z[i] = 0f;
                _startTime[i] = 0f;
                _strength[i] = 0f;
            }

            _next = 0;
            _count = 0;
        }
    }
}
