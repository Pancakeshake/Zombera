// S1 begging: Dialogue's real check + consequence, 30 asks/day, amount based on the wallet's REMAINING cash.
using System;
using Zombera.Economy;
using Zombera.Inventory;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public static class BegStrategy
    {
        public const int AsksPerDay = 30;
        public const int GateDays = 7;

        public static StrategyRunResult Run(
            int seed,
            int skill,
            CollapseCurve curve,
            PriceModel prices,
            SocialOptionDefinition beg)
        {
            return Run(seed, skill, curve, prices, beg, EconomyTuning.Default);
        }

        public static StrategyRunResult Run(
            int seed,
            int skill,
            CollapseCurve curve,
            PriceModel prices,
            SocialOptionDefinition beg,
            EconomyTuning tuning)
        {
            World world = WorldFactory.NewWorld(false, tuning);
            world.CityA.Curve = curve;
            world.CityB.Curve = curve;
            var random = new XorShiftSocialRandom(SocialHash.Seed((ulong)seed, skill));
            var transaction = new TradeTransaction();
            var result = new StrategyRunResult
            {
                Strategy = "S1",
                Skill = skill,
                Curve = Outbreak.Name(curve),
                Seed = seed
            };

            double first7 = 0.0;
            double totalDollars = 0.0;
            for (int day = 1; day <= Outbreak.Days; day++)
            {
                world.Audit.BeginDay();
                world.Restock(day);
                world.Audit.AfterRestock();

                int dayDollars = AskDay(world, beg, skill, day, curve, random, result);
                totalDollars += dayDollars;
                result.DailyDollars.Add(dayDollars);
                if (day <= GateDays)
                {
                    first7 += dayDollars;
                }

                world.Audit.EndDay(day);
            }

            result.TotalDollars = totalDollars;
            result.DollarsPerDay = totalDollars / Outbreak.Days;
            result.First7DollarsPerDay = first7 / GateDays;
            result.NetWorthEnd = PlayerEconomy.NetWorth(world.Player, prices, world.CityA.CollapseAt(Outbreak.Days));
            result.CashEnd = PlayerEconomy.Cash(world.Player);
            result.GoodsVuEnd = result.NetWorthEnd - result.CashEnd * CashWorth.W(world.CityA.CollapseAt(Outbreak.Days));
            result.VuPerDay = result.NetWorthEnd / Outbreak.Days;
            FillAudit(world, result);
            return result;
        }

        /// <summary>
        /// Lab-only control: the beg amount uses the wallet's START cash every ask (no depletion at all);
        /// the transfer is not applied, so the NPC's social state follows the exact same rolls.
        /// </summary>
        public static StrategyRunResult RunStatic(
            int seed,
            int skill,
            CollapseCurve curve,
            PriceModel prices,
            SocialOptionDefinition beg)
        {
            World world = WorldFactory.NewWorld(false);
            world.CityA.Curve = curve;
            world.CityB.Curve = curve;
            var random = new XorShiftSocialRandom(SocialHash.Seed((ulong)seed, skill));
            var result = new StrategyRunResult
            {
                Strategy = "S1-static",
                Skill = skill,
                Curve = Outbreak.Name(curve),
                Seed = seed
            };

            double first7 = 0.0;
            double totalDollars = 0.0;
            for (int day = 1; day <= Outbreak.Days; day++)
            {
                world.Audit.BeginDay();
                world.Restock(day);
                world.Audit.AfterRestock();

                int dayDollars = AskDayStatic(world, beg, skill, day, curve, random, result);
                totalDollars += dayDollars;
                result.DailyDollars.Add(dayDollars);
                if (day <= GateDays)
                {
                    first7 += dayDollars;
                }

                world.Audit.EndDay(day);
            }

            result.TotalDollars = totalDollars;
            result.DollarsPerDay = totalDollars / Outbreak.Days;
            result.First7DollarsPerDay = first7 / GateDays;
            result.CashEnd = totalDollars;
            result.NetWorthEnd = totalDollars * CashWorth.W(world.CityA.CollapseAt(Outbreak.Days));
            result.VuPerDay = result.NetWorthEnd / Outbreak.Days;
            FillAudit(world, result);
            return result;
        }

        private static int AskDayStatic(
            World world,
            SocialOptionDefinition beg,
            int skill,
            int day,
            CollapseCurve curve,
            ISocialRandom random,
            StrategyRunResult result)
        {
            int asked = 0;
            int dayDollars = 0;
            City city = world.CityA;
            for (int i = 0; i < city.Agents.Count && asked < AsksPerDay; i++)
            {
                NpcAgent agent = city.Agents[i];
                NpcProfile profile = agent.Roster.Person.Profile;
                SocialCheckContext context = CreateContext(profile, agent.State, day, curve)
                    .WithTalkerSkills(1, skill, skill, 1);
                context.Day = day;
                if (SocialOptionAvailability.Check(context, profile, agent.State, beg) != SocialLockReason.None)
                {
                    continue;
                }

                SocialCheckResult check = SocialCheckModel.Resolve(context, beg, random);
                int savedCash = profile.Cash;
                profile.Cash = agent.Wallet.StartCash;
                SocialConsequenceResult applied =
                    SocialConsequenceApplier.Apply(beg, check, profile, agent.State, context);
                profile.Cash = savedCash;

                Count(result, check);
                if (applied.Effect == SocialEffect.GiveCash && applied.BegAmount > 0)
                {
                    dayDollars += applied.BegAmount;
                }

                asked++;
            }

            result.Asks += asked;
            return dayDollars;
        }

        private static int AskDay(
            World world,
            SocialOptionDefinition beg,
            int skill,
            int day,
            CollapseCurve curve,
            ISocialRandom random,
            StrategyRunResult result)
        {
            int asked = 0;
            int dayDollars = 0;
            City city = world.CityA;
            for (int i = 0; i < city.Agents.Count && asked < AsksPerDay; i++)
            {
                NpcAgent agent = city.Agents[i];
                NpcProfile profile = agent.Roster.Person.Profile;
                SocialCheckContext context = CreateContext(profile, agent.State, day, curve)
                    .WithTalkerSkills(1, skill, skill, 1);
                context.Day = day;
                if (SocialOptionAvailability.Check(context, profile, agent.State, beg) != SocialLockReason.None)
                {
                    continue;
                }

                SocialCheckResult check = SocialCheckModel.Resolve(context, beg, random);
                int savedCash = profile.Cash;
                profile.Cash = agent.Wallet.Cash;
                SocialConsequenceResult applied =
                    SocialConsequenceApplier.Apply(beg, check, profile, agent.State, context);
                profile.Cash = savedCash;

                Count(result, check);
                if (applied.Effect == SocialEffect.GiveCash && applied.BegAmount > 0)
                {
                    dayDollars += Pay(world, agent, applied.BegAmount);
                }

                asked++;
            }

            result.Asks += asked;
            return dayDollars;
        }

        /// <summary>
        /// Builds the check context the way the game does: idle decay runs on the REAL calendar day,
        /// while hunger is driven by the outbreak clock. On curve "none" there is no outbreak, so
        /// daysSinceOutbreak stays 0 for the whole run (E1d: the lab used to pass the calendar day,
        /// which turned on the hunger-at-70 penalty and produced the apparent beg decline).
        /// </summary>
        public static SocialCheckContext CreateContext(
            NpcProfile profile, NpcSocialState state, int day, CollapseCurve curve)
        {
            state.ApplyIdleDecay(day);
            return SocialCheckContext.Create(profile, state, DaysSinceOutbreak(curve, day));
        }

        /// <summary>First day of the outbreak for the curve; int.MaxValue means "never" (curve none).</summary>
        public static int OutbreakStartDay(CollapseCurve curve)
        {
            switch (curve)
            {
                case CollapseCurve.Slow:
                    return 5;
                case CollapseCurve.Fast:
                    return 2;
                default:
                    return int.MaxValue;
            }
        }

        public static int DaysSinceOutbreak(CollapseCurve curve, int day)
        {
            int start = OutbreakStartDay(curve);
            if (start == int.MaxValue)
            {
                return 0;
            }

            int days = day - start;
            return days < 0 ? 0 : days;
        }

        internal static int Pay(World world, NpcAgent agent, int amount)
        {
            int paid = Math.Min(amount, agent.Wallet.Cash);
            if (paid <= 0)
            {
                return 0;
            }

            var tx = new ItemTransaction();
            tx.Add(agent.Wallet, world.Player, PlayerEconomy.CashKey, paid, 0);
            ItemTransactionResult applied = world.Audit.Apply(tx, agent.Wallet, world.Player);
            return applied == ItemTransactionResult.Ok ? paid : 0;
        }

        private static void Count(StrategyRunResult result, in SocialCheckResult check)
        {
            if (check.Success)
            {
                result.Successes++;
            }

            if (check.Outcome == SocialOutcome.CritFail)
            {
                result.CritFails++;
            }
        }

        public static void FillAudit(World world, StrategyRunResult result)
        {
            result.OkApplications = world.Audit.OkApplications;
            result.FailedApplications = world.Audit.FailedApplications;
            result.RestockRegen = world.Audit.RestockRegen;
            result.ConservationViolations = world.Audit.ConservationViolations;
            result.NegativeViolations = world.Audit.NegativeViolations;
            result.RollbackViolations = world.Audit.RollbackViolations;
            result.RestockFormulaViolations = world.Audit.RestockFormulaViolations;
            result.FirstViolation = world.Audit.FirstViolation;
        }
    }
}
