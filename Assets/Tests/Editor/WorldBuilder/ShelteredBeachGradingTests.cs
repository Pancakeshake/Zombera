using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class ShelteredBeachGradingTests
    {
        [Test]
        public void Grade_WidensLowShelteredApproachAndPreservesMasks()
        {
            const int size = 32;
            const float cell = 15f;
            var field = new LandformField(size, size, cell, Vector2.zero);
            var hydrology = new HydrologyPlan(size, size, cell, Vector2.zero);
            for (var z = 0; z < size; z++)
            for (var x = 0; x < size; x++)
            {
                var beach = x < 8 || x < 17 && z >= 10 && z <= 21;
                field.SetHeight(x, z, beach ? -1f : 12f);
                if (beach)
                    hydrology.WaterClass[field.Index(x, z)] = WorldWaterClass.Ocean;
            }
            hydrology.WaterClass[field.Index(21, 12)] = WorldWaterClass.River;
            var blocked = field.Index(21, 5);
            var protectedRoad = new RoadPolyline
            {
                widthMeters = 10f,
                pointsXZ = new List<Vector2> { field.CellCenterXZ(20, 2), field.CellCenterXZ(20, 7) }
            };
            var oceanCell = field.Index(15, 15);
            var profile = (LandformProfile)FormatterServices.GetUninitializedObject(typeof(LandformProfile));
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(profile, new System.IntPtr(1));
            SetProfile(profile, "oceanBeachWidthMeters", 80f);
            SetProfile(profile, "oceanBeachMaxElevationMeters", 7f);
            var bounds = new List<Rect>();

            var graded = ShelteredBeachGrading.Apply(field, hydrology, profile, 0f, null, new[] { protectedRoad }, bounds);

            Assert.That(graded, Is.GreaterThan(0));
            Assert.That(field.WorldHeights[blocked], Is.EqualTo(12f));
            Assert.That(field.WorldHeights[field.Index(21, 12)], Is.EqualTo(12f));
            Assert.That(field.WorldHeights[oceanCell], Is.EqualTo(-1f));
            Assert.That(hydrology.WaterClass[oceanCell], Is.EqualTo(WorldWaterClass.Ocean));
            Assert.That(bounds, Is.Not.Empty);
            for (var i = 0; i < field.WorldHeights.Length; i++)
                if (field.ShelteredBeachWeights[i] > 0f)
                    Assert.That(field.WorldHeights[i], Is.InRange(0.2f, 11.98f));

            var prior = (float[])field.WorldHeights.Clone();
            var repeatedBounds = new List<Rect>();
            Assert.That(ShelteredBeachGrading.Apply(field, hydrology, profile, 0f,
                null, new[] { protectedRoad }, repeatedBounds), Is.Zero);
            Assert.That(repeatedBounds, Is.EqualTo(bounds));
            Assert.That(field.WorldHeights, Is.EqualTo(prior));
        }

        private static void SetProfile(LandformProfile profile, string field, float value) =>
            typeof(LandformProfile).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(profile, value);
    }
}
