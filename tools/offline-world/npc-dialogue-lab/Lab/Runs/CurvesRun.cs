// Run (b) curves: SocialCheckModel.ComputeChance only, skill 1..100, five archetypes, four options.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.NpcDialogueLab.Lab.Render;
using Zombera.Social;

namespace Zombera.NpcDialogueLab.Lab.Runs
{
    public sealed class CurveSeries
    {
        public string Label;
        public int[] Chances;
    }

    public sealed class CurveOptionResult
    {
        public SocialOptionId Id;
        public string Label;
        public List<CurveSeries> Series = new List<CurveSeries>();
    }

    public static class CurvesRun
    {
        private static readonly SocialOptionId[] OptionOrder =
        {
            SocialOptionId.Follow, SocialOptionId.Beg, SocialOptionId.Recruit, SocialOptionId.Seduce
        };

        public static string Execute(LabOptions options)
        {
            List<CurveProfile> profiles = ArchetypeProfiles.Load();
            SocialOptionCatalog catalog = SocialOptionCatalog.Parse(File.ReadAllText(LabPaths.OptionsJson));
            var results = new List<CurveOptionResult>(OptionOrder.Length);
            var paths = new List<string>();

            for (int i = 0; i < OptionOrder.Length; i++)
            {
                CurveOptionResult result = Compute(catalog.Get(OptionOrder[i]), profiles);
                results.Add(result);
                string pngPath = Path.Combine(options.OutDir, "curves-" + SocialEnumText.Option(result.Id) + ".png");
                CurveChart.Draw(result, pngPath);
                paths.Add(pngPath);
            }

            string jsonPath = Path.Combine(options.OutDir, "curves.json");
            File.WriteAllText(jsonPath, CurvesJson(profiles, results));
            return results.Count + " options x " + profiles.Count + " profiles -> " + jsonPath + " + " + paths.Count + " png";
        }

        private static CurveOptionResult Compute(SocialOptionDefinition option, List<CurveProfile> profiles)
        {
            var result = new CurveOptionResult { Id = option.Id, Label = option.Label };
            for (int p = 0; p < profiles.Count; p++)
            {
                NpcProfile profile = profiles[p].Profile;
                NpcSocialState state = NpcSocialState.CreateDefault(profile.Key, profile);
                var chances = new int[100];
                for (int level = 1; level <= 100; level++)
                {
                    SocialCheckContext context = SocialCheckContext.Create(profile, state, 0)
                        .WithTalkerSkills(level, level, level, level);
                    chances[level - 1] = SocialCheckModel.ComputeChance(context, option);
                }

                result.Series.Add(new CurveSeries { Label = profiles[p].ShortLabel, Chances = chances });
            }

            return result;
        }

        private static string CurvesJson(List<CurveProfile> profiles, List<CurveOptionResult> results)
        {
            var json = new JsonOut();
            json.BeginObject();
            json.Name("run").Str("curves");
            json.Name("xAxis").Str("talker skill level 1..100; all four skills set to the same value");
            json.Name("context").Str("Stranger stage, day 0, no weapon/aiming/witnessed theft/following/player-home, fear<50");
            WriteProfiles(json, profiles);
            json.Name("options").BeginArray();
            for (int i = 0; i < results.Count; i++)
            {
                WriteOption(json, results[i]);
            }

            json.EndArray();
            json.EndObject();
            return json.Finish();
        }

        private static void WriteProfiles(JsonOut json, List<CurveProfile> profiles)
        {
            json.Name("profiles").BeginArray();
            for (int i = 0; i < profiles.Count; i++)
            {
                NpcProfile profile = profiles[i].Profile;
                json.BeginObject();
                json.Name("label").Str(profiles[i].Label);
                json.Name("source").Str(profiles[i].Source);
                json.Name("npcKey").Str(profile.Key.Format());
                json.Name("trust").Int(profile.BaseStats.Trust);
                json.Name("fear").Int(profile.BaseStats.Fear);
                json.Name("mood").Int(profile.BaseStats.Mood);
                json.Name("attraction").Int(profile.BaseStats.Attraction);
                json.Name("hunger").Int(profile.BaseStats.Hunger);
                json.Name("wealth").Int(profile.Wealth);
                json.Name("cash").Int(profile.Cash);
                json.Name("romanceOpen").Bool(profile.RomanceOpen);
                WriteArray(json, "traits", profile.Traits);
                json.EndObject();
            }

            json.EndArray();
        }

        private static void WriteOption(JsonOut json, CurveOptionResult result)
        {
            json.BeginObject();
            json.Name("option").Str(SocialEnumText.Option(result.Id));
            json.Name("label").Str(result.Label);
            json.Name("series").BeginArray();
            for (int i = 0; i < result.Series.Count; i++)
            {
                json.BeginObject();
                json.Name("profile").Str(result.Series[i].Label);
                json.Name("chances").BeginArray();
                for (int level = 0; level < result.Series[i].Chances.Length; level++)
                {
                    json.Int(result.Series[i].Chances[level]);
                }

                json.EndArray();
                json.EndObject();
            }

            json.EndArray();
            json.EndObject();
        }

        private static void WriteArray(JsonOut json, string name, string[] values)
        {
            json.Name(name).BeginArray();
            for (int i = 0; i < values.Length; i++)
            {
                json.Str(values[i]);
            }

            json.EndArray();
        }
    }
}
