// Tests for the shared wardrobe rules after they moved to runtime (Zombera.AI): the new ToBaseName
// helper, and a guard set proving the deny-list, pair rule, race suffix and feet fallback behaviour is
// unchanged for the editor bake and the runtime outfit table alike.

using NUnit.Framework;
using Zombera.AI;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class WardrobeRecipeRulesTests
    {
        [TestCase("Camo_Boots_M_Recipe", "Camo_Boots")]
        [TestCase("Camo_Boots_F_Recipe", "Camo_Boots")]
        [TestCase("Backpack_M_Recipe", "Backpack")]
        [TestCase("Black_Thongs_F_Recipe", "Black_Thongs")]
        [TestCase("Shirt_Shell_Recipe", "Shirt_Shell")]
        [TestCase("MaleBeard2", "MaleBeard2")]
        [TestCase("Camo_Boots_M", "Camo_Boots")]
        [TestCase("Camo_Boots_F", "Camo_Boots")]
        [TestCase("", "")]
        public void ToBaseName_Strips_Recipe_And_Race_Suffix(string input, string expected)
        {
            Assert.That(WardrobeRecipeRules.ToBaseName(input), Is.EqualTo(expected));
        }

        [Test]
        public void ToBaseName_Handles_Null_As_Empty()
        {
            Assert.That(WardrobeRecipeRules.ToBaseName(null), Is.EqualTo(string.Empty));
        }

        [Test]
        public void ToItemName_Still_Strips_Only_The_Recipe_Suffix()
        {
            Assert.That(WardrobeRecipeRules.ToItemName("Camo_Boots_M_Recipe"), Is.EqualTo("Camo_Boots_M"));
            Assert.That(WardrobeRecipeRules.ToItemName("MaleBeard2"), Is.EqualTo("MaleBeard2"));
        }

        [Test]
        public void Deny_List_And_Prefixes_Still_Apply()
        {
            Assert.That(WardrobeRecipeRules.IsDenied("Backpack_Recipe"), Is.True);
            Assert.That(WardrobeRecipeRules.IsDenied("Mesh?No"), Is.False);
            Assert.That(WardrobeRecipeRules.IsDenied("Meshy_Hoodie_Recipe"), Is.True);
            Assert.That(WardrobeRecipeRules.IsDenied("Camo_Boots_M_Recipe"), Is.False);
        }

        [Test]
        public void Race_Suffix_Rules_Are_Unchanged()
        {
            Assert.That(WardrobeRecipeRules.RaceSuffix("HumanMale"), Is.EqualTo("_M"));
            Assert.That(WardrobeRecipeRules.RaceSuffix("HumanFemale"), Is.EqualTo("_F"));
            Assert.That(WardrobeRecipeRules.HasWrongRaceSuffix("Camo_Boots_F_Recipe", "HumanMale"), Is.True);
            Assert.That(WardrobeRecipeRules.HasWrongRaceSuffix("Camo_Boots_F_Recipe", "HumanFemale"), Is.False);
            Assert.That(WardrobeRecipeRules.IsAllowedForCrowd("Camo_Boots_M_Recipe", "HumanFemale"), Is.False);
        }

        [Test]
        public void Player_Start_Allow_List_Admits_Civilian_Garments_Only()
        {
            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("White_Shirt_M_Recipe"), Is.True);
            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Camo_Boots_F_Recipe"), Is.True);
            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Backpack_Straps_M_Recipe"), Is.True);

            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Police_Hat_M_Recipe"), Is.False);
            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Police_Shirt_F_Recipe"), Is.False);
            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Camo_Hat_M_Recipe"), Is.False);
            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Swat_Vest_M_Recipe"), Is.False);

            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Backpack_Recipe"), Is.False);
            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Camo_Pants_Recipe"), Is.False);

            // Not committed to Unity yet: they stay out even if a pool rebuild picks them up.
            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Denim_Shorts_M_Recipe"), Is.False);
            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Button_Up_Shirt_M_Recipe"), Is.False);
            Assert.That(WardrobeRecipeRules.IsAllowedForPlayerStart("Plaid_Jacket_M_Recipe"), Is.False);
        }

        [Test]
        public void Pair_Rule_And_Feet_Fallback_Are_Unchanged()
        {
            Assert.That(WardrobeRecipeRules.ConflictsWith("Backpack_Straps_M_Recipe", new[] { "Backpack_M_Recipe" }),
                Is.True);
            Assert.That(WardrobeRecipeRules.ConflictsWith("Backpack_M_Recipe", new[] { "Backpack_Straps_M_Recipe" }),
                Is.True);
            Assert.That(WardrobeRecipeRules.ConflictsWith("Camo_Boots_M_Recipe", new[] { "Backpack_M_Recipe" }),
                Is.False);

            Assert.That(WardrobeRecipeRules.FeetFallbackName("HumanMale"), Is.EqualTo("Camo_Boots_M"));
            Assert.That(WardrobeRecipeRules.FeetFallbackName("HumanFemale"), Is.EqualTo("Camo_Boots_F"));
            Assert.That(WardrobeRecipeRules.IsValidFeet("Camo_Boots_F_Recipe", "HumanFemale"), Is.True);
            Assert.That(WardrobeRecipeRules.IsValidFeet("Camo_Boots_M_Recipe", "HumanFemale"), Is.False);
        }
    }
}
