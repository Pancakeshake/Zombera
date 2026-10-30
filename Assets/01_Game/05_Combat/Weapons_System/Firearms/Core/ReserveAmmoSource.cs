// Default IAmmoSource: the per-weapon reserve dictionary the firearm runtime already owned.
// The key resolver maps the caller's ammoId to the dictionary key (the active weapon id today), so a
// later shared-ammo source can replace this without changing reload.
using System;
using System.Collections.Generic;

namespace Zombera.Combat.Firearms
{
    public sealed class ReserveAmmoSource : IAmmoSource
    {
        private readonly IDictionary<string, int> _reserves;
        private readonly Func<string, string> _keyResolver;

        public ReserveAmmoSource(IDictionary<string, int> reserves, Func<string, string> keyResolver = null)
        {
            _reserves = reserves ?? throw new ArgumentNullException(nameof(reserves));
            _keyResolver = keyResolver;
        }

        public int CountAvailable(string ammoId)
        {
            var key = ResolveKey(ammoId);
            return key != null && _reserves.TryGetValue(key, out var rounds) && rounds > 0 ? rounds : 0;
        }

        public int Take(string ammoId, int count)
        {
            if (count <= 0) return 0;

            var key = ResolveKey(ammoId);
            if (key == null || !_reserves.TryGetValue(key, out var rounds) || rounds <= 0) return 0;

            var taken = rounds < count ? rounds : count;
            _reserves[key] = rounds - taken;
            return taken;
        }

        private string ResolveKey(string ammoId)
        {
            if (_keyResolver == null) return ammoId;
            return _keyResolver(ammoId);
        }
    }
}
