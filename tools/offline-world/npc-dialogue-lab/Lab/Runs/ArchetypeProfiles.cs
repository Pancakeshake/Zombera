// The five curve archetypes: the three committed samples plus a friendly neighbour and a hostile cynic.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Social;

namespace Zombera.NpcDialogueLab.Lab.Runs
{
    public sealed class CurveProfile
    {
        public string Label;
        public string ShortLabel;
        public string Source;
        public NpcProfile Profile;
    }

    public static class ArchetypeProfiles
    {
        public static List<CurveProfile> Load()
        {
            var profiles = new List<CurveProfile>();
            LoadSamples(profiles);
            profiles.Add(Make("Friendly loyal neighbour", "synthetic", 50, 10, 30, 20, 20, "neighbour",
                new[] { "loyal", "kind", "calm" }, 40, 200, true, 40));
            profiles.Add(Make("Hostile cynic", "synthetic", -60, 45, -40, 5, 30, "drifter",
                new[] { "cynical", "hot-headed", "proud" }, 55, 150, false, 45));
            return profiles;
        }

        private static void LoadSamples(List<CurveProfile> profiles)
        {
            string path = LabPaths.SamplesProfiles;
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("profiles.sample.json not found.", path);
            }

            SocialJsonValue root = SocialJson.Parse(File.ReadAllText(path));
            for (int i = 0; i < root.Count; i++)
            {
                NpcProfile profile = NpcProfileJson.ReadValue(root[i]);
                profiles.Add(new CurveProfile
                {
                    Label = profile.FirstName + " " + profile.LastName + " (sample)",
                    ShortLabel = profile.FirstName + " " + profile.LastName,
                    Source = "sample",
                    Profile = profile
                });
            }
        }

        private static CurveProfile Make(string label, string source, int trust, int fear, int mood, int attraction,
            int hunger, string occupation, string[] traits, int wealth, int cash, bool romanceOpen, int age)
        {
            var profile = new NpcProfile
            {
                SchemaVersion = 1,
                PersonId = -1,
                SeedSource = NpcSeedSource.Authored,
                FirstName = label.Split(' ')[0],
                LastName = "Archetype",
                Age = age,
                Sex = NpcSex.Female,
                Occupation = occupation,
                Traits = traits,
                Likes = new[] { "quiet company" },
                Dislikes = new[] { "crowds" },
                Wealth = wealth,
                Cash = cash,
                BaseStats = new NpcBaseStats
                {
                    Trust = trust,
                    Fear = fear,
                    Mood = mood,
                    Hunger = hunger,
                    Attraction = attraction
                },
                RomanceOpen = romanceOpen,
                Faction = "civilians",
                HomePlace = "Lab",
                BackstoryHooks = new[] { "Synthetic archetype for the curve run." },
                Voice = new NpcVoice { Register = NpcVoiceRegister.Plain, Verbosity = NpcVerbosity.Normal }
            };
            profile.Key = NpcKey.Authored(label.ToLowerInvariant().Replace(' ', '_'));
            profile.EnsureCollections();
            return new CurveProfile { Label = label, ShortLabel = label, Source = source, Profile = profile };
        }
    }
}
