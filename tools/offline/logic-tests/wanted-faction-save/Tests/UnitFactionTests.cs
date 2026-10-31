// UnitFaction: role-to-bucket mapping, the documented role-to-faction-id default (including the P2 defect
// fix that sent every survivor to the player colony), faction-id prefix bucketing, and the hostility table.
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Factions;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class UnitFactionTests
    {
        [TestCase(UnitRole.Player, UnitFaction.Survivor)]
        [TestCase(UnitRole.SquadMember, UnitFaction.Survivor)]
        [TestCase(UnitRole.Survivor, UnitFaction.Survivor)]
        [TestCase(UnitRole.Enemy, UnitFaction.Zombie)]
        [TestCase(UnitRole.Zombie, UnitFaction.Zombie)]
        [TestCase(UnitRole.Bandit, UnitFaction.Bandit)]
        public void FromRole_MapsEachArchetype(UnitRole role, UnitFaction expected)
        {
            Assert.AreEqual(expected, UnitFactionUtility.FromRole(role));
        }

        [TestCase(UnitRole.Player, FactionIds.PlayerColony)]
        [TestCase(UnitRole.SquadMember, FactionIds.PlayerColony)]
        [TestCase(UnitRole.Enemy, FactionIds.ZombieHorde)]
        [TestCase(UnitRole.Zombie, FactionIds.ZombieHorde)]
        [TestCase(UnitRole.Bandit, FactionIds.BanditRaiders)]
        public void DefaultFactionIdFromRole_MapsEachArchetype(UnitRole role, string expected)
        {
            Assert.AreEqual(expected, UnitFactionUtility.DefaultFactionIdFromRole(role));
        }

        // DEFECT FIX (P2) in UnitFaction.cs: a plain survivor must seed as survivor.neutral, never as an ally.
        [Test]
        public void DefaultFactionIdFromRole_SurvivorIsNeutralNotTheColony()
        {
            Assert.AreEqual(FactionIds.SurvivorNeutral,
                UnitFactionUtility.DefaultFactionIdFromRole(UnitRole.Survivor));
        }

        [TestCase("zombie.horde", UnitFaction.Zombie)]
        [TestCase("Zombie_Horde", UnitFaction.Zombie)]
        [TestCase("bandit.raiders", UnitFaction.Bandit)]
        [TestCase("BANDIT.scout", UnitFaction.Bandit)]
        [TestCase("player.colony", UnitFaction.Survivor)]
        [TestCase("law.police", UnitFaction.Survivor)]
        [TestCase("survivor.neutral", UnitFaction.Survivor)]
        [TestCase("", UnitFaction.Survivor)]
        [TestCase("   ", UnitFaction.Survivor)]
        public void CoarseFactionFromFactionId_UsesCaseInsensitivePrefixes(string factionId, UnitFaction expected)
        {
            Assert.AreEqual(expected, UnitFactionUtility.CoarseFactionFromFactionId(factionId));
        }

        [Test]
        public void CoarseFactionFromFactionId_NullIsSurvivor()
        {
            Assert.AreEqual(UnitFaction.Survivor, UnitFactionUtility.CoarseFactionFromFactionId(null));
        }

        [TestCase(UnitFaction.Survivor, UnitFaction.Survivor, false)]
        [TestCase(UnitFaction.Survivor, UnitFaction.Zombie, true)]
        [TestCase(UnitFaction.Survivor, UnitFaction.Bandit, true)]
        [TestCase(UnitFaction.Zombie, UnitFaction.Survivor, true)]
        [TestCase(UnitFaction.Zombie, UnitFaction.Bandit, true)]
        [TestCase(UnitFaction.Zombie, UnitFaction.Zombie, false)]
        [TestCase(UnitFaction.Bandit, UnitFaction.Survivor, true)]
        [TestCase(UnitFaction.Bandit, UnitFaction.Zombie, true)]
        [TestCase(UnitFaction.Bandit, UnitFaction.Bandit, false)]
        public void AreHostile_MatchesTheAllegianceTable(UnitFaction source, UnitFaction target, bool expected)
        {
            Assert.AreEqual(expected, UnitFactionUtility.AreHostile(source, target));
        }
    }
}
