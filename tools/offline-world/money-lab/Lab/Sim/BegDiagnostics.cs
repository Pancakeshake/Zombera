// E1d: why does S1 begging decline on curve none? Lab-only controls + per-day ask-time instrumentation.
// Writes artifacts/money/e1d/report.md and s1-per-day.csv. It never changes the Economy core or Dialogue.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public enum BegVariant
    {
        /// <summary>Pre-fix lab: Create(profile, state, calendarDay), so the calendar doubles as the outbreak clock.</summary>
        Current = 0,

        /// <summary>C1: LastContactDay = -1 before every Create, so no idle decay is applied.</summary>
        NoDecay = 1,

        /// <summary>C2: Create(..., 0) every day, so the outbreak clock never advances (decay is off as a side effect).</summary>
        NoOutbreakClock = 2,

        /// <summary>C2b: ApplyIdleDecay(realDay) first, then Create(..., 0) — decay on, outbreak clock off.</summary>
        NoOutbreakDecayOn = 3,

        /// <summary>C3: the existing S1-static control — amount from the wallet START cash, no transfer.</summary>
        StaticCash = 4,

        /// <summary>The fix: decay on the real day, daysSinceOutbreak = max(0, day - curve start day).</summary>
        Fixed = 5
    }

    public sealed class BegDayStat
    {
        public int Day;
        public int DaysSinceOutbreak;
        public double Asks;
        public double Successes;
        public double Failures;
        public double PaidAsks;
        public double Dollars;
        public double AnnoyanceSum;
        public double AngryAsks;
        public double HungerSum;
        public double HungryAsks;
        public double ChanceSum;
        public double CooldownSkips;
        public double RefusedUntilSkips;
        public double OtherSkips;

        public void Add(BegDayStat other)
        {
            DaysSinceOutbreak = other.DaysSinceOutbreak;
            Asks += other.Asks;
            Successes += other.Successes;
            Failures += other.Failures;
            PaidAsks += other.PaidAsks;
            Dollars += other.Dollars;
            AnnoyanceSum += other.AnnoyanceSum;
            AngryAsks += other.AngryAsks;
            HungerSum += other.HungerSum;
            HungryAsks += other.HungryAsks;
            ChanceSum += other.ChanceSum;
            CooldownSkips += other.CooldownSkips;
            RefusedUntilSkips += other.RefusedUntilSkips;
            OtherSkips += other.OtherSkips;
        }

        public void Divide(int count)
        {
            if (count <= 0)
            {
                return;
            }

            double divisor = count;
            Asks /= divisor;
            Successes /= divisor;
            Failures /= divisor;
            PaidAsks /= divisor;
            Dollars /= divisor;
            AnnoyanceSum /= divisor;
            AngryAsks /= divisor;
            HungerSum /= divisor;
            HungryAsks /= divisor;
            ChanceSum /= divisor;
            CooldownSkips /= divisor;
            RefusedUntilSkips /= divisor;
            OtherSkips /= divisor;
        }
    }

    public sealed class BegVariantResult
    {
        public BegVariant Variant;
        public int Skill;
        public List<BegDayStat> Days = new List<BegDayStat>();
        public double First7;
        public double Mean30;
        public double Decline;
        public double MeanHungerFirst7;
        public double MeanHungerLast7;
        public double HungryShareFirst7;
        public double HungryShareLast7;
        public double MeanChanceFirst7;
        public double MeanChanceLast7;
        public double MeanAnnoyance;
        public double AngryShare;
        public double PaidAsksPerDay;
        public double MeanAmount;
        public double CooldownSkipsPerDay;
        public double RefusedSkipsPerDay;
        public double OtherSkipsPerDay;
        public double CheckFailRate;
    }

    public static partial class BegDiagnostics
    {
        public const int Seeds = 3;

        private static readonly BegVariant[] Variants =
        {
            BegVariant.Current,
            BegVariant.NoDecay,
            BegVariant.NoOutbreakClock,
            BegVariant.NoOutbreakDecayOn,
            BegVariant.StaticCash,
            BegVariant.Fixed
        };

        public static void RunAndWrite(string outDir, SocialOptionDefinition beg, SimulationResult sim)
        {
            Directory.CreateDirectory(outDir);
            var results = new List<BegVariantResult>();
            for (int v = 0; v < Variants.Length; v++)
            {
                for (int s = 0; s < Simulator.Skills.Length; s++)
                {
                    results.Add(RunVariant(Variants[v], Simulator.Skills[s], beg));
                }
            }

            WriteCsv(Path.Combine(outDir, "s1-per-day.csv"), results);
            File.WriteAllText(Path.Combine(outDir, "report.md"), BuildReport(results, sim));
        }

        private static BegVariantResult RunVariant(BegVariant variant, int skill, SocialOptionDefinition beg)
        {
            var perSeed = new List<List<BegDayStat>>(Seeds);
            for (int seed = 1; seed <= Seeds; seed++)
            {
                perSeed.Add(RunSeed(seed, skill, variant, beg));
            }

            var row = new BegVariantResult { Variant = variant, Skill = skill };
            for (int day = 0; day < Outbreak.Days; day++)
            {
                var mean = new BegDayStat { Day = day + 1 };
                for (int seed = 0; seed < perSeed.Count; seed++)
                {
                    mean.Add(perSeed[seed][day]);
                }

                mean.Divide(perSeed.Count);
                row.Days.Add(mean);
            }

            Describe(row);
            return row;
        }

        private static List<BegDayStat> RunSeed(
            int seed, int skill, BegVariant variant, SocialOptionDefinition beg)
        {
            World world = WorldFactory.NewWorld(false);
            world.CityA.Curve = CollapseCurve.None;
            world.CityB.Curve = CollapseCurve.None;
            var random = new XorShiftSocialRandom(SocialHash.Seed((ulong)seed, skill));
            var days = new List<BegDayStat>(Outbreak.Days);
            for (int day = 1; day <= Outbreak.Days; day++)
            {
                world.Audit.BeginDay();
                world.Restock(day);
                world.Audit.AfterRestock();
                days.Add(AskDay(world, beg, skill, day, variant, random));
                world.Audit.EndDay(day);
            }

            return days;
        }

        private static BegDayStat AskDay(
            World world,
            SocialOptionDefinition beg,
            int skill,
            int day,
            BegVariant variant,
            ISocialRandom random)
        {
            var stat = new BegDayStat { Day = day };
            int asked = 0;
            City city = world.CityA;
            bool staticCash = variant == BegVariant.StaticCash;
            for (int i = 0; i < city.Agents.Count && asked < BegStrategy.AsksPerDay; i++)
            {
                NpcAgent agent = city.Agents[i];
                NpcProfile profile = agent.Roster.Person.Profile;
                SocialCheckContext context = BuildContext(agent, profile, day, variant)
                    .WithTalkerSkills(1, skill, skill, 1);
                context.Day = day;
                stat.DaysSinceOutbreak = context.DaysSinceOutbreak;

                SocialLockReason lockReason = SocialOptionAvailability.Check(context, profile, agent.State, beg);
                if (lockReason != SocialLockReason.None)
                {
                    CountSkip(stat, agent.State, day, lockReason);
                    continue;
                }

                stat.Asks++;
                stat.AnnoyanceSum += agent.State.Annoyance;
                if (agent.State.Annoyance >= SocialTuning.AnnoyanceAngryThreshold)
                {
                    stat.AngryAsks++;
                }

                stat.HungerSum += context.Hunger;
                if (context.Hunger >= SocialTuning.HungerAtLeast70)
                {
                    stat.HungryAsks++;
                }

                SocialCheckResult check = SocialCheckModel.Resolve(context, beg, random);
                stat.ChanceSum += check.Chance;
                int savedCash = profile.Cash;
                profile.Cash = staticCash ? agent.Wallet.StartCash : agent.Wallet.Cash;
                SocialConsequenceResult applied =
                    SocialConsequenceApplier.Apply(beg, check, profile, agent.State, context);
                profile.Cash = savedCash;

                if (check.Success)
                {
                    stat.Successes++;
                }
                else
                {
                    stat.Failures++;
                }

                if (applied.Effect == SocialEffect.GiveCash && applied.BegAmount > 0)
                {
                    stat.PaidAsks++;
                    stat.Dollars += staticCash ? applied.BegAmount : BegStrategy.Pay(world, agent, applied.BegAmount);
                }

                asked++;
            }

            return stat;
        }

        private static SocialCheckContext BuildContext(
            NpcAgent agent, NpcProfile profile, int day, BegVariant variant)
        {
            switch (variant)
            {
                case BegVariant.NoDecay:
                    // C1: a never-contacted state never decays; Create then stamps the calendar day.
                    agent.State.LastContactDay = -1;
                    return SocialCheckContext.Create(profile, agent.State, day);
                case BegVariant.NoOutbreakClock:
                    // C2: the outbreak day and the decay day are the same parameter, so this also stops decay.
                    return SocialCheckContext.Create(profile, agent.State, 0);
                case BegVariant.NoOutbreakDecayOn:
                    // C2b: decay explicitly on the real day, then hand Create a frozen outbreak clock.
                    agent.State.ApplyIdleDecay(day);
                    return SocialCheckContext.Create(profile, agent.State, 0);
                case BegVariant.Fixed:
                    return BegStrategy.CreateContext(profile, agent.State, day, CollapseCurve.None);
                default:
                    return SocialCheckContext.Create(profile, agent.State, day);
            }
        }

        private static void CountSkip(BegDayStat stat, NpcSocialState state, int day, SocialLockReason reason)
        {
            if (reason == SocialLockReason.AskedToday)
            {
                stat.CooldownSkips++;
                return;
            }

            if (state != null && state.RefusedRecruitUntilDay >= day)
            {
                stat.RefusedUntilSkips++;
                return;
            }

            stat.OtherSkips++;
        }

        private static void Describe(BegVariantResult row)
        {
            row.First7 = MeanDollars(row.Days, 7);
            row.Mean30 = MeanDollars(row.Days, Outbreak.Days);
            row.Decline = row.First7 > 0.000001 ? 1.0 - row.Mean30 / row.First7 : 0.0;
            row.MeanHungerFirst7 = MeanHunger(row.Days, 0, 7);
            row.MeanHungerLast7 = MeanHunger(row.Days, Outbreak.Days - 7, 7);
            row.HungryShareFirst7 = HungryShare(row.Days, 0, 7);
            row.HungryShareLast7 = HungryShare(row.Days, Outbreak.Days - 7, 7);
            row.MeanChanceFirst7 = MeanChance(row.Days, 0, 7);
            row.MeanChanceLast7 = MeanChance(row.Days, Outbreak.Days - 7, 7);
            row.MeanAnnoyance = Total(row.Days, s => s.AnnoyanceSum) / Math.Max(1.0, Total(row.Days, s => s.Asks));
            row.AngryShare = Total(row.Days, s => s.AngryAsks) / Math.Max(1.0, Total(row.Days, s => s.Asks));
            row.PaidAsksPerDay = Total(row.Days, s => s.PaidAsks) / Outbreak.Days;
            row.MeanAmount = Total(row.Days, s => s.Dollars) / Math.Max(1.0, Total(row.Days, s => s.PaidAsks));
            row.CooldownSkipsPerDay = Total(row.Days, s => s.CooldownSkips) / Outbreak.Days;
            row.RefusedSkipsPerDay = Total(row.Days, s => s.RefusedUntilSkips) / Outbreak.Days;
            row.OtherSkipsPerDay = Total(row.Days, s => s.OtherSkips) / Outbreak.Days;
            row.CheckFailRate = Total(row.Days, s => s.Failures) / Math.Max(1.0, Total(row.Days, s => s.Asks));
        }

        private static double MeanDollars(List<BegDayStat> days, int count)
        {
            int n = Math.Min(count, days.Count);
            double total = 0.0;
            for (int i = 0; i < n; i++)
            {
                total += days[i].Dollars;
            }

            return n == 0 ? 0.0 : total / n;
        }

        private static double MeanHunger(List<BegDayStat> days, int start, int count)
        {
            double sum = 0.0;
            int n = 0;
            for (int i = start; i < start + count && i < days.Count; i++)
            {
                if (days[i].Asks > 0.0)
                {
                    sum += days[i].HungerSum / days[i].Asks;
                    n++;
                }
            }

            return n == 0 ? 0.0 : sum / n;
        }

        private static double HungryShare(List<BegDayStat> days, int start, int count)
        {
            double hungry = 0.0;
            double asks = 0.0;
            for (int i = start; i < start + count && i < days.Count; i++)
            {
                hungry += days[i].HungryAsks;
                asks += days[i].Asks;
            }

            return asks > 0.0 ? hungry / asks : 0.0;
        }

        private static double MeanChance(List<BegDayStat> days, int start, int count)
        {
            double sum = 0.0;
            int n = 0;
            for (int i = start; i < start + count && i < days.Count; i++)
            {
                if (days[i].Asks > 0.0)
                {
                    sum += days[i].ChanceSum / days[i].Asks;
                    n++;
                }
            }

            return n == 0 ? 0.0 : sum / n;
        }

        private static double Total(List<BegDayStat> days, Func<BegDayStat, double> pick)
        {
            double total = 0.0;
            for (int i = 0; i < days.Count; i++)
            {
                total += pick(days[i]);
            }

            return total;
        }

        private static double Asked(BegDayStat day)
        {
            return day.Asks > 0.0 ? day.AnnoyanceSum / day.Asks : 0.0;
        }

        private static void WriteCsv(string path, List<BegVariantResult> results)
        {
            var csv = new StringBuilder();
            csv.AppendLine("variant,skill,day,days_since_outbreak,asks,successes,check_fails,paid_asks,dollars,"
                + "mean_amount,mean_annoyance,angry_asks,mean_hunger,hunger_ge_70_asks,mean_chance,"
                + "cooldown_skips,refused_until_skips,other_skips");
            for (int r = 0; r < results.Count; r++)
            {
                BegVariantResult row = results[r];
                for (int d = 0; d < row.Days.Count; d++)
                {
                    BegDayStat day = row.Days[d];
                    string line =
                        $"{Name(row.Variant)},{row.Skill},{day.Day},{day.DaysSinceOutbreak},"
                        + $"{F(day.Asks)},{F(day.Successes)},{F(day.Failures)},{F(day.PaidAsks)},"
                        + $"{F2(day.Dollars)},{F2(day.PaidAsks > 0.0 ? day.Dollars / day.PaidAsks : 0.0)},"
                        + $"{F3(day.Asks > 0.0 ? day.AnnoyanceSum / day.Asks : 0.0)},{F(day.AngryAsks)},"
                        + $"{F2(day.Asks > 0.0 ? day.HungerSum / day.Asks : 0.0)},{F(day.HungryAsks)},"
                        + $"{F2(day.Asks > 0.0 ? day.ChanceSum / day.Asks : 0.0)},{F(day.CooldownSkips)},"
                        + $"{F(day.RefusedUntilSkips)},{F(day.OtherSkips)}";
                    csv.AppendLine(line);
                }
            }

            File.WriteAllText(path, csv.ToString());
        }

    }
}
