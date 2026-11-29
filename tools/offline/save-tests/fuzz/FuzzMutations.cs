// Shared corrupt-input layer for the save fuzzer: seeded truncation, byte flips and random strings.
using System;
using System.Text;

namespace Zombera.SaveFuzz
{
    internal static class FuzzMutations
    {
        internal const int Seeds = 1000;

        internal static byte[] Truncate(byte[] payload, Random rng)
        {
            var copy = new byte[rng.Next(0, payload.Length)];
            Array.Copy(payload, copy, copy.Length);
            return copy;
        }

        internal static byte[] FlipByte(byte[] payload, Random rng)
        {
            var copy = (byte[])payload.Clone();
            if (copy.Length > 0)
                copy[rng.Next(copy.Length)] ^= (byte)rng.Next(1, 256);
            return copy;
        }

        internal static byte[] Garbage(Random rng)
        {
            var bytes = new byte[rng.Next(0, 64)];
            rng.NextBytes(bytes);
            return bytes;
        }

        // Empty, ASCII and non-ASCII keys, so UTF-8 length prefixes differ from char counts.
        internal static string Text(Random rng, bool allowNull)
        {
            var roll = rng.Next(6);
            if (allowNull && roll == 0) return null;
            if (roll == 1) return string.Empty;
            var builder = new StringBuilder();
            var length = rng.Next(1, 24);
            for (var i = 0; i < length; i++)
                builder.Append(roll == 2 ? (char)rng.Next(0x400, 0x4FF) : (char)rng.Next('a', 'z' + 1));
            return builder.ToString();
        }

        internal static float Float(Random rng, float range) => (float)((rng.NextDouble() * 2.0 - 1.0) * range);

        internal static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
