namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Binary max-heap of frontier cells ordered by suitability (descending) and then by a
    /// seed-derived tie-break key (ascending), so every growth decision is reproducible from the
    /// biome seed while still varying between seeds.
    /// </summary>
    internal sealed class BiomeFrontierHeap
    {
        private int[] _cells;
        private float[] _scores;
        private ulong[] _keys;
        private int _count;

        public BiomeFrontierHeap(int capacity = 32)
        {
            var size = capacity < 4 ? 4 : capacity;
            _cells = new int[size];
            _scores = new float[size];
            _keys = new ulong[size];
        }

        public int Count => _count;

        public bool TryPeek(out int cell, out float score)
        {
            if (_count == 0)
            {
                cell = -1;
                score = 0f;
                return false;
            }

            cell = _cells[0];
            score = _scores[0];
            return true;
        }

        public void Push(int cell, float score, uint tieBreak)
        {
            if (_count == _cells.Length)
                Grow();

            var index = _count++;
            _cells[index] = cell;
            _scores[index] = score;
            _keys[index] = ((ulong)tieBreak << 32) | (uint)cell;

            while (index > 0)
            {
                var parent = (index - 1) >> 1;
                if (!IsBetter(index, parent))
                    break;
                Swap(index, parent);
                index = parent;
            }
        }

        public bool TryPop(out int cell)
        {
            cell = -1;
            if (_count == 0)
                return false;

            cell = _cells[0];
            _count--;

            if (_count == 0)
                return true;

            _cells[0] = _cells[_count];
            _scores[0] = _scores[_count];
            _keys[0] = _keys[_count];

            var index = 0;
            while (true)
            {
                var left = (index << 1) + 1;
                if (left >= _count)
                    break;

                var best = index;
                if (IsBetter(left, best))
                    best = left;

                var right = left + 1;
                if (right < _count && IsBetter(right, best))
                    best = right;

                if (best == index)
                    break;

                Swap(index, best);
                index = best;
            }

            return true;
        }

        private bool IsBetter(int a, int b) =>
            _scores[a] > _scores[b] || (_scores[a] == _scores[b] && _keys[a] < _keys[b]);

        private void Swap(int a, int b)
        {
            (_cells[a], _cells[b]) = (_cells[b], _cells[a]);
            (_scores[a], _scores[b]) = (_scores[b], _scores[a]);
            (_keys[a], _keys[b]) = (_keys[b], _keys[a]);
        }

        private void Grow()
        {
            var cells = new int[_cells.Length * 2];
            var scores = new float[_scores.Length * 2];
            var keys = new ulong[_keys.Length * 2];
            System.Array.Copy(_cells, cells, _count);
            System.Array.Copy(_scores, scores, _count);
            System.Array.Copy(_keys, keys, _count);
            _cells = cells;
            _scores = scores;
            _keys = keys;
        }
    }
}
