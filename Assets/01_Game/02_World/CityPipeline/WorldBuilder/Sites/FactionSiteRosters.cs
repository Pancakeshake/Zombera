// Scope: the §4 fixed roster per faction site kind (tier, rank, role, home anchor). Site templates own anchor poses.
using System.Collections.Generic;
using Zombera.Factions;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static class FactionSiteRosters
    {
        public static FactionSlot[] Build(FactionSiteKind kind)
        {
            var slots = new List<FactionSlot>(40);
            switch (kind)
            {
                case FactionSiteKind.Stronghold:
                    Ranked(slots, FactionTierIds.BanditWarband, FactionRank.Leader, "warlord", "leader.seat");
                    Ranked(slots, FactionTierIds.BanditWarband, FactionRank.Lieutenant, "lieutenant", "lieutenant.gate", "lieutenant.door.0", "lieutenant.door.1");
                    Members(slots, FactionTierIds.BanditWarband, "member", 20);
                    break;
                case FactionSiteKind.AmateurGang: Camp(slots, FactionTierIds.BanditAmateur, "head", 5); break;
                case FactionSiteKind.ThugGang: Camp(slots, FactionTierIds.BanditThug, "boss", 7); break;
                case FactionSiteKind.RaiderCrew: Camp(slots, FactionTierIds.BanditRaider, "captain", 9); break;
                case FactionSiteKind.Town:
                    Ranked(slots, FactionTierIds.IronhavenGuard, FactionRank.Leader, "leader", "leader.seat");
                    Ranked(slots, FactionTierIds.IronhavenGuard, FactionRank.Lieutenant, "captain", "lieutenant.gate", "lieutenant.market", "lieutenant.caravan");
                    Ironhaven(slots, guards: 12, traders: 8, workers: 16);
                    break;
                case FactionSiteKind.TradingPost:
                    Ranked(slots, FactionTierIds.IronhavenGuard, FactionRank.Lieutenant, "captain", "lieutenant");
                    Ironhaven(slots, guards: 3, traders: 2, workers: 2);
                    break;
                case FactionSiteKind.ArmyHq:
                    Ranked(slots, FactionTierIds.GovernmentArmy, FactionRank.Leader, "general", "leader.seat");
                    Ranked(slots, FactionTierIds.GovernmentArmy, FactionRank.Vice, "colonel", "vice.0");
                    Ranked(slots, FactionTierIds.GovernmentArmy, FactionRank.Lieutenant, "lieutenant", "lieutenant.gate", "lieutenant.motorpool", "lieutenant.tower");
                    Members(slots, FactionTierIds.GovernmentArmy, "soldier", 25);
                    break;
                case FactionSiteKind.ArmyBase:
                    Ranked(slots, FactionTierIds.GovernmentArmy, FactionRank.Vice, "colonel", "vice.0");
                    Ranked(slots, FactionTierIds.GovernmentArmy, FactionRank.Lieutenant, "lieutenant", "lieutenant.gate", "lieutenant.tower");
                    Members(slots, FactionTierIds.GovernmentArmy, "soldier", 15);
                    break;
                default:
                    Ranked(slots, FactionTierIds.GovernmentSpecOps, FactionRank.Vice, "commander", "vice.0");
                    Ranked(slots, FactionTierIds.GovernmentSpecOps, FactionRank.Lieutenant, "team-leader", "lieutenant.0", "lieutenant.1");
                    Members(slots, FactionTierIds.GovernmentSpecOps, "operator", 8);
                    break;
            }
            return slots.ToArray();
        }

        /// <summary>Reserve = one full turnover of the site's rank and file (§4).</summary>
        public static int ReserveOf(IReadOnlyList<FactionSlot> slots)
        {
            int count = 0;
            foreach (FactionSlot slot in slots)
                if (slot.BaseRank == FactionRank.RankAndFile) count++;
            return count;
        }

        static void Camp(List<FactionSlot> slots, string tier, string headRole, int members)
        {
            Ranked(slots, tier, FactionRank.Lieutenant, headRole, "lieutenant");
            Members(slots, tier, "member", members);
        }

        static void Ironhaven(List<FactionSlot> slots, int guards, int traders, int workers)
        {
            Members(slots, FactionTierIds.IronhavenGuard, "guard", guards);
            Members(slots, FactionTierIds.IronhavenResident, "trader", traders, "Trader");
            Members(slots, FactionTierIds.IronhavenResident, "worker", workers);
        }

        static void Ranked(List<FactionSlot> slots, string tier, FactionRank rank, string role, params string[] anchors)
        {
            foreach (string anchor in anchors) Add(slots, tier, rank, role, "", anchor);
        }

        static void Members(List<FactionSlot> slots, string tier, string role, int count, string background = "")
        {
            for (int i = 0; i < count; i++) Add(slots, tier, FactionRank.RankAndFile, role, background, "bed." + ReserveOf(slots));
        }

        static void Add(List<FactionSlot> slots, string tier, FactionRank rank, string role, string background, string anchor)
        {
            slots.Add(new FactionSlot { SlotIndex = slots.Count, BaseTierId = tier, BaseRank = rank, Role = role, Background = background, AnchorId = anchor });
        }
    }
}
