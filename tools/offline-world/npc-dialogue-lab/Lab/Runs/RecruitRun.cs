// Run (d) recruit: 7 days, 200 census NPCs asked at most once/day, Leadership+Negotiation at 10/40/70.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.NpcDialogueLab.Lab.Data;
using Zombera.NpcDialogueLab.Lab.Render;
using Zombera.Social;

namespace Zombera.NpcDialogueLab.Lab.Runs
{
    public sealed class RecruitSkillResult
    {
        public int Level;
        public int SquadCap;
        public int[] Cumulative = new int[RecruitRun.Days];
        public int Asks;
        public int Refusals;
        public int CritFails;
        public int BlockedByCapSkips;
        public int CapReachedDay;
        public int AsksToCap;
        public int Recruited;
    }

    public static class RecruitRun
    {
        public const int Days = 7;
        public const int BaseSquadCap = 6;

        private static readonly int[] Levels = { 10, 40, 70 };

        public static string Execute(LabOptions options)
        {
            SimPool pool = SimPool.Build(options);
            SocialOptionDefinition recruit = SimPool.LoadCatalog().Get(SocialOptionId.Recruit);
            var results = new List<RecruitSkillResult>(Levels.Length);
            for (int i = 0; i < Levels.Length; i++)
            {
                results.Add(Simulate(pool.People, recruit, Levels[i]));
            }

            string jsonPath = Path.Combine(options.OutDir, "recruit.json");
            File.WriteAllText(jsonPath, RecruitJson(pool, results));
            RecruitChart.Draw(pool, results, Path.Combine(options.OutDir, "recruit.png"));
            return "day-7 recruits " + results[0].Recruited + "/" + results[1].Recruited + "/" + results[2].Recruited
                + " (caps " + results[0].SquadCap + "/" + results[1].SquadCap + "/" + results[2].SquadCap + ")";
        }

        public static RecruitSkillResult Simulate(List<CensusPerson> people, SocialOptionDefinition recruit, int level)
        {
            NpcSocialState[] states = SimPool.FreshStates(people);
            var recruited = new bool[people.Count];
            var random = new XorShiftSocialRandom(SocialHash.Seed(2UL, level));
            var result = new RecruitSkillResult
            {
                Level = level,
                SquadCap = BaseSquadCap + level / 25
            };

            for (int day = 1; day <= Days; day++)
            {
                for (int i = 0; i < people.Count; i++)
                {
                    if (recruited[i])
                    {
                        continue;
                    }

                    SocialCheckContext context = SimPool.Context(people[i], states[i], day, level, level);
                    context.SquadHasRoom = result.Recruited < result.SquadCap;
                    SocialLockReason reason = SocialOptionAvailability.Check(context, people[i].Profile, states[i], recruit);
                    if (reason == SocialLockReason.SquadFull)
                    {
                        result.BlockedByCapSkips++;
                        continue;
                    }

                    if (reason != SocialLockReason.None)
                    {
                        continue;
                    }

                    Ask(i, people[i], states[i], context, recruit, random, recruited, result);
                }

                result.Cumulative[day - 1] = result.Recruited;
                if (result.CapReachedDay == 0 && result.Recruited >= result.SquadCap)
                {
                    result.CapReachedDay = day;
                    result.AsksToCap = result.Asks;
                }
            }

            return result;
        }

        private static void Ask(int index, CensusPerson person, NpcSocialState state, in SocialCheckContext context,
            SocialOptionDefinition recruit, ISocialRandom random, bool[] recruited, RecruitSkillResult result)
        {
            SocialCheckResult check = SocialCheckModel.Resolve(context, recruit, random);
            SocialConsequenceResult applied = SocialConsequenceApplier.Apply(recruit, check, person.Profile, state, context);
            result.Asks++;
            if (applied.Effect == SocialEffect.Recruit)
            {
                recruited[index] = true;
                result.Recruited++;
                return;
            }

            if (check.Outcome == SocialOutcome.CritFail)
            {
                result.CritFails++;
            }
            else if (check.Outcome == SocialOutcome.Fail)
            {
                result.Refusals++;
            }
        }

        private static string RecruitJson(SimPool pool, List<RecruitSkillResult> results)
        {
            var json = new JsonOut();
            json.BeginObject();
            json.Name("run").Str("recruit");
            WriteFixedPoint(json, pool);
            json.Name("poolSize").Int(EconomyRun.PoolSize);
            json.Name("days").Int(Days);
            json.Name("squadCap").Str("6 + floor(level/25); bonus = level/25 is a stand-in for GetLeadershipSquadSizeBonus");
            json.Name("skills").BeginArray();
            for (int i = 0; i < results.Count; i++)
            {
                WriteSkill(json, results[i]);
            }

            json.EndArray();
            json.EndObject();
            return json.Finish();
        }

        private static void WriteSkill(JsonOut json, RecruitSkillResult result)
        {
            json.BeginObject();
            json.Name("level").Int(result.Level);
            json.Name("squadCap").Int(result.SquadCap);
            json.Name("recruited").Int(result.Recruited);
            json.Name("capReachedDay").Int(result.CapReachedDay);
            json.Name("asksToCap").Int(result.AsksToCap);
            json.Name("asks").Int(result.Asks);
            json.Name("refusals").Int(result.Refusals);
            json.Name("critFails").Int(result.CritFails);
            json.Name("blockedByCapSkips").Int(result.BlockedByCapSkips);
            json.Name("cumulative").BeginArray();
            for (int day = 0; day < result.Cumulative.Length; day++)
            {
                json.Int(result.Cumulative[day]);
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
