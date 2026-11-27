using UnityEngine;
using Zombera.Economy;
using Zombera.Social;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.World.CityPipeline.WorldBuilder.Simulation
{
    /// <summary>Trade eligibility and wallet identity for a saved regional trading post.</summary>
    public static class RegionalTradeMarket
    {
        public const float InteractionRadius = 28f;

        public static bool CanTrade(PoiState post, Vector2 position) =>
            post != null && post.archetypeId == nameof(RegionalSiteKind.TradingPost) && post.discovered &&
            post.regionalAccessRoadId != 0 && post.regionalStock > 0 && !post.depleted &&
            !string.IsNullOrEmpty(post.regionalOwner) && RegionalWorldSimulation.CanUseAccess(post) &&
            (post.positionXZ - position).sqrMagnitude <= InteractionRadius * InteractionRadius;

        public static NpcWallet GetOrCreateWallet(NpcWalletLedger ledger, PoiState post, int worldSeed,
            int day, EconomyTuning tuning)
        {
            var key = NpcKey.Authored("regional-post-" + post.id.value).Format();
            var hash = new StableHash64(unchecked((uint)worldSeed));
            hash.Append(key);
            var mixed = hash.Finalize();
            var seed = unchecked((int)(mixed ^ mixed >> 32));
            return ledger.GetOrCreate(key, NpcWallet.TillFor(60), true, StockTemplate.Grocer, seed, day, tuning);
        }

        public static TraderContext CreateTraderContext(NpcWallet wallet, EconomyTuning tuning, double collapse01) =>
            new(true, tuning.TraderBaseSpread, false, 1.0, 0.0, 0.0, collapse01, wallet.OwnerKey);
    }
}
