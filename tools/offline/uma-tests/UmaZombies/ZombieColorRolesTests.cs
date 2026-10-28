// ZombieColorRolesTests.cs
// Offline tests for the pure shared-colour classifier (design §2.1): named skin/hair/eyes/lips,
// the unnamed eye base that can only be found by race + index, the two deliberately skipped names,
// and the garment/skip fallbacks.

using NUnit.Framework;
using Zombera.Editor;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class ZombieColorRolesTests
    {
        private const string Male = "HumanMale";
        private const string Female = "HumanFemale";

        // ------------------------------------------------------------------ named roles

        [TestCase("Skin", 0, ZombieColorRole.Skin)]
        [TestCase("Hair", 1, ZombieColorRole.Hair)]
        [TestCase("Eyes", 2, ZombieColorRole.Eyes)]
        [TestCase("Lipstick", 3, ZombieColorRole.Lips)]
        public void Named_Shared_Colours_Map_To_Their_Role(string name, int index, ZombieColorRole expected)
        {
            Assert.That(ZombieColorRoles.Classify(name, index, Male), Is.EqualTo(expected));
            Assert.That(ZombieColorRoles.Classify(name, index, Female), Is.EqualTo(expected));
        }

        // ------------------------------------------------------------------ eye base

        [Test]
        public void Male_Unnamed_Index_4_Is_The_Eye_Base()
        {
            Assert.That(ZombieColorRoles.Classify(null, 4, Male), Is.EqualTo(ZombieColorRole.EyeBase));
            Assert.That(ZombieColorRoles.Classify(string.Empty, 4, Male), Is.EqualTo(ZombieColorRole.EyeBase));
        }

        [Test]
        public void Female_Unnamed_Index_5_Is_The_Eye_Base()
        {
            Assert.That(ZombieColorRoles.Classify(null, 5, Female), Is.EqualTo(ZombieColorRole.EyeBase));
            Assert.That(ZombieColorRoles.Classify(string.Empty, 5, Female), Is.EqualTo(ZombieColorRole.EyeBase));
        }

        [Test]
        public void The_Eye_Base_Index_Is_Per_Race()
        {
            Assert.That(ZombieColorRoles.Classify(null, 5, Male), Is.EqualTo(ZombieColorRole.Skip));
            Assert.That(ZombieColorRoles.Classify(null, 4, Female), Is.EqualTo(ZombieColorRole.Skip));
            Assert.That(ZombieColorRoles.Classify(null, 4, "ElfMale"), Is.EqualTo(ZombieColorRole.Skip));
        }

        // ------------------------------------------------------------------ skipped names

        [Test]
        public void Tattoo_And_SharedColor5_Are_Skipped()
        {
            Assert.That(ZombieColorRoles.Classify("Tattoo", 3, Male), Is.EqualTo(ZombieColorRole.Skip));
            Assert.That(ZombieColorRoles.Classify("SharedColor 5", 4, Female), Is.EqualTo(ZombieColorRole.Skip));
        }

        [Test]
        public void Skipped_Names_Stay_Skipped_At_Any_Index()
        {
            Assert.That(ZombieColorRoles.Classify("Tattoo", 4, Male), Is.EqualTo(ZombieColorRole.Skip));
            Assert.That(ZombieColorRoles.Classify("SharedColor 5", 5, Female), Is.EqualTo(ZombieColorRole.Skip));
        }

        // ------------------------------------------------------------------ fallbacks

        [Test]
        public void Any_Other_Named_Colour_Is_A_Garment()
        {
            Assert.That(ZombieColorRoles.Classify("Cloth_White_Shirt_M", 0, Male),
                Is.EqualTo(ZombieColorRole.Garment));
            Assert.That(ZombieColorRoles.Classify("Cloth_White_Shirt_M", 7, Female),
                Is.EqualTo(ZombieColorRole.Garment));
            Assert.That(ZombieColorRoles.Classify("Body Freckles", 4, Male),
                Is.EqualTo(ZombieColorRole.Garment));
        }

        [Test]
        public void Any_Other_Empty_Name_Is_Skipped()
        {
            Assert.That(ZombieColorRoles.Classify(null, 0, Male), Is.EqualTo(ZombieColorRole.Skip));
            Assert.That(ZombieColorRoles.Classify(string.Empty, 7, Female), Is.EqualTo(ZombieColorRole.Skip));
            Assert.That(ZombieColorRoles.Classify(null, -1, Male), Is.EqualTo(ZombieColorRole.Skip));
        }

        [Test]
        public void Lookups_Are_Case_Sensitive_And_Do_Not_Throw_On_A_Null_Race()
        {
            Assert.That(ZombieColorRoles.Classify("skin", 0, Male), Is.EqualTo(ZombieColorRole.Garment));
            Assert.That(ZombieColorRoles.Classify(null, 4, null), Is.EqualTo(ZombieColorRole.Skip));
        }
    }
}
