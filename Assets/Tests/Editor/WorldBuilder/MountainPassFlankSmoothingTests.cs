#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class MountainPassFlankSmoothingTests
    {
        [Test]
        public void Apply_SoftensFlanksAndKeepsProtectedHeightSamples()
        {
            var field = CreateGroovedField();
            var hydrology = new HydrologyPlan(field.Width, field.Height, field.CellSize, field.OriginXZ);
            var pads = new[] { new CityFlattenPad(Rect.MinMaxRect(835f, 475f, 890f, 510f), 255f, 20f) };
            var road = new RoadPolyline
            {
                widthMeters = 8f, pointsXZ = new List<Vector2> { new(100f, 125f), new(900f, 125f) }
            };
            var river = field.Index(70, 46);
            hydrology.WaterClass[river] = WorldWaterClass.River;
            var range = new InteriorLandformRelief.MountainRange(new InteriorLandformRelief.MountainRangeArgs(
                new InteriorLandformRelief.MountainRangeSpine(new(100f, 350f), new(550f, 350f), new(1000f, 350f)),
                new InteriorLandformRelief.MountainRangeMetrics(1100f, 700f, 0.9f, 0.5f, 0.1f, 200f)));
            var orogen = new OrogenPlan(new[] { range }, new[] { range.EvaluatePassCenter() });
            var profile = ScriptableObject.CreateInstance<LandformProfile>();
            try
            {
                AssertProtectedFlankSmoothing(field, orogen, hydrology, profile, pads, road, river);
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        private static LandformField CreateGroovedField()
        {
            var field = new LandformField(110, 80, 10f, Vector2.zero);
            for (var z = 0; z < field.Height; z++)
            for (var x = 0; x < field.Width; x++)
                field.SetHeight(x, z, 260f + (x % 2 == 0 ? 8f : -8f));
            return field;
        }

        private static void AssertProtectedFlankSmoothing(LandformField field, OrogenPlan orogen,
            HydrologyPlan hydrology, LandformProfile profile, CityFlattenPad[] pads, RoadPolyline road, int river)
        {
            var report = new CityPassCarver.Report();
            report.Corridors.Add(new CityPassCarver.CorridorInfo
            {
                Carved = true, FloorHalfWidthMeters = 25f,
                Stations = new[] { new Vector2(100f, 590f), new Vector2(900f, 590f) }
            });
            MountainPassFlankSmoothing.ProtectCarvedFloors(field, report);
            var before = (float[])field.WorldHeights.Clone();
            var bounds = new List<Rect>();
            var roads = new[] { road };
            var changed = MountainPassFlankSmoothing.Apply(field, orogen, hydrology, profile, pads, roads, bounds);

            Assert.That(changed, Is.GreaterThan(0));
            Assert.That(field.WorldHeights[field.Index(22, 47)], Is.LessThan(before[field.Index(22, 47)]));
            Assert.That(field.WorldHeights[field.Index(55, 35)], Is.EqualTo(before[field.Index(55, 35)]));
            Assert.That(field.WorldHeights[field.Index(44, 60)], Is.EqualTo(before[field.Index(44, 60)]));
            Assert.That(field.WorldHeights[field.Index(20, 19)], Is.EqualTo(before[field.Index(20, 19)]));
            Assert.That(field.WorldHeights[field.Index(84, 48)], Is.EqualTo(before[field.Index(84, 48)]));
            Assert.That(field.WorldHeights[river], Is.EqualTo(before[river]));

            var first = (float[])field.WorldHeights.Clone();
            var repeatedBounds = new List<Rect>();
            Assert.That(MountainPassFlankSmoothing.Apply(field, orogen, hydrology, profile, pads, roads, repeatedBounds),
                Is.Zero);
            Assert.That(field.WorldHeights, Is.EqualTo(first));
            Assert.That(repeatedBounds, Is.EqualTo(bounds).And.Not.Empty);
        }
    }
}
#endif
