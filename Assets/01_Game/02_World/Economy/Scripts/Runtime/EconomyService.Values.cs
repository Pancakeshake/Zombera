// Item values, world/day lookups and the trader/player context the price model needs.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Core.Population;
using Zombera.Inventory;
using Zombera.Social;
using Zombera.World.Population;

namespace Zombera.Economy.Host
{
    public sealed partial class EconomyService
    {
        private static readonly EconomyTuning Settings = EconomyTuning.Default;

        public static EconomyTuning Tuning => Settings;

        private ItemValueTable _itemValues;

        private ItemValueTable ValuesOrBuild()
        {
            if (_itemValues == null) _itemValues = BuildItemValues();
            return _itemValues;
        }

        /// <summary>Builds the price table from Inventory's runtime catalog on first use; cash is always 1 vu.</summary>
        private ItemValueTable BuildItemValues()
        {
            var values = new List<ItemValue>(64);
            var catalog = InventoryRuntime.Catalog;
            if (catalog == null || catalog.Count == 0)
            {
                WarnNoCatalogOnce();
            }
            else
            {
                foreach (var definition in catalog.All)
                {
                    AddCatalogDefinition(values, definition);
                }
            }

            if (!Contains(values, EconomyIds.CurrencyCash))
            {
                values.Add(new ItemValue(
                    EconomyIds.CurrencyCash,
                    ItemCategory.Currency,
                    1.0,
                    false,
                    "Cash",
                    0.0,
                    1000000,
                    "forced"));
            }

            return ItemValueTable.FromValues(values);
        }

        private static void AddCatalogDefinition(List<ItemValue> values, ItemDef definition)
        {
            if (definition == null || string.IsNullOrEmpty(definition.Id)) return;
            if (Contains(values, definition.Id)) return;

            var isCash = string.Equals(definition.Id, EconomyIds.CurrencyCash, StringComparison.Ordinal);
            var value = isCash ? 1.0 : Math.Max(0, definition.EconomyValue);
            values.Add(new ItemValue(
                definition.Id,
                isCash ? ItemCategory.Currency : definition.Category,
                value,
                false,
                definition.DisplayName,
                definition.WeightKg,
                definition.MaxStack,
                "catalog"));
        }

        private static bool Contains(List<ItemValue> values, string defId)
        {
            for (var i = 0; i < values.Count; i++)
            {
                if (string.Equals(values[i].DefId, defId, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        public int WorldSeed
        {
            get
            {
                var population = PopulationService.Instance;
                if (population != null && population.Seed != 0) return population.Seed;
                if (WorldSeedFallback.RegisteredSeed != 0) return WorldSeedFallback.RegisteredSeed;
                return 12345;
            }
        }

        public double CollapseAt(Vector3 position)
        {
            var population = PopulationService.Instance;
            if (population == null) return 0.0;

            if (!population.TryGetCityOrdinalAt(new Vector2(position.x, position.z), out var ordinal)) return 0.0;
            return population.TryGetCityOutbreak(ordinal, out var view) ? view.Collapse01 : 0.0;
        }

        private TraderContext BuildTraderContext(NpcWallet wallet, double collapse01)
        {
            var profile = GetOrCreateProfile(wallet.Key);
            var trade = OccupationTradeProfile.ForWallet(profile.Occupation, wallet.Key, wallet.Seed);
            var negotiation = NpcNegotiation(wallet.Key);
            var attitude = ReadTrustMood(wallet.Key);
            return new TraderContext(
                wallet.IsTrader,
                trade.BaseSpread,
                profile.HasTrait("greedy"),
                negotiation,
                attitude.Trust,
                attitude.Mood,
                collapse01,
                wallet.OwnerKey);
        }

        /// <summary>
        ///     Single read point for the NPC's trust and mood. NPC Dialogue's <c>Zombera.Social.NpcSocialState</c>
        ///     (Trust/Mood) is the future source; until it is live this reads the profile's BaseStats.
        /// </summary>
        private (double Trust, double Mood) ReadTrustMood(string npcKey)
        {
            var profile = GetOrCreateProfile(npcKey);
            return (profile.BaseStats.Trust, profile.BaseStats.Mood);
        }

        private double NpcNegotiation(string npcKey)
        {
            if (NpcKey.TryParse(npcKey, out var key) && key.Prefix == NpcKey.PersonPrefix)
            {
                var personId = key.NumericId(-1);
                if (personId >= 0)
                {
                    var level = PersonSkills.Roll(personId, WorldSeed)[PersonStatKeys.Negotiation];
                    return level > 0 ? level : 1.0;
                }
            }

            return 1.0;
        }

        private PlayerTradeSkills BuildPlayerSkills(Unit talker)
        {
            var negotiation = 1;
            if (talker != null && talker.Stats != null)
            {
                negotiation = talker.Stats.GetStatValue(UnitStatKey.Negotiation);
            }

            // TODO-free constant: Charm is not in UnitStatKey yet; use the documented fallback level.
            return new PlayerTradeSkills(negotiation, CharmFallbackLevel);
        }

        private static bool IsDead(Unit unit)
        {
            return unit != null && unit.Health != null && unit.Health.IsDead;
        }
    }
}
