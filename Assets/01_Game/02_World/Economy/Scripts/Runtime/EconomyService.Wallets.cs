// Wallet/profile creation: the dialogue seam supplies exact seeds, everything else gets a deterministic fallback.
using System;
using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Social;
using Zombera.World.Population;

namespace Zombera.Economy.Host
{
    public sealed partial class EconomyService
    {
        private static readonly NamePoolSet FallbackNames = new NamePoolSet(
            new[] { "Alex", "Sam" },
            new[] { "Riley", "Jordan" });

        private readonly Dictionary<string, NpcProfile> _profiles =
            new Dictionary<string, NpcProfile>(StringComparer.Ordinal);

        public void SeedNpc(string npcKey, in NpcSeedInputs inputs)
        {
            if (string.IsNullOrEmpty(npcKey)) return;

            if (_ledger != null && _ledger.TryGet(npcKey, out _))
            {
                return;
            }

            NpcProfileGenerator.ComputeWealthAndCash(in inputs, out _, out var cash);
            var profile = NpcProfileGenerator.Generate(in inputs, FallbackNames);
            var seed = WalletSeed32(npcKey, inputs.Seed);
            var trade = OccupationTradeProfile.ForWallet(profile.Occupation, npcKey, seed);
            var startCash = trade.IsTrader ? NpcWallet.TillFor(cash) : Math.Max(0, cash);
            EnsureLedger();
            _ledger.GetOrCreate(
                npcKey,
                startCash,
                trade.IsTrader,
                trade.Template,
                seed,
                CurrentDay,
                Tuning);
            _profiles[npcKey] = profile;
        }

        public bool TryGetWallet(string npcKey, out NpcWallet wallet)
        {
            wallet = null;
            return _ledger != null && _ledger.TryGet(npcKey, out wallet);
        }

        private bool TryEnsureWallet(string npcKey, out NpcWallet wallet)
        {
            wallet = null;
            if (string.IsNullOrEmpty(npcKey)) return false;
            EnsureLedger();
            if (_ledger.TryGet(npcKey, out wallet)) return true;

            var profile = GetOrCreateProfile(npcKey);
            var seed = WalletSeed32(npcKey, 0UL);
            var trade = OccupationTradeProfile.ForWallet(profile.Occupation, npcKey, seed);
            var startCash = trade.IsTrader ? NpcWallet.TillFor(profile.Cash) : Math.Max(0, profile.Cash);
            wallet = _ledger.GetOrCreate(
                npcKey,
                startCash,
                trade.IsTrader,
                trade.Template,
                seed,
                CurrentDay,
                Tuning);
            return true;
        }

        private NpcProfile GetOrCreateProfile(string npcKey)
        {
            if (npcKey != null && _profiles.TryGetValue(npcKey, out var cached)) return cached;

            var inputs = BuildFallbackInputs(npcKey);
            var profile = NpcProfileGenerator.Generate(in inputs, FallbackNames);
            if (npcKey != null) _profiles[npcKey] = profile;
            return profile;
        }

        private NpcSeedInputs BuildFallbackInputs(string npcKey)
        {
            var inputs = new NpcSeedInputs
            {
                Seed = WalletSeed64(npcKey, 0UL),
                BodyId = null,
                HouseKind = NpcHouseKind.Residential,
                Storeys = 1,
                WorkKind = NpcWorkKind.Resident,
                HouseholdSize = 1,
                HomePlace = "somewhere out of town",
                SeedSource = "crowd",
                PersonId = -1,
                NpcKey = npcKey
            };

            if (!NpcKey.TryParse(npcKey, out var key)) return inputs;

            inputs.SeedSource = SourceName(key.Prefix);
            if (key.Prefix != NpcKey.PersonPrefix) return inputs;

            var personId = key.NumericId(-1);
            inputs.PersonId = personId;
            if (personId < 0) return inputs;

            var population = PopulationService.Instance;
            if (population == null || !population.TryGetPerson(personId, out var view)) return inputs;

            inputs.BodyId = view.BodyId;
            inputs.HomePlace = view.CityName;
            return inputs;
        }

        private static string SourceName(char prefix)
        {
            switch (prefix)
            {
                case NpcKey.SurvivorPrefix: return "survivor";
                case NpcKey.AuthoredPrefix: return "authored";
                case NpcKey.CrowdPrefix: return "crowd";
                default: return "population";
            }
        }

        private ulong WalletSeed64(string npcKey, ulong supplied)
        {
            if (supplied != 0UL) return supplied;

            var hash = SocialHash.Fnv1a(SocialHash.Start(), npcKey ?? string.Empty);
            return SocialHash.SplitMix64(hash ^ (ulong)(uint)WorldSeed);
        }

        private int WalletSeed32(string npcKey, ulong supplied)
        {
            var mixed = WalletSeed64(npcKey, supplied);
            var value = unchecked((int)(mixed ^ (mixed >> 32)));
            return value != 0 ? value : 1;
        }

        private void EnsureLedger()
        {
            if (_ledger == null) _ledger = new NpcWalletLedger();
        }
    }
}
