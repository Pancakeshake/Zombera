// Fixed small set of legacy type ids an owner handler can retire. Construction allocates once; the
// per-poll IsRetired path only compares against a fixed string array.
using System;

namespace Zombera.Jobs
{
    public sealed class LegacyTypeRetirement
    {
        private readonly string[] _typeIds;
        private readonly bool[] _retired;

        public LegacyTypeRetirement(string[] typeIds)
        {
            var count = typeIds?.Length ?? 0;
            _typeIds = new string[count];
            _retired = new bool[count];
            for (var i = 0; i < count; i++)
            {
                _typeIds[i] = typeIds[i];
            }
        }

        public int Count => _typeIds.Length;

        public bool IsRetired(string typeId)
        {
            var index = IndexOf(typeId);
            return index >= 0 && _retired[index];
        }

        // Returns true only when the type was known and its state changed (so a repeat call is a no-op).
        public bool SetRetired(string typeId, bool retired)
        {
            var index = IndexOf(typeId);
            if (index < 0 || _retired[index] == retired)
            {
                return false;
            }

            _retired[index] = retired;
            return true;
        }

        private int IndexOf(string typeId)
        {
            if (string.IsNullOrEmpty(typeId))
            {
                return -1;
            }

            for (var i = 0; i < _typeIds.Length; i++)
            {
                if (string.Equals(_typeIds[i], typeId, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
