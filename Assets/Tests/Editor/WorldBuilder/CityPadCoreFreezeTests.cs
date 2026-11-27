#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class CityPadCoreFreezeTests
    {
        [TestCase(CitySiteType.Village)]
        [TestCase(CitySiteType.SmallTown)]
        [TestCase(CitySiteType.Town)]
        [TestCase(CitySiteType.City)]
        [TestCase(CitySiteType.Metropolis)]
        public void PartialGrading_PreservesReliefAtEverySettlementSize(CitySiteType siteType)
        {
            var field = new LandformField(32, 32, 10f, Vector2.zero);
            for (var z = 0; z < field.Height; z++)
            for (var x = 0; x < field.Width; x++)
                field.SetHeight(x, z, 30f + x * 2f);

            var site = new WorldCitySite { SiteType = siteType };
            var pad = new CityFlattenPad(Rect.MinMaxRect(50f, 50f, 250f, 250f), 60f, 20f);
            var unrelatedPad = new CityFlattenPad(Rect.MinMaxRect(275f, 275f, 305f, 305f), 60f, 10f);
            CityPadLookup.BindSite(pad, site, 0);

            var pads = new[] { pad, unrelatedPad };
            // Settings are unused by the blend; passing null keeps the test free of a native object.
            PartialCityGrading.ConfigureAndBlend(field, new[] { site }, pads, settings: null, hydrology: null);

            // Design: streets follow the slope and pads keep relief; only City/Metropolis are
            // marked for partial grading. A pad is stamped flat only once it has been reconciled.
            var partial = siteType == CitySiteType.City || siteType == CitySiteType.Metropolis;
            Assert.AreEqual(partial, pad.PartialGrading);
            Assert.That(PartialCityGrading.FlatPads(pads), Is.Empty);
            pad.Reconciled = true;
            unrelatedPad.Reconciled = true;
            Assert.That(PartialCityGrading.FlatPads(pads), Is.EqualTo(pads));

            var westHeight = field.WorldHeights[field.Index(10, 15)];
            var eastHeight = field.WorldHeights[field.Index(20, 15)];
            // Before hydrology the blend may only cut: the low side keeps its natural relief
            // instead of being raised toward the pad target.
            Assert.That(westHeight, Is.EqualTo(50f).Within(0.01f));
            Assert.That(eastHeight, Is.LessThan(70f));
            Assert.That(eastHeight, Is.GreaterThan(westHeight));
            Assert.AreEqual(30f, field.WorldHeights[field.Index(0, 0)], 0.01f);

            PartialCityGrading.ConfigureAndBlend(field, new[] { site }, pads, settings: null, hydrology: null);
            Assert.AreEqual(westHeight, field.WorldHeights[field.Index(10, 15)], 0.01f);
        }

        [Test]
        public void FlatMargin_DefaultsToThirtyMeters()
        {
            Assert.AreEqual(30f, CityPadCoreUtility.FlatMarginMeters(null), 0.01f);
            Assert.AreEqual(30f, CityPadCoreUtility.FlatMarginMeters(CreateLandformProfile()), 0.01f);
        }

        [Test]
        public void TryResolveCorePlateau_UsesArterialFractionPlusMargin()
        {
            var site = new WorldCitySite
            {
                CenterXZ = new Vector2(1000f, 2000f),
                HalfWidthMeters = 200f,
                HalfDepthMeters = 150f
            };
            Assert.IsTrue(CityPadCoreUtility.TryResolveCorePlateau(site, 30f, out var plateau));
            Assert.AreEqual(1000f - 200f * 0.55f - 30f, plateau.xMin, 0.01f);
            Assert.AreEqual(2000f - 150f * 0.55f - 30f, plateau.yMin, 0.01f);
            Assert.AreEqual(1000f + 200f * 0.55f + 30f, plateau.xMax, 0.01f);
            Assert.AreEqual(2000f + 150f * 0.55f + 30f, plateau.yMax, 0.01f);
        }

        private static LandformProfile CreateLandformProfile()
        {
            var profile = ScriptableObject.CreateInstance<LandformProfile>();
            return profile;
        }
    }
}
#endif
