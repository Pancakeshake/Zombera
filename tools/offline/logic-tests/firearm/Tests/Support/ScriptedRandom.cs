// Deterministic IRandomSource for tests: every draw is scripted, and an unexpected draw throws.
using System;
using System.Collections.Generic;
using Zombera.Core;

namespace Zombera.LogicTests.Firearm
{
    internal sealed class ScriptedRandom : IRandomSource
    {
        private readonly Queue<float> _values;
        private int _draws;

        public ScriptedRandom(params float[] values)
        {
            _values = new Queue<float>(values);
        }

        /// <summary>How many draws the code under test actually took.</summary>
        public int Draws => _draws;

        public float NextFloat01()
        {
            if (_values.Count == 0)
            {
                throw new InvalidOperationException(
                    "Scripted random exhausted after " + _draws + " draw(s): the code consumed more randomness than expected.");
            }

            var value = _values.Dequeue();
            if (value < 0f || value >= 1f)
            {
                throw new InvalidOperationException("Scripted random value is outside [0,1): " + value);
            }

            _draws++;
            return value;
        }
    }
}
