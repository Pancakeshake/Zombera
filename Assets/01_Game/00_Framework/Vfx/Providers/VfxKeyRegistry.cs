using System.Collections.Generic;

namespace Zombera.Vfx.Runtime
{
    /// <summary>String-to-int effect keys. The only allocation happens on the first registration of a string.</summary>
    public sealed class VfxKeyRegistry
    {
        private readonly Dictionary<string, int> _ids = new Dictionary<string, int>(64, System.StringComparer.Ordinal);
        private int _nextId;

        public int Count => _nextId;

        public VfxKey GetOrRegister(string id)
        {
            if (string.IsNullOrEmpty(id)) return new VfxKey(-1);

            if (_ids.TryGetValue(id, out var existing)) return new VfxKey(existing);

            var assigned = _nextId++;
            _ids.Add(id, assigned);
            return new VfxKey(assigned);
        }

        public bool TryGetId(string id, out int keyId)
        {
            if (string.IsNullOrEmpty(id))
            {
                keyId = -1;
                return false;
            }

            return _ids.TryGetValue(id, out keyId);
        }

        public int IdOf(string id)
        {
            return TryGetId(id, out var keyId) ? keyId : -1;
        }

        public void Clear()
        {
            _ids.Clear();
            _nextId = 0;
        }
    }
}
