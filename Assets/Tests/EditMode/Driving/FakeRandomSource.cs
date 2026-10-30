// Deterministic IRandomSource fake: replays a fixed sequence and counts draws.
using Zombera.Core;

namespace Zombera.Tests.Driving
{
    internal sealed class FakeRandomSource : IRandomSource
    {
        private readonly float[] _values;
        private int _index;

        public FakeRandomSource(params float[] values)
        {
            _values = values ?? new float[0];
        }

        public int Draws { get; private set; }

        public float NextFloat01()
        {
            Draws++;
            if (_values.Length == 0)
            {
                return 0f;
            }

            var value = _values[_index % _values.Length];
            _index++;
            return value;
        }
    }
}
