// Scope: deterministic random sources for prison tests: a seeded xorshift and a scripted queue.
using System;

namespace Zombera.Prison.Tests
{
    /// <summary>Seeded xorshift32 source; state can never become zero.</summary>
    public sealed class TestRandom : Zombera.Core.IRandomSource
    {
        private uint _state;

        /// <summary>Seeds the stream; zero is replaced with a non-zero constant.</summary>
        public TestRandom(uint seed)
        {
            _state = seed == 0u ? 0x9E3779B9u : seed;
        }

        /// <inheritdoc />
        public float NextFloat01()
        {
            var x = _state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _state = x;
            return (x >> 8) * (1f / 16777216f);
        }
    }

    /// <summary>Returns a fixed sequence of floats so tests can pin draw order.</summary>
    public sealed class ScriptedRandom : Zombera.Core.IRandomSource
    {
        private readonly float[] _values;
        private int _draws;

        /// <summary>Creates the queue from the supplied values.</summary>
        public ScriptedRandom(params float[] values)
        {
            _values = values;
        }

        /// <summary>How many values have been consumed.</summary>
        public int Draws
        {
            get { return _draws; }
        }

        /// <summary>How many values are left.</summary>
        public int Remaining
        {
            get { return _values.Length - _draws; }
        }

        /// <inheritdoc />
        public float NextFloat01()
        {
            if (_draws >= _values.Length)
            {
                throw new InvalidOperationException("ScriptedRandom exhausted after " + _draws + " draws.");
            }

            return _values[_draws++];
        }
    }
}
