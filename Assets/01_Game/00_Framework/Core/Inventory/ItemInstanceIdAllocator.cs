namespace Zombera.Inventory
{
    public sealed class ItemInstanceIdAllocator
    {
        private long _nextId;

        public ItemInstanceIdAllocator(long nextId = 1)
        {
            _nextId = nextId < 1 ? 1 : nextId;
        }

        public long NextId { get { return _nextId; } }

        public long Allocate()
        {
            var id = _nextId;
            if (_nextId < long.MaxValue)
            {
                _nextId++;
            }

            return id;
        }

        public void Observe(long existingId)
        {
            if (existingId < long.MaxValue && existingId + 1 > _nextId)
            {
                _nextId = existingId + 1;
            }
        }
    }
}
