// Tests: AdvanceTo over 100 plots performs no managed allocation after a warm-up call.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmAllocationTests
    {
        [Test]
        public void AdvanceToOverOneHundredPlotsAllocatesNothing()
        {
            var errors = new List<string>();
            var catalog = CropCatalog.Parse(File.ReadAllText(TestPaths.CropsJsonPath), errors);
            Assert.That(errors, Is.Empty);

            CropDef potato;
            CropDef corn;
            Assert.That(catalog.TryGet("potato", out potato), Is.True);
            Assert.That(catalog.TryGet("corn", out corn), Is.True);

            var field = new FarmField();
            var stageChanges = 0;
            field.StageChanged += (plotId, stage) => stageChanges++;
            for (var i = 0; i < 100; i++)
            {
                var plotId = (long)i;
                field.AddPlot(plotId, 0d);
                field.Plant(plotId, i % 2 == 0 ? potato : corn, 0d);
                field.Water(plotId, 0d);
            }

            field.AdvanceTo(1d, 0.5f);

            var before = GC.GetAllocatedBytesForCurrentThread();
            field.AdvanceTo(2d, 0.5f);
            var after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(after - before, Is.EqualTo(0));
            Assert.That(field.Count, Is.EqualTo(100));
            Assert.That(stageChanges, Is.EqualTo(0));
        }
    }
}
