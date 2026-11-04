// Tests: FarmWorld placement idempotency, removal, save round trip, null restore, save shape, allocations.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Zombera.Farming;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmWorldTests
    {
        [Test]
        public void RepeatPlacementIsIdempotentForAllFourDefinitions()
        {
            var catalog = Catalog();
            var world = new FarmWorld(catalog, 1234);
            world.OnStructurePlaced(10L, FarmStructureDefs.FarmPlot, string.Empty, 0d);
            world.OnStructurePlaced(20L, FarmStructureDefs.RainBarrel, string.Empty, 0d);
            world.OnStructurePlaced(30L, FarmStructureDefs.RainTank, "house", 0d);
            world.OnStructurePlaced(40L, FarmStructureDefs.Generator, "house", 0d);

            world.Field.Plant(10L, Crop(catalog, "potato"), 0d);
            world.Field.Water(10L, 0d);
            world.Generator.AddFuel("house", 2);
            world.AdvanceTo(2d, 1f);

            FarmPlotView before;
            Assert.That(world.Field.TryGetPlot(10L, out before), Is.True);
            var barrelBefore = world.Water.WaterOf(20L);
            var tankBefore = world.Water.WaterOf(30L);
            var fuelBefore = world.Generator.FuelOf("house");

            // Placed fires again on every load/stream-in: a later clock must not grow or refill anything.
            world.OnStructurePlaced(10L, FarmStructureDefs.FarmPlot, string.Empty, 500d);
            world.OnStructurePlaced(20L, FarmStructureDefs.RainBarrel, string.Empty, 500d);
            world.OnStructurePlaced(30L, FarmStructureDefs.RainTank, "house", 500d);
            world.OnStructurePlaced(40L, FarmStructureDefs.Generator, "house", 500d);

            FarmPlotView after;
            Assert.That(world.Field.TryGetPlot(10L, out after), Is.True);
            Assert.That(world.Field.Count, Is.EqualTo(1));
            Assert.That(world.Orders.PlotIds.Count, Is.EqualTo(1));
            Assert.That(after.CropId, Is.EqualTo(before.CropId));
            Assert.That(after.GrowthHours, Is.EqualTo(before.GrowthHours));
            Assert.That(after.LastUpdatedHours, Is.EqualTo(before.LastUpdatedHours));
            Assert.That(after.WetUntilHours, Is.EqualTo(before.WetUntilHours));
            Assert.That(after.Stage, Is.EqualTo(before.Stage));
            Assert.That(world.Water.WaterOf(20L), Is.EqualTo(barrelBefore).Within(0.001f));
            Assert.That(world.Water.WaterOf(30L), Is.EqualTo(tankBefore).Within(0.001f));
            Assert.That(world.Generator.FuelOf("house"), Is.EqualTo(fuelBefore).Within(0.0001f));
        }

        [Test]
        public void RemovedThenPlacedGivesAFreshPlot()
        {
            var catalog = Catalog();
            var world = new FarmWorld(catalog, 99);
            world.OnStructurePlaced(7L, FarmStructureDefs.FarmPlot, string.Empty, 0d);
            world.Field.Plant(7L, Crop(catalog, "potato"), 0d);
            world.Field.Water(7L, 0d);
            world.Orders.Set(7L, "potato");
            world.AdvanceTo(30d, 0f);

            FarmPlotView grown;
            Assert.That(world.Field.TryGetPlot(7L, out grown), Is.True);
            Assert.That(grown.IsEmpty, Is.False);

            world.OnStructureRemoved(7L);
            Assert.That(world.Field.Count, Is.EqualTo(0));
            Assert.That(world.Orders.Count, Is.EqualTo(0));
            Assert.That(world.Orders.PlotIds.Count, Is.EqualTo(0));

            world.OnStructurePlaced(7L, FarmStructureDefs.FarmPlot, string.Empty, 100d);
            FarmPlotView fresh;
            Assert.That(world.Field.TryGetPlot(7L, out fresh), Is.True);
            Assert.That(fresh.IsEmpty, Is.True);
            Assert.That(fresh.GrowthHours, Is.EqualTo(0d));
            Assert.That(fresh.Stage, Is.EqualTo(CropStage.Empty));
            Assert.That(fresh.WetUntilHours, Is.EqualTo(100d));
            Assert.That(fresh.LastUpdatedHours, Is.EqualTo(100d));
            Assert.That(world.Orders.TryGet(7L, out _), Is.False);
        }

        [Test]
        public void UnknownDefinitionIsIgnored()
        {
            var world = new FarmWorld(Catalog(), 5);
            world.OnStructurePlaced(1L, "wall", "house", 0d);
            world.OnStructurePlaced(2L, null, "house", 0d);
            world.OnStructurePlaced(3L, "farm_plot_typo", "house", 0d);

            Assert.That(world.Field.Count, Is.EqualTo(0));
            Assert.That(world.Orders.Count, Is.EqualTo(0));
            Assert.That(world.Orders.PlotIds.Count, Is.EqualTo(0));
            Assert.That(world.Water.WaterOf(1L), Is.EqualTo(0f));
            Assert.That(world.Generator.FuelOf("house"), Is.EqualTo(0f));

            world.OnStructureRemoved(1L);
            world.OnStructureRemoved(2L);
            var save = world.ToSave();
            Assert.That(save.farm.plots, Is.Empty);
            Assert.That(save.orders.orders, Is.Empty);
            Assert.That(save.water.levels, Is.Empty);
            Assert.That(save.water.fuel, Is.Empty);
        }

        [Test]
        public void WholeWorldSaveRoundTripKeepsOrdersGrowthWaterFuelAndShutoffDay()
        {
            var catalog = Catalog();
            var world = new FarmWorld(catalog, 1234);
            world.OnStructurePlaced(1L, FarmStructureDefs.FarmPlot, string.Empty, 0d);
            world.Field.Plant(1L, Crop(catalog, "potato"), 0d);
            world.Field.Water(1L, 0d);
            world.Orders.Set(1L, "carrot");
            world.OnStructurePlaced(2L, FarmStructureDefs.RainBarrel, string.Empty, 0d);
            world.OnStructurePlaced(3L, FarmStructureDefs.RainTank, "house", 0d);
            world.OnStructurePlaced(4L, FarmStructureDefs.Generator, "house", 0d);
            world.Generator.AddFuel("house", 3);
            world.AdvanceTo(5d, 1f);

            var save = world.ToSave();
            Assert.That(save.water.hasShutoffDay, Is.True);
            Assert.That(save.water.shutoffDay, Is.EqualTo(world.ShutoffDay));
            Assert.That(save.farm.plots.Count, Is.EqualTo(1));
            Assert.That(save.orders.orders.Count, Is.EqualTo(1));

            var restored = new FarmWorld(catalog, 777);
            var warnings = new List<string>();
            Assert.That(restored.Restore(save, warnings), Is.EqualTo(1));
            Assert.That(warnings, Is.Empty);
            Assert.That(restored.ShutoffDay, Is.EqualTo(world.ShutoffDay));

            FarmPlotView expected;
            FarmPlotView actual;
            Assert.That(world.Field.TryGetPlot(1L, out expected), Is.True);
            Assert.That(restored.Field.TryGetPlot(1L, out actual), Is.True);
            Assert.That(actual.CropId, Is.EqualTo(expected.CropId));
            Assert.That(actual.GrowthHours, Is.EqualTo(expected.GrowthHours));
            Assert.That(actual.Stage, Is.EqualTo(expected.Stage));
            Assert.That(actual.WetUntilHours, Is.EqualTo(expected.WetUntilHours));
            Assert.That(actual.LastUpdatedHours, Is.EqualTo(expected.LastUpdatedHours));

            string cropId;
            Assert.That(restored.Orders.TryGet(1L, out cropId), Is.True);
            Assert.That(cropId, Is.EqualTo("carrot"));
            Assert.That(restored.Water.WaterOf(2L), Is.EqualTo(world.Water.WaterOf(2L)).Within(0.001f));
            Assert.That(restored.Water.WaterOf(3L), Is.EqualTo(world.Water.WaterOf(3L)).Within(0.001f));
            Assert.That(restored.Generator.FuelOf("house"), Is.EqualTo(3f).Within(0.0001f));

            // A repeat placement after Restore must keep the saved plot, water and fuel exactly.
            restored.OnStructurePlaced(1L, FarmStructureDefs.FarmPlot, string.Empty, 999d);
            restored.OnStructurePlaced(2L, FarmStructureDefs.RainBarrel, string.Empty, 999d);
            restored.OnStructurePlaced(3L, FarmStructureDefs.RainTank, "house", 999d);
            restored.OnStructurePlaced(4L, FarmStructureDefs.Generator, "house", 999d);

            FarmPlotView repeated;
            Assert.That(restored.Field.TryGetPlot(1L, out repeated), Is.True);
            Assert.That(repeated.CropId, Is.EqualTo(actual.CropId));
            Assert.That(repeated.GrowthHours, Is.EqualTo(actual.GrowthHours));
            Assert.That(repeated.LastUpdatedHours, Is.EqualTo(actual.LastUpdatedHours));
            Assert.That(restored.Water.WaterOf(2L), Is.EqualTo(world.Water.WaterOf(2L)).Within(0.001f));
            Assert.That(restored.Water.WaterOf(3L), Is.EqualTo(world.Water.WaterOf(3L)).Within(0.001f));
            Assert.That(restored.Generator.FuelOf("house"), Is.EqualTo(3f).Within(0.0001f));
        }

        [Test]
        public void SavedShutoffDayWinsOverADifferentSeed()
        {
            var seed = 1;
            while (ShutoffRules.DayFor(seed) == 3)
            {
                seed++;
            }

            var world = new FarmWorld(Catalog(), seed);
            Assert.That(world.ShutoffDay, Is.Not.EqualTo(3));

            var save = new FarmWorldSaveData
            {
                water = new WaterSaveData { hasShutoffDay = true, shutoffDay = 3 }
            };

            var warnings = new List<string>();
            Assert.That(world.Restore(save, warnings), Is.EqualTo(0));
            Assert.That(warnings, Is.Empty);
            Assert.That(world.ShutoffDay, Is.EqualTo(3));
        }

        [Test]
        public void NullRestoreGivesAFreshWorld()
        {
            var catalog = Catalog();
            var world = new FarmWorld(catalog, 5);
            world.OnStructurePlaced(1L, FarmStructureDefs.FarmPlot, string.Empty, 0d);
            world.Field.Plant(1L, Crop(catalog, "potato"), 0d);
            world.Orders.Set(1L, "potato");
            world.OnStructurePlaced(2L, FarmStructureDefs.RainBarrel, string.Empty, 0d);
            world.OnStructurePlaced(3L, FarmStructureDefs.RainTank, "house", 0d);
            world.OnStructurePlaced(4L, FarmStructureDefs.Generator, "house", 0d);
            world.Generator.AddFuel("house", 4);
            world.AdvanceTo(10d, 1f);

            var warnings = new List<string>();
            Assert.That(world.Restore(null, warnings), Is.EqualTo(0));
            Assert.That(warnings, Is.Empty);
            Assert.That(world.Field.Count, Is.EqualTo(0));
            Assert.That(world.Orders.Count, Is.EqualTo(0));
            Assert.That(world.Orders.PlotIds.Count, Is.EqualTo(0));
            Assert.That(world.Water.WaterOf(2L), Is.EqualTo(0f));
            Assert.That(world.Water.WaterOf(3L), Is.EqualTo(0f));
            Assert.That(world.Generator.FuelOf("house"), Is.EqualTo(0f));
            Assert.That(world.ShutoffDay, Is.EqualTo(ShutoffRules.DayFor(5)));

            world.OnStructurePlaced(1L, FarmStructureDefs.FarmPlot, string.Empty, 100d);
            FarmPlotView fresh;
            Assert.That(world.Field.TryGetPlot(1L, out fresh), Is.True);
            Assert.That(fresh.IsEmpty, Is.True);
            Assert.That(fresh.GrowthHours, Is.EqualTo(0d));
        }

        [Test]
        public void SaveTypesExposeOnlyPublicJsonUtilityFields()
        {
            Assert.That(Attribute.IsDefined(typeof(FarmWorldSaveData), typeof(SerializableAttribute)), Is.True);
            CheckJsonUtilityType(typeof(FarmWorldSaveData), new HashSet<Type>());
        }

        [Test]
        public void AdvanceToOverTheWholeWorldAllocatesNothing()
        {
            var catalog = Catalog();
            var world = new FarmWorld(catalog, 42);
            for (var i = 0; i < 50; i++)
            {
                var plotId = (long)i;
                world.OnStructurePlaced(plotId, FarmStructureDefs.FarmPlot, string.Empty, 0d);
                world.Field.Plant(plotId, Crop(catalog, i % 2 == 0 ? "potato" : "corn"), 0d);
                world.Field.Water(plotId, 0d);
                world.OnStructurePlaced(1000L + i, FarmStructureDefs.RainBarrel, string.Empty, 0d);
                world.OnStructurePlaced(2000L + i, FarmStructureDefs.RainTank, "house", 0d);
            }

            world.OnStructurePlaced(3000L, FarmStructureDefs.Generator, "house", 0d);
            world.Generator.AddFuel("house", 1000);
            world.AdvanceTo(1d, 0.5f);

            var before = GC.GetAllocatedBytesForCurrentThread();
            world.AdvanceTo(2d, 0.5f);
            var after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(after - before, Is.EqualTo(0));
        }

        private static void CheckJsonUtilityType(Type type, HashSet<Type> visited)
        {
            if (!visited.Add(type) || type.IsPrimitive || type == typeof(string) || type.IsEnum)
            {
                return;
            }

            if (type.IsArray)
            {
                CheckJsonUtilityType(type.GetElementType(), visited);
                return;
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                CheckJsonUtilityType(type.GetGenericArguments()[0], visited);
                return;
            }

            Assert.That(typeof(IDictionary).IsAssignableFrom(type), Is.False, type.FullName + " is a dictionary");
            Assert.That(
                Attribute.IsDefined(type, typeof(SerializableAttribute)),
                Is.True,
                type.FullName + " is not [Serializable]");
            Assert.That(
                type.GetFields(BindingFlags.NonPublic | BindingFlags.Instance),
                Is.Empty,
                type.FullName + " has non-public instance fields");

            var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);
            Assert.That(fields.Length, Is.GreaterThan(0), type.FullName + " has no public instance fields");
            for (var i = 0; i < fields.Length; i++)
            {
                CheckJsonUtilityType(fields[i].FieldType, visited);
            }
        }

        private static CropCatalog Catalog()
        {
            var errors = new List<string>();
            var catalog = CropCatalog.Parse(File.ReadAllText(TestPaths.CropsJsonPath), errors);
            Assert.That(errors, Is.Empty);
            return catalog;
        }

        private static CropDef Crop(CropCatalog catalog, string cropId)
        {
            CropDef def;
            Assert.That(catalog.TryGet(cropId, out def), Is.True, "missing crop " + cropId);
            return def;
        }
    }
}
