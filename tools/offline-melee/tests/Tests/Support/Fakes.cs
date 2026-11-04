// Fixed-sequence and counting IRandomSource fakes: band boundaries and draw counts stay exact.
using System;
using Zombera.Core;

namespace Zombera.OfflineMelee.Tests
{
    /// <summary>Returns the supplied draws in order and counts them.</summary>
    public sealed class FixedSequenceRandomSource : IRandomSource
    {
        private readonly float[] _values;
        private int _index;

        public FixedSequenceRandomSource(params float[] values)
        {
            _values = values;
        }

        public int Draws { get; private set; }

        public float NextFloat01()
        {
            if (_index >= _values.Length)
            {
                throw new InvalidOperationException("Random sequence exhausted after " + _index + " draws.");
            }

            Draws++;
            return _values[_index++];
        }
    }

    /// <summary>Always returns the same value and counts every draw, to prove one draw per swing.</summary>
    public sealed class CountingRandomSource : IRandomSource
    {
        private readonly float _value;

        public CountingRandomSource(float value)
        {
            _value = value;
        }

        public int Draws { get; private set; }

        public float NextFloat01()
        {
            Draws++;
            return _value;
        }
    }
}
