// Deterministic IRandomSource for tests: queued draws, then a configurable fallback.
using System.Collections.Generic;
using Zombera.Core;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class ScriptedRandomSource : IRandomSource
    {
        private readonly Queue<float> _values = new Queue<float>();

        public ScriptedRandomSource(params float[] values)
        {
            Fallback = 0.5f;
            if (values != null)
            {
                for (var i = 0; i < values.Length; i++)
                {
                    _values.Enqueue(values[i]);
                }
            }
        }

        public float Fallback { get; set; }

        public int DrawCount { get; private set; }

        public int Remaining { get { return _values.Count; } }

        public float NextFloat01()
        {
            DrawCount++;
            return _values.Count > 0 ? _values.Dequeue() : Fallback;
        }
    }

    public sealed class FixedRandomSource : IRandomSource
    {
        private readonly float _value;

        public FixedRandomSource(float value)
        {
            _value = value;
        }

        public int DrawCount { get; private set; }

        public float NextFloat01()
        {
            DrawCount++;
            return _value;
        }
    }
}
