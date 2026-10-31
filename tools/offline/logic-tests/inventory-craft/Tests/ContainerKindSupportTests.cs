using NUnit.Framework;
using Zombera.Interiors;
using Zombera.Inventory;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     The bridge from baked prop metadata to the core container model: kind parsing, the volume
    ///     precedence rule, house-owner mapping and the legacy location fallback.
    /// </summary>
    [TestFixture]
    public sealed class ContainerKindSupportTests
    {
        [Test]
        public void TryParse_ReadsTheKindNameCaseInsensitively()
        {
            Assert.That(ContainerKindSupport.TryParse("Crate", out var exact), Is.True);
            Assert.That(exact, Is.EqualTo(ContainerKind.Crate));

            Assert.That(ContainerKindSupport.TryParse("cRaTe", out var mixed), Is.True);
            Assert.That(mixed, Is.EqualTo(ContainerKind.Crate));
        }

        [Test]
        public void TryParse_RejectsBlankAndUnknownNames()
        {
            Assert.That(ContainerKindSupport.TryParse(null, out var a), Is.False);
            Assert.That(a, Is.EqualTo(ContainerKind.None));
            Assert.That(ContainerKindSupport.TryParse(string.Empty, out _), Is.False);
            Assert.That(ContainerKindSupport.TryParse("   ", out _), Is.False);
            Assert.That(ContainerKindSupport.TryParse("not_a_prop_kind", out _), Is.False);
        }

        [Test]
        public void TryParse_RejectsTheNoneSentinel()
        {
            Assert.That(ContainerKindSupport.TryParse("None", out var kind), Is.False,
                "None means 'no container', so it must never parse as a usable kind");
            Assert.That(kind, Is.EqualTo(ContainerKind.None));
        }

        [Test]
        public void VolumeFor_APositiveOverrideWins()
        {
            Assert.That(ContainerKindSupport.VolumeFor(ContainerKind.Crate, 42f), Is.EqualTo(42f));
        }

        [Test]
        public void VolumeFor_NonPositiveOverrideFallsBackToTheAuthoredVolume()
        {
            var authored = ContainerKindSupport.VolumeFor(ContainerKind.Crate, 0f);

            Assert.That(authored, Is.GreaterThan(0f), "a crate has an authored volume");
            Assert.That(ContainerKindSupport.VolumeFor(ContainerKind.Crate, -5f), Is.EqualTo(authored),
                "an override of zero or less means 'use the kind default'");
        }

        [Test]
        public void VolumeFor_AKindWithNoDefinitionHasNoVolume()
        {
            Assert.That(ContainerKindSupport.VolumeFor((ContainerKind)200, 0f), Is.EqualTo(0f));
            Assert.That(ContainerKindSupport.VolumeFor(ContainerKind.None, 0f), Is.EqualTo(0f));
        }

        [Test]
        public void OwnerFor_MapsPlayerFactionAndUnownedHouses()
        {
            Assert.That(ContainerKindSupport.OwnerFor(HouseOwner.Player, "house:1"),
                Is.EqualTo(ItemOwner.Player));

            var faction = ContainerKindSupport.OwnerFor(HouseOwner.Faction, "house:1");
            Assert.That(faction, Is.EqualTo(ItemOwner.Household("house:1")),
                "a faction house is a household keyed by its stable key, so taking from it is theft");

            Assert.That(ContainerKindSupport.OwnerFor(HouseOwner.None, "house:1"),
                Is.EqualTo(ItemOwner.None));
        }

        [Test]
        public void LegacyKind_ThePrefabNameTableWinsOverTheLocation()
        {
            Assert.That(ContainerKindSupport.LegacyKind(LootLocationType.Hospital, "Crate_01"),
                Is.EqualTo(ContainerKind.Crate));
            Assert.That(ContainerKindSupport.LegacyKind(LootLocationType.House, "MedicineCabinet_02"),
                Is.EqualTo(ContainerKind.MedicineCabinet));
        }

        [Test]
        public void LegacyKind_FallsBackOnTheLocationWhenTheNameMatchesNothing()
        {
            Assert.That(ContainerKindSupport.LegacyKind(LootLocationType.Hospital, "unknown_prop"),
                Is.EqualTo(ContainerKind.MedicineCabinet));
            Assert.That(ContainerKindSupport.LegacyKind(LootLocationType.PoliceStation, "unknown_prop"),
                Is.EqualTo(ContainerKind.Evidence));
            Assert.That(ContainerKindSupport.LegacyKind(LootLocationType.MilitaryBase, "unknown_prop"),
                Is.EqualTo(ContainerKind.Crate));
            Assert.That(ContainerKindSupport.LegacyKind(LootLocationType.House, "unknown_prop"),
                Is.EqualTo(ContainerKind.Stash));
        }

        [Test]
        public void LegacyKind_NullName_StillUsesTheLocationFallback()
        {
            Assert.That(ContainerKindSupport.LegacyKind(LootLocationType.PoliceStation, null),
                Is.EqualTo(ContainerKind.Evidence));
            Assert.That(ContainerKindSupport.LegacyKind(LootLocationType.House, null),
                Is.EqualTo(ContainerKind.Stash));
        }
    }
}
