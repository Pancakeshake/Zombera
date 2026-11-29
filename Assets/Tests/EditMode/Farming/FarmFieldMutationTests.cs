using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmFieldMutationTests
    {
        [Test]
        public void DuplicatePlotIsRejectedAndKeepsItsOriginalClock()
        {
            var field = new FarmField();
            Assert.That(field.AddPlot(7, 3d), Is.True);
            Assert.That(field.AddPlot(7, 19d), Is.False);
            Assert.That(field.TryGetPlot(7, out var plot), Is.True);
            Assert.That(plot.LastUpdatedHours, Is.EqualTo(3d));
        }

        [Test]
        public void WaterReportsWhetherThePlotExists()
        {
            var field = new FarmField();
            Assert.That(field.Water(7, 5d), Is.False);
            Assert.That(field.Count, Is.Zero);
            field.AddPlot(7, 0d);
            Assert.That(field.Water(7, 5d), Is.True);
            Assert.That(field.TryGetPlot(7, out var plot), Is.True);
            Assert.That(plot.WetUntilHours, Is.EqualTo(5d + FarmRules.WetHoursPerWatering));
        }

        [Test]
        public void RainAtThresholdWetsPlotEvenWhenClockHasNotAdvanced()
        {
            var field = new FarmField();
            field.AddPlot(7, 10d);
            field.AdvanceTo(10d, FarmRules.RainWetThreshold01);
            Assert.That(field.TryGetPlot(7, out var plot), Is.True);
            Assert.That(plot.WetUntilHours, Is.EqualTo(10d + FarmRules.WetHoursPerWatering));
        }

        [Test]
        public void RewindingClockDuringRainLeavesOriginalWetDeadline()
        {
            var field = new FarmField();
            field.AddPlot(7, 10d);
            field.AdvanceTo(9d, 1f);
            Assert.That(field.TryGetPlot(7, out var plot), Is.True);
            Assert.That(plot.LastUpdatedHours, Is.EqualTo(9d));
            Assert.That(plot.WetUntilHours, Is.EqualTo(10d));
        }

        [Test]
        public void RestoreWarnsWithNullRowIndexAndContinuesToNextPlot()
        {
            var save = new FarmSaveData
            {
                plots = new List<FarmPlotSaveData>
                {
                    new FarmPlotSaveData { plotId = 4 },
                    null,
                    new FarmPlotSaveData { plotId = 7 }
                }
            };
            var field = new FarmField();
            var warnings = new List<string>();
            Assert.That(field.Restore(save, null, warnings), Is.EqualTo(2));
            Assert.That(warnings, Is.EqualTo(new[] { "plots[1]: row is null" }));
            Assert.That(field.TryGetPlot(7, out _), Is.True);
        }

        [TestCase(-3d)]
        [TestCase(-0d)]
        public void RestoreClampsNonpositiveGrowthToCanonicalZero(double savedGrowth)
        {
            var field = RestorePotato(savedGrowth, 0d);
            var saved = field.ToSave().plots[0];
            Assert.That(BitConverter.DoubleToInt64Bits(saved.growthHours), Is.EqualTo(0L));
            Assert.That(field.TryGetPlot(7, out var plot), Is.True);
            Assert.That(plot.Stage, Is.EqualTo(CropStage.Planted));
        }

        [Test]
        public void ZeroElapsedTimePreservesRestoredGrowthEvenWithInvalidWetDeadline()
        {
            var field = RestorePotato(3d, double.NaN);
            field.AdvanceTo(0d, 0f);
            Assert.That(field.TryGetPlot(7, out var plot), Is.True);
            Assert.That(plot.GrowthHours, Is.EqualTo(3d));
            Assert.That(plot.Stage, Is.EqualTo(CropStage.Planted));
        }

        [Test]
        public void WaterThatDoesNotExtendDeadlinePreservesSavedValue()
        {
            var negativeZero = BitConverter.Int64BitsToDouble(long.MinValue);
            var field = RestorePotato(0d, negativeZero);
            field.Water(7, -FarmRules.WetHoursPerWatering);
            var saved = field.ToSave().plots[0];
            Assert.That(BitConverter.DoubleToInt64Bits(saved.wetUntilHours), Is.EqualTo(long.MinValue));
        }

        private static FarmField RestorePotato(double growthHours, double wetUntilHours)
        {
            var errors = new List<string>();
            var catalog = CropCatalog.Parse(File.ReadAllText(TestPaths.CropsJsonPath), errors);
            Assert.That(errors, Is.Empty);
            var row = new FarmPlotSaveData
            {
                plotId = 7,
                cropId = "potato",
                growthHours = growthHours,
                wetUntilHours = wetUntilHours
            };
            var field = new FarmField();
            var data = new FarmSaveData { plots = new List<FarmPlotSaveData> { row } };
            Assert.That(field.Restore(data, catalog, errors), Is.EqualTo(1));
            Assert.That(errors, Is.Empty);
            return field;
        }

        [Test]
        public void RestoreClampsNaNGrowthToZero()
        {
            var field = RestorePotato(double.NaN, 0d);
            Assert.That(field.TryGetPlot(7, out var plot), Is.True);
            Assert.That(plot.GrowthHours, Is.Zero);
            Assert.That(plot.Stage, Is.EqualTo(CropStage.Planted));
        }
    }
}
