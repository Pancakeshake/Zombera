// Fireplace catalogue row and the lit-only structure-light rules (StructureLitLightRules).
using NUnit.Framework;
using Zombera.Building;
#if UNITY_EDITOR
using Zombera.Crafting;
#endif

namespace Zombera.Tests.Building
{
    public sealed class FireplaceAndLitLightTests
    {
        // ---------------------------------------------------------------- fireplace row

        [Test]
        public void Fireplace_IsThePlannedCookStationRow()
        {
            Assert.That(BuildCatalog.TryGet("fireplace", out var def), Is.True, "fireplace row is missing");

            Assert.That(def.Category, Is.EqualTo(BuildCategory.Station));
            Assert.That(def.SnapKind, Is.EqualTo(SnapKind.HouseFace));
            Assert.That(def.MinTier, Is.EqualTo(1));
            Assert.That(def.MaxTier, Is.EqualTo(1));
            Assert.That(def.StationTypeId, Is.EqualTo("campfire"));
            Assert.That(BuildItemIds.IsCraftingStation(def.StationTypeId), Is.True);
#if UNITY_EDITOR
            Assert.That(StationTypes.IsCookStation(def.StationTypeId), Is.True);
#endif

            var cost = def.CostAt(1);
            Assert.That(cost.Length, Is.EqualTo(1), "fireplace should have exactly one cost line");
            Assert.That(cost[0].ItemId, Is.EqualTo("mat_stone"));
            Assert.That(cost[0].Count, Is.EqualTo(6));
            Assert.That(BuildItemIds.IsAllowedMaterial(cost[0].ItemId), Is.True);
        }

        // ---------------------------------------------------------------- NeedsLit

        [TestCase("campfire", true)]
        [TestCase("fireplace", true)]
        [TestCase("lamp", false)]
        [TestCase("floodlight", false)]
        [TestCase("Campfire", false)]
        [TestCase("campfire_large", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void NeedsLit_IsTrueOnlyForTheTwoFirePieces(string pieceId, bool expected)
        {
            Assert.That(StructureLitLightRules.NeedsLit(pieceId), Is.EqualTo(expected));
        }

        // ---------------------------------------------------------------- ShouldRegister

        [TestCase(false, false, 0f, true)]
        [TestCase(false, true, 1f, true)]
        [TestCase(false, false, 0.5f, true)]
        [TestCase(true, true, 1f, true)]
        [TestCase(true, true, 0.25f, true)]
        [TestCase(true, false, 1f, false)]
        [TestCase(true, true, 0f, false)]
        [TestCase(true, true, -1f, false)]
        public void ShouldRegister_FollowsLitOnlyRules(
            bool needsLit, bool isLit, float sourceIntensity01, bool expected)
        {
            Assert.That(
                StructureLitLightRules.ShouldRegister(needsLit, isLit, sourceIntensity01),
                Is.EqualTo(expected));
        }

        [Test]
        public void UnlitNeedsLitLight_DoesNotRegister()
        {
            Assert.That(StructureLitLightRules.ShouldRegister(true, false, 1f), Is.False);
        }

        // ---------------------------------------------------------------- EffectiveIntensity

        [TestCase(0.7f, false, 0f, 0.7f)]
        [TestCase(0.7f, false, 1f, 0.7f)]
        [TestCase(1.5f, false, 0f, 1f)]
        [TestCase(-0.2f, false, 0f, 0f)]
        [TestCase(0.7f, true, 1f, 0.7f)]
        [TestCase(0.7f, true, 0.5f, 0.35f)]
        [TestCase(0.7f, true, 0f, 0f)]
        [TestCase(0.7f, true, 2f, 0.7f)]
        [TestCase(0.7f, true, -1f, 0f)]
        [TestCase(2f, true, 2f, 1f)]
        public void EffectiveIntensity_ClampsRuleAndScalesBySource(
            float ruleIntensity01, bool needsLit, float sourceIntensity01, float expected)
        {
            Assert.That(
                StructureLitLightRules.EffectiveIntensity(ruleIntensity01, needsLit, sourceIntensity01),
                Is.EqualTo(expected).Within(1e-5f));
        }
    }
}
