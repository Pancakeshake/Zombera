using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.Tests.Traffic
{
    public sealed class OrganicCityBlockLayoutTests
    {
        [Test]
        public void NeighborhoodLotSizes_VaryWithoutReducingMinimumAndPreserveLegacyRange()
        {
            var builder = typeof(CityMathBlockLayoutGenerator).Assembly.GetType(
                "Zombera.World.City.CityPrefabResidentialLotBuilder", throwOnError: true);
            var config = System.Activator.CreateInstance(builder.GetNestedType("Config",
                BindingFlags.Public | BindingFlags.NonPublic));
            var method = builder.GetMethod("ResolveNeighborhoodLotSize", BindingFlags.Static | BindingFlags.NonPublic);
            var authored = new LotSizeRange(24f, 48f);
            config.GetType().GetField("ResidentialLotSize").SetValue(config, authored);

            LotSizeRange Resolve(float scale) =>
                (LotSizeRange)method.Invoke(null, new[] { config, (object)CityDistrictType.Residential, scale });

            Assert.That(Resolve(0f), Is.EqualTo(authored));
            var compact = Resolve(0.72f);
            var spacious = Resolve(1.42f);
            Assert.That(compact.min, Is.EqualTo(authored.min));
            Assert.That(compact.max, Is.InRange(authored.min, authored.max - 1f));
            Assert.That(spacious.min, Is.GreaterThanOrEqualTo(authored.min));
            Assert.That(spacious.max, Is.GreaterThan(authored.max));
        }

        [Test]
        public void GeneratedCity_AssignsSeededLotSizesByNeighborhood()
        {
            var layout = new CityMathRoadLayout
            {
                UseOrganicStreetLayout = true,
                randomizeCityExtents = false,
                cityRadiusMeters = 960f
            };
            var property = typeof(CityNamedArea).GetProperty("LotSizeScale", BindingFlags.Instance | BindingFlags.NonPublic);
            var first = CityMathBlockLayoutGenerator.Generate(layout, null, 7);
            var repeat = CityMathBlockLayoutGenerator.Generate(layout, null, 7);
            Assert.That(repeat.Count, Is.EqualTo(first.Count));

            var scales = new HashSet<float>();
            for (var i = 0; i < first.Count; i++)
            {
                var scale = (float)property.GetValue(first[i]);
                Assert.That(property.GetValue(repeat[i]), Is.EqualTo(scale));
                scales.Add(scale);
            }
            Assert.That(scales, Has.Count.EqualTo(3));
        }

        [Test]
        public void ConvexBlockInset_LeavesCarriagewayClear()
        {
            var outline = new[] { new Vector2(0, 0), new Vector2(12, 24), new Vector2(36, 24), new Vector2(36, 0) };
            var insetMethod = typeof(CityNamedAreaPolygonUtility).GetMethod(
                "InsetConvexClockwise", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(insetMethod, Is.Not.Null);

            var inset = (List<Vector2>)insetMethod.Invoke(null, new object[] { outline, 4f });
            Assert.That(inset, Has.Count.EqualTo(4));
            foreach (var point in inset)
                Assert.That(point.x * 2f - point.y, Is.GreaterThanOrEqualTo(4f * Mathf.Sqrt(5f) - 0.001f));

            Assert.That(insetMethod.Invoke(null, new object[] { outline, 20f }), Is.Empty);
        }

        [Test]
        public void PolygonLots_StayWithinTheBlockAndFaceItsBuiltFrontage()
        {
            var outline = new[] { new Vector2(0, 0), new Vector2(12, 24), new Vector2(36, 24), new Vector2(36, 0) };
            var open = new[] { outline[0], outline[1], outline[1], outline[2], outline[2], outline[3] };
            var cells = new List<Rect> { new(0, 0, 24, 24), new(24, 0, 12, 24) };
            var builder = typeof(CityMathBlockLayoutGenerator).Assembly.GetType(
                "Zombera.World.City.CityPrefabResidentialLotBuilder", throwOnError: true);
            var subdivide = builder.GetMethod("SubdividePolygonBlock", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(subdivide, Is.Not.Null);

            var lots = (IList)subdivide.Invoke(null, new object[] { cells, outline, open });
            Assert.That(lots, Has.Count.EqualTo(2));
            foreach (var lot in lots)
            {
                var lotType = lot.GetType();
                Assert.That(lotType.GetField("FrontFace").GetValue(lot).ToString(), Is.EqualTo("South"));
                var bounds = (Rect)lotType.GetField("Bounds").GetValue(lot);
                Assert.That(bounds.xMin * 2f - bounds.yMax, Is.GreaterThanOrEqualTo(-0.001f));
            }

            var wedge = lots[0];
            var wedgeType = wedge.GetType();
            var parcel = (List<Vector2>)wedgeType.GetField("ClippedOutline").GetValue(wedge);
            var fit = (Rect)wedgeType.GetField("Bounds").GetValue(wedge);
            var street = ((Vector2 Start, Vector2 End))wedgeType.GetField("FrontageEdge").GetValue(wedge);
            Assert.That(parcel, Has.Count.EqualTo(4));
            Assert.That(CityNamedAreaPolygonUtility.ComputePolygonArea(parcel), Is.EqualTo(432f).Within(0.01f));
            Assert.That(fit.width * fit.height, Is.LessThan(432f));
            Assert.That(street.Start.y, Is.EqualTo(0f));
            Assert.That(street.End.y, Is.EqualTo(0f));
            Assert.That(parcel.Contains(new Vector2(24f, 0f)) && parcel.Contains(new Vector2(24f, 24f)), Is.True);
            Assert.That(lots[1].GetType().GetField("ClippedOutline").GetValue(lots[1]), Is.Null);
        }
    }
}
