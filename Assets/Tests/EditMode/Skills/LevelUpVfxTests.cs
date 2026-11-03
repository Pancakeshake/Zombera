using System.Reflection;
using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Tests.Skills
{
    [TestFixture]
    public sealed class LevelUpVfxTests
    {
        private static readonly MethodInfo ShouldPlay = typeof(UnitStats).GetMethod(
            "ShouldPlayLevelUpVfx", BindingFlags.NonPublic | BindingFlags.Static);

        [TestCase(false, -100f, 0f, 1.5f, false)]
        [TestCase(true, -100f, 0f, 1.5f, true)]
        [TestCase(true, 10f, 10.5f, 1.5f, false)]
        [TestCase(true, 10f, 11.5f, 1.5f, true)]
        public void ShouldPlayLevelUpVfxMatchesTheCooldownRule(
            bool isSquadMember,
            float lastTime,
            float now,
            float cooldownSeconds,
            bool expected)
        {
            Assert.IsNotNull(ShouldPlay, "UnitStats.ShouldPlayLevelUpVfx was not found.");
            var actual = (bool)ShouldPlay.Invoke(
                null, new object[] { isSquadMember, lastTime, now, cooldownSeconds });
            Assert.AreEqual(expected, actual);
        }
    }
}
