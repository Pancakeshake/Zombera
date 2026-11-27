using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder.Simulation;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.Economy.Host
{
    // Regional posts share the normal inventory transaction and saved wallet ledger.
    public sealed partial class EconomyService
    {
        private WorldStateManager _regionalTradeWorld;

        public TradeSession OpenNearbyRegionalTrade(Unit talker)
        {
            if (!CanStartRegionalTrade(talker))
                return null;
            var world = ResolveRegionalTradeWorld();
            if (world == null || !world.HasState)
                return null;

            var actor = talker.transform.position;
            var position = new Vector2(actor.x, actor.z);
            PoiState nearest = null;
            var nearestDistance = float.PositiveInfinity;
            foreach (var post in world.CopyDiscoveredRegionalSites())
            {
                if (!RegionalTradeMarket.CanTrade(post, position))
                    continue;
                var distance = (post.positionXZ - position).sqrMagnitude;
                if (distance > nearestDistance || distance == nearestDistance &&
                    nearest != null && post.id.CompareTo(nearest.id) >= 0)
                    continue;
                nearest = post;
                nearestDistance = distance;
            }
            return nearest == null ? null : OpenRegionalTrade(talker, nearest.id);
        }

        public TradeSession OpenRegionalTrade(Unit talker, WorldEntityId postId)
        {
            LastRefusal = TradeRefusal.None;
            if (!TryReadTradingPost(talker, postId, out var post))
            {
                LastRefusal = TradeRefusal.NoNpc;
                return null;
            }
            if (!_bootstrapped)
                EnsureBootstrapped();
            if (!TryResolveStore(talker, out var playerStore))
            {
                LastRefusal = TradeRefusal.InvalidOffer;
                return null;
            }

            EnsureLedger();
            var collapse = CollapseAt(talker.transform.position);
            var wallet = RegionalTradeMarket.GetOrCreateWallet(_ledger, post, WorldSeed, CurrentDay, Tuning);
            wallet.AdvanceDay(CurrentDay, collapse);
            var context = RegionalTradeMarket.CreateTraderContext(wallet, Tuning, collapse);
            var currentOwner = post.regionalOwner;
            var session = new TradeSession(this, TradeSessionMode.Trade, talker, wallet, context,
                BuildPlayerSkills(talker), collapse, CurrentDay, playerStore, validateTrade: () =>
                    TryReadTradingPost(talker, postId, out var current) && current.regionalOwner == currentOwner);
            InstallSession(session);
            return session;
        }

        private bool TryReadTradingPost(Unit talker, WorldEntityId id, out PoiState post)
        {
            post = null;
            if (!CanStartRegionalTrade(talker))
                return false;

            var world = ResolveRegionalTradeWorld();
            if (world == null || !world.TryCopyRegionalPost(id, out post))
                return false;
            var position = talker.transform.position;
            return RegionalTradeMarket.CanTrade(post, new Vector2(position.x, position.z));
        }

        private static bool CanStartRegionalTrade(Unit talker) =>
            talker != null && !IsDead(talker) && !IsDowned(talker) &&
            GameManager.Instance != null && GameManager.Instance.CurrentState == GameState.Playing;

        private WorldStateManager ResolveRegionalTradeWorld()
        {
            if (_regionalTradeWorld == null)
                _regionalTradeWorld = FindFirstObjectByType<WorldStateManager>();
            return _regionalTradeWorld;
        }
    }
}
