// Scope: lazy, LRU-256 profile cache + the seed-source adapters (authored + region survivor; P3 adds population/crowd).
using System;
using System.Collections.Generic;

namespace Zombera.Social
{
    public sealed class NpcProfileRegistry
    {
        private const int Capacity = 256;

        private struct CacheEntry
        {
            public NpcProfile Profile;
            public long Stamp;
            public bool Pinned;
        }

        private readonly Dictionary<NpcKey, CacheEntry> _cache = new Dictionary<NpcKey, CacheEntry>(Capacity);
        private readonly HashSet<NpcKey> _cashSeeded = new HashSet<NpcKey>();
        private readonly NamePoolSet _names;
        private readonly Func<int> _worldSeed;
        private readonly List<INpcProfileSource> _sources;
        private long _stamp;
        private NpcSeedInputs _lastSeedInputs;
        private bool _lastBuiltFromSeed;

        /// <summary>Fixed seed, for tests and probes. The service passes a <see cref="Func{TResult}" /> instead.</summary>
        public NpcProfileRegistry(NamePoolSet names, int worldSeed, List<INpcProfileSource> sources)
            : this(names, () => worldSeed, sources)
        {
        }

        /// <summary>
        ///     The seed is read when a profile is GENERATED, not when the registry is built: the service outlives
        ///     scenes, so a New Game in the same run must not keep the previous slot's seed.
        /// </summary>
        public NpcProfileRegistry(NamePoolSet names, Func<int> worldSeed, List<INpcProfileSource> sources)
        {
            _names = names;
            _worldSeed = worldSeed;
            _sources = sources;
        }

        /// <summary>money-trade's wallet seam; set by <see cref="NpcDialogueService" /> once the session exists.</summary>
        public ISocialCashService CashService { get; set; }

        public int Count => _cache.Count;

        /// <summary>
        ///     Authored data wins; then a registered source; then deterministic generation from the key's seed.
        ///     <paramref name="authored" /> is the asset attached to the talkable (may be null).
        /// </summary>
        public NpcProfile Get(in NpcKey key, NpcAuthoredProfile authored)
        {
            if (!key.IsValid) return null;
            if (_cache.TryGetValue(key, out var cached))
            {
                cached.Stamp = ++_stamp;
                _cache[key] = cached;
                return cached.Profile;
            }

            var profile = Build(key, authored);
            if (profile == null) return null;

            Insert(key, profile, false);
            TrySeedCash(key);
            return profile;
        }

        private void TrySeedCash(in NpcKey key)
        {
            var service = CashService;
            if (service == null || !_lastBuiltFromSeed) return;
            if (!_cashSeeded.Add(key)) return;

            service.SeedNpc(key.Format(), in _lastSeedInputs);
        }

        private NpcProfile Build(in NpcKey key, NpcAuthoredProfile authored)
        {
            _lastBuiltFromSeed = false;
            if (authored != null)
            {
                var built = authored.ToProfile();
                if (key.Prefix == NpcKey.AuthoredPrefix) built.Key = key;
                return built;
            }

            if (_sources != null)
            {
                for (var i = 0; i < _sources.Count; i++)
                {
                    if (_sources[i] == null || !_sources[i].TryGetProfile(key, out var supplied) || supplied == null)
                        continue;

                    // A source is still seed-built: keep the wallet seeded from the same key inputs, or a
                    // crowd Beg would find an unknown wallet. Authored profiles above keep their fixed cash.
                    RememberSourceSeed(key, supplied);
                    return supplied;
                }
            }

            return Generate(key);
        }

