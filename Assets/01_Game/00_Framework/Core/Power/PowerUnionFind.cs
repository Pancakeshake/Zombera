// Minimal union-find over the source-and-pole index space used to collect networks.
namespace Zombera.Power
{
    internal sealed class PowerUnionFind
    {
        private readonly int[] _parent;
        private readonly int[] _rank;

        public PowerUnionFind(int count)
        {
            _parent = new int[count];
            _rank = new int[count];
            for (int i = 0; i < count; i++)
            {
                _parent[i] = i;
            }
        }

        public int Find(int index)
        {
            int root = index;
            while (_parent[root] != root)
            {
                root = _parent[root];
            }

            while (_parent[index] != index)
            {
                int next = _parent[index];
                _parent[index] = root;
                index = next;
            }

            return root;
        }

        public void Union(int left, int right)
        {
            int leftRoot = Find(left);
            int rightRoot = Find(right);
            if (leftRoot == rightRoot)
            {
                return;
            }

            if (_rank[leftRoot] < _rank[rightRoot])
            {
                _parent[leftRoot] = rightRoot;
                return;
            }

            _parent[rightRoot] = leftRoot;
            if (_rank[leftRoot] == _rank[rightRoot])
            {
                _rank[leftRoot] = _rank[leftRoot] + 1;
            }
        }
    }
}
