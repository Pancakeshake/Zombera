// Run (c) economy: begging every reachable NPC once a day for 7 days at Negotiation 1/50/100.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.NpcDialogueLab.Lab.Data;
using Zombera.NpcDialogueLab.Lab.Render;
using Zombera.Social;

namespace Zombera.NpcDialogueLab.Lab.Runs
{
    public sealed class EconomySkillResult
    {
        public int Negotiation;
        public int[] Daily = new int[EconomyRun.Days];
        public int TotalDollars;
        public double MeanPerDay;
        public int Asks;
        public int Successes;
        public int CritSuccesses;
        public int CritFails;
    }

    public static class EconomyRun
    {
        public const int Days = 7;
        public const int BegsPerDayCap = 30;
        public const int PoolSize = 200;
        public const int ScavengeReference = 1200;

        // P0d F6 targets for this exact scenario (30 begs/day, 7 days, pool of 200 nearest to Deadspring),
        // x20 with the cash rescale in 2c5d14904 (CashWealthScale 0.2 -> 4.0, BegMinAmount 1 -> 20).
        public const int TargetMaxAtSkill1 = 500;
        public const int TargetMinAtSkill50 = 600;
        public const int TargetMaxAtSkill50 = 1100;
        public const int TargetMaxAtSkill100 = 1800;

        private static readonly int[] Levels = { 1, 50, 100 };

        public static string Execute(LabOptions options)
        {
            SimPool pool = SimPool.Build(options);
            SocialOptionDefinition beg = SimPool.LoadCatalog().Get(SocialOptionId.Beg);
            var results = new List<EconomySkillResult>(Levels.Length);
            for (int i = 0; i < Levels.Length; i++)
            {
                results.Add(Simulate(pool.People, beg, Levels[i]));
            }

            string jsonPath = Path.Combine(options.OutDir, "economy.json");
            File.WriteAllText(jsonPath, EconomyJson(pool, results));
            EconomyChart.Draw(pool, results, Path.Combine(options.OutDir, "economy.png"));

            EconomySkillResult at50 = results[1];
            string verdict = at50.MeanPerDay < ScavengeReference ? "PASS" : "FAIL";
            return "mean/day 1/50/100 = " + results[0].MeanPerDay.ToString("0.##") + "/"
                + at50.MeanPerDay.ToString("0.##") + "/" + results[2].MeanPerDay.ToString("0.##")
                + " (targets <=" + TargetMaxAtSkill1 + " / " + TargetMinAtSkill50 + "-" + TargetMaxAtSkill50
                + " / <=" + TargetMaxAtSkill100 + ") -> " + (AcceptancePasses(results) ? "PASS" : "FAIL")
                + "; vs scavenge " + ScavengeReference + " -> " + verdict;
        }

        public static EconomySkillResult Simulate(List<CensusPerson> people, SocialOptionDefinition beg, int negotiation)
        {
            NpcSocialState[] states = SimPool.FreshStates(people);
            var random = new XorShiftSocialRandom(SocialHash.Seed(1UL, negotiation));
            var result = new EconomySkillResult { Negotiation = negotiation };

            for (int day = 1; day <= Days; day++)
            {
                int asked = 0;
                int dayTotal = 0;
                for (int i = 0; i < people.Count && asked < BegsPerDayCap; i++)
                {
                    SocialCheckContext context = SimPool.Context(people[i], states[i], day, 1, negotiation);
                    if (SocialOptionAvailability.Check(context, people[i].Profile, states[i], beg) != SocialLockReason.None)
                    {
                        continue;
                    }

                    SocialCheckResult check = SocialCheckModel.Resolve(context, beg, random);
                    SocialConsequenceResult applied = SocialConsequenceApplier.Apply(beg, check, people[i].Profile, states[i], context);
                    Count(result, check);
                    if (applied.Effect == SocialEffect.GiveCash)
                    {
                        dayTotal += applied.BegAmount;
                    }

                    asked++;
                }

                result.Daily[day - 1] = dayTotal;
                result.TotalDollars += dayTotal;
            }

            result.MeanPerDay = result.TotalDollars / (double)Days;
            return result;
        }

        private static void Count(EconomySkillResult result, in SocialCheckResult check)
        {
            result.Asks++;
            if (check.Success)
            {
                result.Successes++;
            }

            if (check.Outcome == SocialOutcome.CritSuccess)
            {
                result.CritSuccesses++;
            }
            else if (check.Outcome == SocialOutcome.CritFail)
            {
                result.CritFails++;
            }
        }

        private static bool AcceptancePasses(List<EconomySkillResult> results)
        {
            return results[0].MeanPerDay <= TargetMaxAtSkill1
                && results[1].MeanPerDay >= TargetMinAtSkill50
                && results[1].MeanPerDay <= TargetMaxAtSkill50
                && results[2].MeanPerDay <= TargetMaxAtSkill100;
        }

        private static string EconomyJson(SimPool pool, List<EconomySkillResult> results)
        {
            var json = new JsonOut();
            json.BeginObject();
            json.Name("run").Str("economy");
            WriteFixedPoint(json, pool);
            json.Name("poolSize").Int(PoolSize);
            json.Name("days").Int(Days);
            json.Name("begsPerDayCap").Int(BegsPerDayCap);
            json.Name("assumption").BeginObject();
            json.Name("target").Str("begging income/day at Negotiation 50 must stay below SCAVENGE_REFERENCE");
            json.Name("scavengeReference").Int(ScavengeReference);
            json.Name("verdict").Str(results[1].MeanPerDay < ScavengeReference ? "PASS" : "FAIL");
            json.Name("note").Str("SCAVENGE_REFERENCE is an assumption to tune, not a measured scavenging rate");
            json.EndObject();
            json.Name("acceptance").BeginObject();
            json.Name("targetAt1").Str("<=" + TargetMaxAtSkill1);
            json.Name("targetAt50").Str(TargetMinAtSkill50 + ".." + TargetMaxAtSkill50);
            json.Name("targetAt100").Str("<=" + TargetMaxAtSkill100);
            json.Name("verdict").Str(AcceptancePasses(results) ? "PASS" : "FAIL");
            json.EndObject();
            json.Name("skills").BeginArray();
            for (int i = 0; i < results.Count; i++)
            {
                WriteSkill(json, results[i]);
            }

            json.EndArray();
            json.EndObject();
            return json.Finish();
        }

        private static void WriteSkill(JsonOut json, EconomySkillResult result)
        {
            json.BeginObject();
            json.Name("negotiation").Int(result.Negotiation);
            json.Name("totalDollars").Int(result.TotalDollars);
            json.Name("meanPerDay").Double(result.MeanPerDay, "0.##");
            json.Name("asks").Int(result.Asks);
            json.Name("successes").Int(result.Successes);
            json.Name("critSuccesses").Int(result.CritSuccesses);
            json.Name("critFails").Int(result.CritFails);
            json.Name("daily").BeginArray();
            for (int day = 0; day < result.Daily.Length; day++)
            {
                json.Int(result.Daily[day]);
            }

            json.EndArray();
            json.EndObject();
        }

        private static void WriteFixedPoint(JsonOut json, SimPool pool)
        {
            json.Name("fixedPoint").BeginObject();
            json.Name("settlement").Str(pool.FixedPointName);
            json.Name("x").Double(pool.FixedX, "0.##");
            json.Name("z").Double(pool.FixedZ, "0.##");
            json.EndObject();
        }
    }
}
