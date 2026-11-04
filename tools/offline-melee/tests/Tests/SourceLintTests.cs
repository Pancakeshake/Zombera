// Source lint: melee product code and the shared XP files stay pure C# and under the 500-line limit.
using System.IO;
using NUnit.Framework;

namespace Zombera.OfflineMelee.Tests
{
    public sealed class SourceLintTests
    {
        private const string MeleeDirectory = @"A:\Zombera\.claude\worktrees\melee-weapons-da2553\Assets\01_Game\05_Combat\Core\Melee";
        private const string SkillsDirectory = @"A:\Zombera\.claude\worktrees\melee-weapons-da2553\Assets\01_Game\00_Framework\Core\Skills";

        private static readonly string[] SharedXpFiles =
        {
            Path.Combine(SkillsDirectory, "SkillXpCost.cs"),
            Path.Combine(SkillsDirectory, "TargetXpFalloff.cs")
        };

        [Test]
        public void MeleeAndSharedXpSources_ContainNoUnityEngineReference()
        {
            foreach (var file in AllSources())
            {
                var text = File.ReadAllText(file);
                Assert.That(text.Contains("UnityEngine"), Is.False, "UnityEngine leaked into " + file);
            }
        }

        [Test]
        public void EveryMeleeAndSharedXpSource_IsUnderFiveHundredLines()
        {
            foreach (var file in AllSources())
            {
                var lines = File.ReadAllLines(file).Length;
                Assert.That(lines, Is.LessThan(500), file + " is " + lines + " lines");
            }
        }

        [Test]
        public void MeleeSourceDirectory_ExistsAndHasTheTenProductFiles()
        {
            var files = Directory.GetFiles(MeleeDirectory, "*.cs", SearchOption.TopDirectoryOnly);
            Assert.That(files.Length, Is.EqualTo(10), "expected the nine P0 files plus the P1 MeleeWeaponDefaults");
            Assert.That(File.Exists(Path.Combine(MeleeDirectory, "MeleeClass.cs")), Is.True);
            Assert.That(File.Exists(Path.Combine(MeleeDirectory, "MeleeXpAwards.cs")), Is.True);
            Assert.That(File.Exists(Path.Combine(MeleeDirectory, "MeleeWeaponDefaults.cs")), Is.True);
        }

        private static string[] AllSources()
        {
            var melee = Directory.GetFiles(MeleeDirectory, "*.cs", SearchOption.TopDirectoryOnly);
            var shared = SharedXpFiles;
            var all = new string[melee.Length + shared.Length];
            melee.CopyTo(all, 0);
            shared.CopyTo(all, melee.Length);
            return all;
        }
    }
}
