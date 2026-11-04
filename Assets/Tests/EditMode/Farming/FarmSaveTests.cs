// Tests: save round trip, unknown crops, null data, duplicates, and the stable JsonUtility field names.
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmSaveTests
    {
        private CropCatalog _catalog;

        [SetUp]
        public void SetUp()
        {
            var errors = new List<string>();
            _catalog = CropCatalog.Parse(File.ReadAllText(TestPaths.CropsJsonPath), errors);
            Assert.That(errors, Is.Empty);
        }

        [Test]
        public void SaveRoundTripEqualsTheOriginal()
        {
            var original = BuildField();
            var before = original.ToSave();

            var restored = new FarmField();
            var warnings = new List<string>();
            var count = restored.Restore(before, _catalog, warnings);

            Assert.That(warnings, Is.Empty);
            Assert.That(count, Is.EqualTo(3));
            Assert.That(restored.Count, Is.EqualTo(3));
            AssertViewsEqual(original, restored, 10);
            AssertViewsEqual(original, restored, 20);
            AssertViewsEqual(original, restored, 30);

            var after = restored.ToSave();
            AssertSaveRowsEqual(before, after);
        }

        [Test]
        public void UnknownCropKeepsThePlotEmptyAndAddsAWarning()
        {
            var data = new FarmSaveData
            {
                plots = new List<FarmPlotSaveData>
                {
                    new FarmPlotSaveData
                    {
                        plotId = 7,
                        cropId = "banana",
                        growthHours = 50d,
                        wetUntilHours = 20d,
                        lastUpdatedHours = 10d
                    }
                }
            };

            var field = new FarmField();
            field.AddPlot(99, 0d);
            var warnings = new List<string>();
            var count = field.Restore(data, _catalog, warnings);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(warnings.Count, Is.EqualTo(1));
            StringAssert.Contains("unknown crop 'banana'", warnings[0]);
            Assert.That(field.Count, Is.EqualTo(1));

            FarmPlotView view;
            Assert.That(field.TryGetPlot(7, out view), Is.True);
            Assert.That(view.IsEmpty, Is.True);
            Assert.That(view.Stage, Is.EqualTo(CropStage.Empty));
            Assert.That(view.GrowthHours, Is.EqualTo(0d));
            Assert.That(view.WetUntilHours, Is.EqualTo(20d));
            Assert.That(view.LastUpdatedHours, Is.EqualTo(10d));
        }

        [Test]
        public void NullDataMeansNoPlots()
        {
            var field = BuildField();
            var warnings = new List<string>();

            Assert.That(field.Restore(null, _catalog, warnings), Is.EqualTo(0));
            Assert.That(field.Count, Is.EqualTo(0));
            Assert.That(warnings, Is.Empty);
        }

        [Test]
        public void NullPlotListMeansNoPlots()
        {
            var field = BuildField();
            var data = new FarmSaveData { plots = null };

            Assert.That(field.Restore(data, _catalog, new List<string>()), Is.EqualTo(0));
            Assert.That(field.Count, Is.EqualTo(0));
        }

        [Test]
        public void DuplicatePlotIdIsWarnedAndSkipped()
        {
            var row = new FarmPlotSaveData { plotId = 4, cropId = "potato", growthHours = 5d };
            var data = new FarmSaveData { plots = new List<FarmPlotSaveData> { row, row } };
            var field = new FarmField();
            var warnings = new List<string>();

            Assert.That(field.Restore(data, _catalog, warnings), Is.EqualTo(1));
            Assert.That(warnings.Count, Is.EqualTo(1));
            StringAssert.Contains("duplicate plotId", warnings[0]);
            Assert.That(field.Count, Is.EqualTo(1));
        }

        [Test]
        public void EmptyCropIdRestoresAnEmptyPlotWithoutAWarning()
        {
            var data = new FarmSaveData
            {
                plots = new List<FarmPlotSaveData>
                {
                    new FarmPlotSaveData { plotId = 1, cropId = string.Empty, wetUntilHours = 8d, lastUpdatedHours = 2d }
                }
            };
            var field = new FarmField();
            var warnings = new List<string>();

            Assert.That(field.Restore(data, _catalog, warnings), Is.EqualTo(1));
            Assert.That(warnings, Is.Empty);

            FarmPlotView view;
            Assert.That(field.TryGetPlot(1, out view), Is.True);
            Assert.That(view.IsEmpty, Is.True);
            Assert.That(view.WetUntilHours, Is.EqualTo(8d));
        }

        [Test]
        public void GrowthBeyondTheCropTotalIsClampedOnRestore()
        {
            var data = new FarmSaveData
            {
                plots = new List<FarmPlotSaveData>
                {
                    new FarmPlotSaveData { plotId = 2, cropId = "potato", growthHours = 10000d }
                }
            };
            var field = new FarmField();
            Assert.That(field.Restore(data, _catalog, new List<string>()), Is.EqualTo(1));

            FarmPlotView view;
            Assert.That(field.TryGetPlot(2, out view), Is.True);
            Assert.That(view.GrowthHours, Is.EqualTo(120d));
            Assert.That(view.Stage, Is.EqualTo(CropStage.Mature));
        }

        [Test]
        public void FarmPlotSaveDataHasExactlyTheFiveJsonUtilityFields()
        {
            var fields = typeof(FarmPlotSaveData).GetFields(BindingFlags.Public | BindingFlags.Instance);
            Assert.That(fields.Length, Is.EqualTo(5));

            var names = new List<string>();
            for (var i = 0; i < fields.Length; i++)
            {
                names.Add(fields[i].Name);
            }

            names.Sort();
            var expected = new List<string> { "cropId", "growthHours", "lastUpdatedHours", "plotId", "wetUntilHours" };
            expected.Sort();
            Assert.That(names, Is.EqualTo(expected));
        }

        [Test]
        public void FarmSaveDataHasOnePlotsField()
        {
            var fields = typeof(FarmSaveData).GetFields(BindingFlags.Public | BindingFlags.Instance);
            Assert.That(fields.Length, Is.EqualTo(1));
            Assert.That(fields[0].Name, Is.EqualTo("plots"));
            Assert.That(fields[0].FieldType, Is.EqualTo(typeof(List<FarmPlotSaveData>)));
        }

        private FarmField BuildField()
        {
            CropDef potato;
            CropDef corn;
            _catalog.TryGet("potato", out potato);
            _catalog.TryGet("corn", out corn);

            var field = new FarmField();
            field.AddPlot(10, 0d);
            field.AddPlot(20, 0d);
            field.AddPlot(30, 0d);
            field.Plant(10, potato, 0d);
            field.Plant(30, corn, 0d);
            field.Water(10, 0d);
            field.Water(20, 3d);
            field.AdvanceTo(50d, 0f);
            return field;
        }

        private static void AssertViewsEqual(FarmField expected, FarmField actual, long plotId)
        {
            FarmPlotView left;
            FarmPlotView right;
            Assert.That(expected.TryGetPlot(plotId, out left), Is.True);
            Assert.That(actual.TryGetPlot(plotId, out right), Is.True);
            Assert.That(right.CropId, Is.EqualTo(left.CropId));
            Assert.That(right.GrowthHours, Is.EqualTo(left.GrowthHours));
            Assert.That(right.GrowthFraction, Is.EqualTo(left.GrowthFraction));
            Assert.That(right.Stage, Is.EqualTo(left.Stage));
            Assert.That(right.WetUntilHours, Is.EqualTo(left.WetUntilHours));
            Assert.That(right.LastUpdatedHours, Is.EqualTo(left.LastUpdatedHours));
        }

        private static void AssertSaveRowsEqual(FarmSaveData expected, FarmSaveData actual)
        {
            Assert.That(actual.plots.Count, Is.EqualTo(expected.plots.Count));
            for (var i = 0; i < expected.plots.Count; i++)
            {
                var left = expected.plots[i];
                var right = FindRow(actual, left.plotId);
                Assert.That(right, Is.Not.Null);
                Assert.That(right.cropId, Is.EqualTo(left.cropId));
                Assert.That(right.growthHours, Is.EqualTo(left.growthHours));
                Assert.That(right.wetUntilHours, Is.EqualTo(left.wetUntilHours));
                Assert.That(right.lastUpdatedHours, Is.EqualTo(left.lastUpdatedHours));
            }
        }

        private static FarmPlotSaveData FindRow(FarmSaveData data, long plotId)
        {
            for (var i = 0; i < data.plots.Count; i++)
            {
                if (data.plots[i].plotId == plotId)
                {
                    return data.plots[i];
                }
            }

            return null;
        }
    }
}
