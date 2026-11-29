// Scope: faction-to-faction relations (v1, seeded static table) and the tier -> faction map they fall back to.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Factions;

namespace Zombera.Tests.Social.Host
{
    [TestFixture]
    public sealed class FactionRelationsTests
    {
        [Test]
        public void GetPoliceFactionAndGovernmentIsNeutralBecauseThereIsNoRow()
        {
            // law.police alias to government comes in a later patch
            Assert.That(FactionRelations.Get(FactionIds.LawPolice, FactionIds.Government),
                Is.EqualTo(FactionRelation.Neutral));
            Assert.That(FactionRelations.Get(FactionIds.Government, FactionIds.LawPolice),
                Is.EqualTo(FactionRelation.Neutral));
        }

        [Test]
        public void GetSameFactionIsAllied()
        {
            Assert.That(FactionRelations.Get(FactionIds.Government, FactionIds.Government),
                Is.EqualTo(FactionRelation.Allied));
        }

        [Test]
        public void GetBanditsAndGovernmentIsHostile()
        {
            Assert.That(FactionRelations.Get(FactionIds.BanditRaiders, FactionIds.Government),
                Is.EqualTo(FactionRelation.Hostile));
        }

        [Test]
        public void GetIronhavenAndGovernmentIsNeutral()
        {
            Assert.That(FactionRelations.Get(FactionIds.SettlementIronhaven, FactionIds.Government),
                Is.EqualTo(FactionRelation.Neutral));
        }

        [Test]
        public void GetNullSideIsNeutral()
        {
            Assert.That(FactionRelations.Get(null, FactionIds.Government),
                Is.EqualTo(FactionRelation.Neutral));
        }

        [Test]
        public void GetForDeserterTierAgainstGovernmentIsHostile()
        {
            Assert.That(FactionRelations.GetForTier(FactionTierIds.SurvivorDeserter, FactionIds.Government),
                Is.EqualTo(FactionRelation.Hostile));
        }

        [Test]
        public void GetForSurvivorGroupTierAgainstGovernmentIsNeutral()
        {
            Assert.That(FactionRelations.GetForTier(FactionTierIds.SurvivorGroup, FactionIds.Government),
                Is.EqualTo(FactionRelation.Neutral));
        }

        [Test]
        public void GetForPoliceOfficerTierAgainstGovernmentIsAllied()
        {
            Assert.That(FactionRelations.GetForTier(FactionTierIds.PoliceOfficer, FactionIds.Government),
                Is.EqualTo(FactionRelation.Allied));
        }

        [Test]
        public void GetForGovernmentArmyTierAgainstGovernmentIsAllied()
        {
            Assert.That(FactionRelations.GetForTier(FactionTierIds.GovernmentArmy, FactionIds.Government),
                Is.EqualTo(FactionRelation.Allied));
        }

        [Test]
        public void GetForUnknownTierAgainstGovernmentIsNeutral()
        {
            Assert.That(FactionRelations.GetForTier("nope", FactionIds.Government),
                Is.EqualTo(FactionRelation.Neutral));
        }

        [Test]
        public void GetBetweenDeserterAndSpecOpsIsHostileBothOrders()
        {
            Assert.That(
                FactionRelations.GetBetweenTiers(FactionTierIds.SurvivorDeserter, FactionTierIds.GovernmentSpecOps),
                Is.EqualTo(FactionRelation.Hostile));
            Assert.That(
                FactionRelations.GetBetweenTiers(FactionTierIds.GovernmentSpecOps, FactionTierIds.SurvivorDeserter),
                Is.EqualTo(FactionRelation.Hostile));
        }

        [Test]
        public void GetBetweenPoliceOfficerAndArmyIsAllied()
        {
            Assert.That(FactionRelations.GetBetweenTiers(FactionTierIds.PoliceOfficer, FactionTierIds.GovernmentArmy),
                Is.EqualTo(FactionRelation.Allied));
        }
    }

    [TestFixture]
    public sealed class FactionTiersTests
    {
        [Test]
        public void FactionOfMapsEveryTierConstant()
        {
            string[] tiers =
            {
                FactionTierIds.BanditAmateur,
                FactionTierIds.BanditThug,
                FactionTierIds.BanditRaider,
                FactionTierIds.BanditWarband,
                FactionTierIds.PoliceOfficer,
                FactionTierIds.GovernmentArmy,
                FactionTierIds.GovernmentSpecOps,
                FactionTierIds.SurvivorDeserter,
                FactionTierIds.IronhavenResident,
                FactionTierIds.IronhavenGuard,
                FactionTierIds.SurvivorGroup
            };
            string[] factions =
            {
                FactionIds.BanditRaiders,
                FactionIds.BanditRaiders,
                FactionIds.BanditRaiders,
                FactionIds.BanditRaiders,
                FactionIds.Government,
                FactionIds.Government,
                FactionIds.Government,
                FactionIds.SurvivorNeutral,
                FactionIds.SettlementIronhaven,
                FactionIds.SettlementIronhaven,
                FactionIds.SurvivorNeutral
            };

            for (int i = 0; i < tiers.Length; i++)
            {
                Assert.That(FactionTiers.FactionOf(tiers[i]), Is.EqualTo(factions[i]));
            }
        }

        [Test]
        public void FactionOfNullAndUnknownIsNull()
        {
            Assert.That(FactionTiers.FactionOf(null), Is.EqualTo(null));
            Assert.That(FactionTiers.FactionOf("nope"), Is.EqualTo(null));
        }

        [Test]
        public void FactionOfPoliceOfficerIsGovernment()
        {
            Assert.That(FactionTiers.FactionOf(FactionTierIds.PoliceOfficer),
                Is.EqualTo(FactionIds.Government));
        }

        [Test]
        public void TiersOfGovernmentReturnsPoliceArmyAndSpecOpsInOrder()
        {
            var tiers = new List<string>();

            int count = FactionTiers.TiersOf(FactionIds.Government, tiers);

            Assert.That(count, Is.EqualTo(3));
            Assert.That(tiers.Count, Is.EqualTo(3));
            Assert.That(tiers[0], Is.EqualTo(FactionTierIds.PoliceOfficer));
            Assert.That(tiers[1], Is.EqualTo(FactionTierIds.GovernmentArmy));
            Assert.That(tiers[2], Is.EqualTo(FactionTierIds.GovernmentSpecOps));
        }
    }
}