        /// <summary>Reconstructs the source's generation inputs as far as the wallet math needs them.</summary>
        private void RememberSourceSeed(in NpcKey key, NpcProfile profile)
        {
            _lastSeedInputs = new NpcSeedInputs
            {
                Seed = SeedFor(key),
                BodyId = profile != null && profile.Sex == NpcSex.Female ? "HumanFemale" : "HumanMale",
                HouseKind = NpcHouseKind.Other,
                Storeys = 0,
                WorkKind = NpcWorkKind.Resident,
                HouseholdSize = 1,
                HomePlace = profile != null ? profile.HomePlace : string.Empty,
                SeedSource = profile != null && profile.SeedSource == NpcSeedSource.Population
                    ? "population"
                    : "crowd",
                PersonId = profile != null ? profile.PersonId : -1,
                NpcKey = key.Format()
            };
            _lastBuiltFromSeed = true;
        }

        /// <summary>
        ///     Region-survivor generation. The body id is unknown at runtime (UMA appearance is not exposed
        ///     yet), so sex is derived from the seed and marked TODO(uma-body-id); the same is true of
        ///     {place}, which needs the world street-name resolver (TODO(place-names)).
        /// </summary>
        private NpcProfile Generate(in NpcKey key)
        {
            var seed = SeedFor(key);
            var inputs = new NpcSeedInputs
            {
                Seed = seed,
                BodyId = (seed & 1UL) == 0UL ? "HumanMale" : "HumanFemale",
                HouseKind = NpcHouseKind.Other,
                Storeys = 0,
                WorkKind = NpcWorkKind.Resident,
                HouseholdSize = 1,
                HomePlace = string.Empty,
                SeedSource = "survivor",
                PersonId = -1,
                NpcKey = key.Format()
            };

            _lastSeedInputs = inputs;
            _lastBuiltFromSeed = true;
            var profile = NpcProfileGenerator.Generate(inputs, _names);
        NpcFactionIdentity.StampGeneratedSurvivor(profile);
        return profile;
        }

        private ulong SeedFor(in NpcKey key)
        {
            // Read per generation, never cached: a New Game in this run replaces the active world seed.
            var worldSeed = _worldSeed != null ? _worldSeed() : 0;
            return key.SeedFor(worldSeed);
        }

        /// <summary>
        ///     Drops every cached profile AND the cash-seeded markers: a New Game must seed fresh NPC wallets.
        ///     Pins live in the entries, so this drops them too. A load uses <see cref="ClearForLoad" /> instead,
        ///     so a restored wallet is not seeded again.
        /// </summary>
        public void Clear()
        {
            _cache.Clear();
            _cashSeeded.Clear();
        }

        /// <summary>
        ///     Drops every cached profile (and therefore every pin) but keeps the cash-seeded markers. Loading a slot
        ///     must not call <see cref="ISocialCashService.SeedNpc" /> again for a key whose wallet the slot already
        ///     holds.
        /// </summary>
        public void ClearForLoad()
        {
            _cache.Clear();
        }

        /// <summary>
        ///     Injects a profile read back from a save, so a recruited NPC keeps the name it was given. The entry is
        ///     pinned: a rebuild would generate a different NPC, and the next capture would save that impostor.
        /// </summary>
        public void Seed(in NpcKey key, NpcProfile profile)
        {
            if (!key.IsValid || profile == null) return;
            Insert(key, profile, true);
            _cashSeeded.Add(key);
        }

        private void Insert(in NpcKey key, NpcProfile profile, bool pinned)
        {
            if (_cache.Count >= Capacity) EvictOldest();
            _cache[key] = new CacheEntry { Profile = profile, Stamp = ++_stamp, Pinned = pinned };
        }

        /// <summary>Oldest-first, skipping pinned entries. When every entry is pinned nothing is evicted: insert past capacity.</summary>
        private void EvictOldest()
        {
            var oldestKey = default(NpcKey);
            var oldestStamp = long.MaxValue;
            foreach (var pair in _cache)
            {
                if (pair.Value.Pinned || pair.Value.Stamp >= oldestStamp) continue;
                oldestStamp = pair.Value.Stamp;
                oldestKey = pair.Key;
            }

            if (oldestStamp != long.MaxValue) _cache.Remove(oldestKey);
        }
    }
}
