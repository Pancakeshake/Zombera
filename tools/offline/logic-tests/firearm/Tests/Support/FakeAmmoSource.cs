// In-memory IAmmoSource that records the calls reload makes, so ownership bugs are visible.
using System.Collections.Generic;
using Zombera.Combat;

namespace Zombera.LogicTests.Firearm
{
    internal sealed class FakeAmmoSource : IAmmoSource
    {
        private readonly Dictionary<string, int> _rounds = new Dictionary<string, int>();

        public int TakeCalls { get; private set; }

        public string LastAmmoId { get; private set; }

        public int LastRequested { get; private set; }

        public void Set(string ammoId, int rounds)
        {
            _rounds[ammoId] = rounds;
        }

        public int CountAvailable(string ammoId)
        {
            return _rounds.TryGetValue(ammoId, out var rounds) && rounds > 0 ? rounds : 0;
        }

        public int Take(string ammoId, int count)
        {
            TakeCalls++;
            LastAmmoId = ammoId;
            LastRequested = count;

            if (count <= 0)
            {
                return 0;
            }

            if (!_rounds.TryGetValue(ammoId, out var rounds) || rounds <= 0)
            {
                return 0;
            }

            var taken = rounds < count ? rounds : count;
            _rounds[ammoId] = rounds - taken;
            return taken;
        }
    }
}
