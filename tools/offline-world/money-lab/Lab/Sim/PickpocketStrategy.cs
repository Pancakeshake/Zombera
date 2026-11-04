// S3 pickpocket: 10 attempts/day on random city-A civilians, then fence every stolen stack to a trader.
using System;
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.Inventory;
using Zombera.Perception;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public static class PickpocketStrategy
    {
        public const int AttemptsPerDay = 10;
        public const float Light01 = 0.5f;

        public static StrategyRunResult Run(
            int seed,
            int skill,
            CollapseCurve curve,
            PriceModel prices,
            PerceptionTuning tuning)
        {
            World world = WorldFactory.NewWorld(false);
            world.CityA.Curve = curve;
            world.CityB.Curve = curve;
            var random = new XorShiftSocialRandom(SocialHash.Seed((ulong)seed, 3000 + skill));
            var transaction = new TradeTransaction();
            var result = new StrategyRunResult
            {
                Strategy = "S3",
                Skill = skill,
                Curve = Outbreak.Name(curve),
                Seed = seed
            };

            var skills = PlayerTradeSkills.Level(skill);
            List<NpcAgent> civilians = world.Civilians(world.CityA);
            double totalDollars = 0.0;
            for (int day = 1; day <= Outbreak.Days; day++)
            {
                world.Audit.BeginDay();
                world.Restock(day);
                world.Audit.AfterRestock();

                for (int attempt = 0; attempt < AttemptsPerDay; attempt++)
                {
                    NpcAgent victim = Pick(civilians, random);
                    if (TryPick(world, victim, skill, seed, day, attempt, tuning))
                    {
                        result.Successes++;
                    }

                    result.Asks++;
                }

                int before = PlayerEconomy.Cash(world.Player);
                Fence(world, transaction, skills, prices, day);
                totalDollars += PlayerEconomy.Cash(world.Player) - before;

                world.Audit.EndDay(day);
            }

            result.TotalDollars = totalDollars;
            result.DollarsPerDay = totalDollars / Outbreak.Days;
            result.NetWorthEnd = PlayerEconomy.NetWorth(world.Player, prices, world.CityA.CollapseAt(Outbreak.Days));
            result.VuPerDay = result.NetWorthEnd / Outbreak.Days;
            BegStrategy.FillAudit(world, result);
            return result;
        }

        private static bool TryPick(
            World world,
            NpcAgent victim,
            int skill,
            int seed,
            int day,
            int attempt,
            PerceptionTuning tuning)
        {
            uint rngSeed = unchecked((uint)(seed * 73856093 + day * 19349663 + attempt * 83492791 + 17));
            var rng = new XorShiftPerceptionRandom(rngSeed);
            var context = new TheftContext
            {
                Kind = TheftKind.Pickpocket,
                ThievingLevel = skill,
                Light01 = Light01,
                VictimPerceptionLevel = victim.Roster.Perception,
                VictimAwareness = AwarenessState.Unaware,
                ThiefBehindVictim = true,
                ThiefCrouched = false,
                BystandersNearVictim = 0,
                BestWitnessVisibility01 = 0f,
                PlayerOwnedHouse = false
            };

            TheftOutcome outcome = ThieveryModel.Resolve(in context, rng, tuning);
            if (!outcome.Success)
            {
                return false;
            }

            string before = CashAudit.Snapshot(victim.Wallet) + "|" + CashAudit.Snapshot(world.Player);
            uint pocketSeed = ThieveryModel.PocketSeed(victim.Roster.PersonId, seed);
            int moved = PocketTake.TakePocket(
                victim.Wallet,
                world.Player,
                victim.Roster.OwnerKey,
                skill,
                pocketSeed,
                EconomyTuning.Default);
            world.Audit.NoteExternalMove(moved > 0, before, victim.Wallet, world.Player);
            return moved > 0;
        }

        private static void Fence(
            World world,
            TradeTransaction transaction,
            PlayerTradeSkills skills,
            PriceModel prices,
            int day)
        {
            double collapse = world.CityA.CollapseAt(day);
            List<NpcAgent> traders = world.Traders(world.CityA);
            List<ItemInstance> stolen = PlayerEconomy.Holdings(world.Player);
            for (int i = 0; i < stolen.Count; i++)
            {
                ItemInstance item = stolen[i];
                if (item.StolenFromOwnerKey == 0)
                {
                    continue;
                }

                int remaining = item.Quantity;
                while (remaining > 0)
                {
                    bool sold = false;
                    for (int t = 0; t < traders.Count && !sold; t++)
                    {
                        NpcAgent trader = traders[t];
                        if (trader.Roster.OwnerKey == item.StolenFromOwnerKey)
                        {
                            continue;
                        }

                        sold = PlayerEconomy.SellUnit(
                            world, transaction, trader, item.DefId, (byte)item.Quality, item.StolenFromOwnerKey,
                            collapse, skills, prices, day);
                    }

                    if (!sold)
                    {
                        break;
                    }

                    remaining--;
                }
            }
        }

        private static NpcAgent Pick(List<NpcAgent> people, ISocialRandom random)
        {
            int index = (int)(random.NextFloat01() * people.Count);
            if (index < 0)
            {
                index = 0;
            }

            return index >= people.Count ? people[people.Count - 1] : people[index];
        }
    }
}
