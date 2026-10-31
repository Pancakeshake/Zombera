// Test fixtures: locate the WT sample/data files by walking up from the test binary (dotnet) or project root (Unity).
using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    internal static class SocialTestFixtures
    {
        private const int MaxParents = 14;

        public static string FindRepoFile(params string[] parts)
        {
            string relative = string.Join(Path.DirectorySeparatorChar.ToString(), parts);
            string[] roots = { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
            for (int r = 0; r < roots.Length; r++)
            {
                string directory = roots[r];
                for (int depth = 0; depth < MaxParents && !string.IsNullOrEmpty(directory); depth++)
                {
                    string candidate = Path.Combine(directory, relative);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }

                    directory = Path.GetDirectoryName(directory);
                }
            }

            throw new FileNotFoundException("Fixture not found under any parent directory: " + relative);
        }

        public static string ReadSample(string fileName)
        {
            return File.ReadAllText(FindRepoFile("Assets", "Tests", "EditMode", "Social", "Fixtures", fileName));
        }

        public static NpcProfile[] LoadSampleProfiles()
        {
            SocialJsonValue root = SocialJson.Parse(ReadSample("profiles.sample.json"));
            Assert.AreEqual(3, root.Count, "profiles.sample.json should hold three profiles");
            var profiles = new NpcProfile[root.Count];
            for (int i = 0; i < root.Count; i++)
            {
                profiles[i] = NpcProfileJson.ReadValue(root[i]);
            }

            return profiles;
        }

        public static NpcProfile ProfileNamed(string firstName)
        {
            NpcProfile[] profiles = LoadSampleProfiles();
            for (int i = 0; i < profiles.Length; i++)
            {
                if (string.Equals(profiles[i].FirstName, firstName, StringComparison.Ordinal))
                {
                    return profiles[i];
                }
            }

            throw new InvalidOperationException("No sample profile named " + firstName);
        }

        public static SocialOptionCatalog LoadOptions()
        {
            return SocialOptionCatalog.Parse(ReadDialogueFile("options.json"));
        }

        /// <summary>The shipped multi-file catalog: the five P2 options (Trade added by P5a) plus the police options.</summary>
        public static SocialOptionCatalog LoadAllOptions()
        {
            return SocialOptionCatalog.Merge(
                ReadDialogueFile("options.json"),
                ReadDialogueFile("options.police.json"));
        }

        public static string ReadDialogueFile(string fileName)
        {
            return File.ReadAllText(FindRepoFile("Assets", "Resources", "Zombera", "Dialogue", fileName));
        }

        public static DialogueLineLibrary LoadSampleLines()
        {
            return DialogueLineLibrary.Parse(ReadSample("lines.sample.json"));
        }

        public static SocialCheckContext GoldenContext(NpcProfile profile)
        {
            NpcSocialState state = NpcSocialState.CreateDefault(profile.Key, profile);
            return SocialCheckContext.Create(profile, state, 0).WithTalkerSkills(30, 25, 20, 1);
        }

        public static int Chance(NpcProfile profile, SocialOptionDefinition option)
        {
            SocialCheckContext context = GoldenContext(profile);
            return SocialCheckModel.ComputeChance(context, option);
        }

        public static NpcSocialState StateFor(NpcProfile profile)
        {
            return NpcSocialState.CreateDefault(profile.Key, profile);
        }
    }

    internal sealed class FixedSocialRandom : ISocialRandom
    {
        private readonly float _value;

        public FixedSocialRandom(float value)
        {
            _value = value;
        }

        public float NextFloat01()
        {
            return _value;
        }
    }

    internal sealed class CountingSocialRandom : ISocialRandom
    {
        public int Calls;

        public float NextFloat01()
        {
            Calls++;
            return 0.5f;
        }
    }

    internal sealed class NamePoolsForTests
    {
        public static NamePoolSet Create()
        {
            return new NamePoolSet(
                new[] { "Dale", "Toby", "Marcus", "Hank", "Ellis" },
                new[] { "Marisol", "Ada", "Ruth", "Nell", "Jo" },
                SurnamePool.All,
                NicknamePool.All);
        }
    }
}
