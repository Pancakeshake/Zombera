// Pure, reusable candidate list for one civilian witness scan: identified civilians only, nearest first. Anonymous
// fillers are dropped here, before any cone or ray, because Wanted cannot resolve a key without a person id.
namespace Zombera.Perception
{
    public sealed class CivilianWitnessPick
    {
        private readonly int[] _probeIndices;
        private readonly float[] _sqrDistances;
        private readonly int[] _order;

        public CivilianWitnessPick(int capacity)
        {
            var safeCapacity = capacity < 1 ? 1 : capacity;
            _probeIndices = new int[safeCapacity];
            _sqrDistances = new float[safeCapacity];
            _order = new int[safeCapacity];
        }

        public int Count { get; private set; }

        public void Clear()
        {
            Count = 0;
        }

        /// <summary>Keeps one candidate; false for an anonymous civilian or a full list.</summary>
        public bool Add(int probeIndex, int personId, float sqrDistance)
        {
            if (!CivilianWitnessRules.CanWitness(personId) || Count >= _probeIndices.Length) return false;

            _probeIndices[Count] = probeIndex;
            _sqrDistances[Count] = sqrDistance;
            Count++;
            return true;
        }

        public void SortNearestFirst()
        {
            CivilianWitnessRules.SortNearestFirst(_sqrDistances, _order, Count);
        }

        /// <summary>The caller's probe index of the rank-th nearest candidate. Call after SortNearestFirst.</summary>
        public int ProbeIndexAt(int rank)
        {
            return _probeIndices[_order[rank]];
        }
    }
}
