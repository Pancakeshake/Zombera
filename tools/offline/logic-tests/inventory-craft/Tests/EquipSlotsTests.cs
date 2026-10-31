using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     The wardrobe-slot vocabulary shared by item assets and the equipment system. The six garment
    ///     slots round-trip through their names; weapon slots and None have no wardrobe name.
    /// </summary>
    [TestFixture]
    public sealed class EquipSlotsTests
    {
        private static readonly EquipSlot[] GarmentSlots =
        {
            EquipSlot.Chest,
            EquipSlot.Legs,
            EquipSlot.Feet,
            EquipSlot.Helmet,
            EquipSlot.Cape,
            EquipSlot.Shoulders
        };

        private static readonly EquipSlot[] WeaponSlots =
        {
            EquipSlot.Primary,
            EquipSlot.Secondary,
            EquipSlot.Holster,
            EquipSlot.Melee,
            EquipSlot.Tool
        };

        [Test]
        public void ToWardrobeString_NamesEveryGarmentSlot()
        {
            Assert.That(EquipSlots.ToWardrobeString(EquipSlot.Chest), Is.EqualTo("Chest"));
            Assert.That(EquipSlots.ToWardrobeString(EquipSlot.Legs), Is.EqualTo("Legs"));
            Assert.That(EquipSlots.ToWardrobeString(EquipSlot.Feet), Is.EqualTo("Feet"));
            Assert.That(EquipSlots.ToWardrobeString(EquipSlot.Helmet), Is.EqualTo("Helmet"));
            Assert.That(EquipSlots.ToWardrobeString(EquipSlot.Cape), Is.EqualTo("Cape"));
            Assert.That(EquipSlots.ToWardrobeString(EquipSlot.Shoulders), Is.EqualTo("Shoulders"));
        }

        [Test]
        public void ToWardrobeString_WeaponSlotsAndNone_HaveNoWardrobeName()
        {
            for (var i = 0; i < WeaponSlots.Length; i++)
            {
                Assert.That(EquipSlots.ToWardrobeString(WeaponSlots[i]), Is.Empty,
                    WeaponSlots[i] + " is not a wardrobe slot");
            }

            Assert.That(EquipSlots.ToWardrobeString(EquipSlot.None), Is.Empty);
        }

        [Test]
        public void TryParse_RoundTripsEveryGarmentSlotName()
        {
            for (var i = 0; i < GarmentSlots.Length; i++)
            {
                var name = EquipSlots.ToWardrobeString(GarmentSlots[i]);
                Assert.That(EquipSlots.TryParse(name, out var parsed), Is.True, name);
                Assert.That(parsed, Is.EqualTo(GarmentSlots[i]), name);
            }
        }

        [Test]
        public void TryParse_IsCaseInsensitive()
        {
            Assert.That(EquipSlots.TryParse("chest", out var lower), Is.True);
            Assert.That(lower, Is.EqualTo(EquipSlot.Chest));

            Assert.That(EquipSlots.TryParse("SHOULDERS", out var upper), Is.True);
            Assert.That(upper, Is.EqualTo(EquipSlot.Shoulders));
        }

        [Test]
        public void TryParse_RejectsBlankWeaponAndUnknownNames()
        {
            Assert.That(EquipSlots.TryParse(null, out var a), Is.False);
            Assert.That(a, Is.EqualTo(EquipSlot.None));
            Assert.That(EquipSlots.TryParse(string.Empty, out _), Is.False);
            Assert.That(EquipSlots.TryParse("Primary", out _), Is.False,
                "a weapon slot is not addressable by a wardrobe name");
            Assert.That(EquipSlots.TryParse("Chest ", out _), Is.False,
                "the name is matched as written; trailing space is not trimmed");
        }

        [Test]
        public void IsWeaponSlot_CoversTheFiveWeaponSlotsOnly()
        {
            for (var i = 0; i < WeaponSlots.Length; i++)
            {
                Assert.That(EquipSlots.IsWeaponSlot(WeaponSlots[i]), Is.True, WeaponSlots[i].ToString());
            }

            for (var i = 0; i < GarmentSlots.Length; i++)
            {
                Assert.That(EquipSlots.IsWeaponSlot(GarmentSlots[i]), Is.False, GarmentSlots[i].ToString());
            }

            Assert.That(EquipSlots.IsWeaponSlot(EquipSlot.None), Is.False);
        }

        [Test]
        public void IsGarmentSlot_CoversTheSixWardrobeSlotsOnly()
        {
            for (var i = 0; i < GarmentSlots.Length; i++)
            {
                Assert.That(EquipSlots.IsGarmentSlot(GarmentSlots[i]), Is.True, GarmentSlots[i].ToString());
            }

            for (var i = 0; i < WeaponSlots.Length; i++)
            {
                Assert.That(EquipSlots.IsGarmentSlot(WeaponSlots[i]), Is.False, WeaponSlots[i].ToString());
            }

            Assert.That(EquipSlots.IsGarmentSlot(EquipSlot.None), Is.False);
        }
    }
}
