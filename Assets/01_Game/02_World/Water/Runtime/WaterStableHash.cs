using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// FNV-1a based stable hash for body fingerprints.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Deliberately NOT <c>string.GetHashCode</c> or <c>Animator.StringToHash</c>: both are allowed to vary between
    ///     runs and runtimes, and a fingerprint that changes when nothing changed makes every rebuild regenerate every
    ///     body - which is the exact cost the fingerprint exists to avoid. This is a fixed algorithm with fixed mixing,
    ///     so the same inputs produce the same value on any machine and in any session.
    ///     </para>
    ///     <para>
    ///     Float values are hashed by their bit pattern rather than their numeric value, so a value that differs only in
    ///     its last mantissa bit still produces a different fingerprint. That is intentional: this hash decides whether
    ///     geometry must be regenerated, and rounding the input would let a real geometry change slip through as a
    ///     no-op.
    ///     </para>
    /// </remarks>
    public struct WaterStableHash
    {
        private const ulong Offset = 14695981039346656037UL;
        private const ulong Prime = 1099511628211UL;

        private ulong _value;

        public WaterStableHash(ulong seed)
        {
            _value = Offset ^ seed;
        }

        public void Append(ulong value)
        {
            for (var i = 0; i < 8; i++)
            {
                _value ^= (value >> (i * 8)) & 0xFFUL;
                _value *= Prime;
            }
        }

        public void Append(long value) => Append(unchecked((ulong)value));

        public void Append(int value) => Append(unchecked((ulong)(uint)value));

        public void Append(bool value) => Append(value ? 1UL : 0UL);

        public void Append(float value) => Append(unchecked((ulong)(uint)System.BitConverter.SingleToInt32Bits(value)));

        public void Append(Vector2 value)
        {
            Append(value.x);
            Append(value.y);
        }

        public void Append(Vector3 value)
        {
            Append(value.x);
            Append(value.y);
            Append(value.z);
        }

        /// <summary>Appends a string's characters, or a single zero byte for null/empty, so the two differ.</summary>
        public void Append(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                Append(0UL);
                return;
            }

            for (var i = 0; i < value.Length; i++)
            {
                _value ^= value[i];
                _value *= Prime;
            }

            Append((ulong)value.Length);
        }

        public void Append(Rect value)
        {
            Append(value.x);
            Append(value.y);
            Append(value.width);
            Append(value.height);
        }

        public void Append(IReadOnlyList<Vector2> values)
        {
            if (values == null)
            {
                Append(-1);
                return;
            }

            Append(values.Count);
            for (var i = 0; i < values.Count; i++)
                Append(values[i]);
        }

        public void Append(IReadOnlyList<float> values)
        {
            if (values == null)
            {
                Append(-1);
                return;
            }

            Append(values.Count);
            for (var i = 0; i < values.Count; i++)
                Append(values[i]);
        }

        public ulong Finalize() => _value;
    }
}
