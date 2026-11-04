// Tests: tap states, rain fill and caps, bucket draws, tank binding, save round trip and zero allocation.
using System;
using NUnit.Framework;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class WaterNetworkTests
    {
        [Test]
        public void TapFlowsOnMainsAndSpendsNothing()
        {
            var pump = new GeneratorFuelPump();
            var network = new WaterNetwork(pump);
            network.AddBarrel(1L, 200f);
            network.AdvanceTo(10d, 1f);

            Assert.That(network.TryDrawTap("any_house", 500f, 5, 10), Is.EqualTo(TapResult.Flowed));
            Assert.That(network.WaterOf(1L), Is.EqualTo(40f).Within(0.001f));
        }

        [Test]
        public void TapOffWithoutAGeneratorIsNoMains()
        {
            var pump = new GeneratorFuelPump();
            pump.AddFuel("house_a", 5);
            var network = new WaterNetwork(pump);
            network.AddTank(1L, "house_a", 100f);
            network.AdvanceTo(5d, 1f);

            Assert.That(network.TryDrawTap("house_a", 10f, 12, 10), Is.EqualTo(TapResult.NoMains));
            Assert.That(network.WaterOf(1L), Is.EqualTo(100f).Within(0.001f));
            Assert.That(pump.FuelOf("house_a"), Is.EqualTo(5f).Within(0.0001f));
        }

        [Test]
        public void TapWithAGeneratorAndNoTankIsNoTank()
        {
            var pump = new GeneratorFuelPump();
            pump.AddFuel("house_a", 5);
            var network = new WaterNetwork(pump);
            network.AddGenerator(1L, "house_a");

            Assert.That(network.TryDrawTap("house_a", 10f, 12, 10), Is.EqualTo(TapResult.NoTank));
            Assert.That(pump.FuelOf("house_a"), Is.EqualTo(5f).Within(0.0001f));
        }

        [Test]
        public void TapWithADryTankIsTankEmptyAndKeepsFuel()
        {
            var pump = new GeneratorFuelPump();
            pump.AddFuel("house_a", 1);
            var network = new WaterNetwork(pump);
            network.AddGenerator(1L, "house_a");
            network.AddTank(2L, "house_a", 100f);
            network.AdvanceTo(1d, 1f);

            Assert.That(network.TryDrawTap("house_a", 50f, 12, 10), Is.EqualTo(TapResult.TankEmpty));
            Assert.That(network.WaterOf(2L), Is.EqualTo(20f).Within(0.001f));
            Assert.That(pump.FuelOf("house_a"), Is.EqualTo(1f).Within(0.0001f));
        }

        [Test]
        public void TapWithAFullTankAndFuelFlowsAndSpendsBoth()
        {
            var pump = new GeneratorFuelPump();
            pump.AddFuel("house_a", 1);
            var network = new WaterNetwork(pump);
            network.AddGenerator(1L, "house_a");
            network.AddTank(2L, "house_a", 100f);
            network.AdvanceTo(5d, 1f);

            Assert.That(network.TryDrawTap("house_a", 50f, 12, 10), Is.EqualTo(TapResult.Flowed));
            Assert.That(network.WaterOf(2L), Is.EqualTo(50f).Within(0.001f));
            Assert.That(pump.FuelOf("house_a"), Is.EqualTo(0f).Within(0.0001f));
        }

        [Test]
        public void FailedDrawSpendsNeitherFuelNorWater()
        {
            var pump = new GeneratorFuelPump();
            pump.AddFuel("house_a", 2);
            var network = new WaterNetwork(pump);
            network.AddGenerator(1L, "house_a");
            network.AddTank(2L, "house_a", 100f);
            network.AdvanceTo(5d, 1f);

            Assert.That(network.TryDrawTap("house_a", 101f, 12, 10), Is.EqualTo(TapResult.TankEmpty));
            Assert.That(network.WaterOf(2L), Is.EqualTo(100f).Within(0.001f));
            Assert.That(pump.FuelOf("house_a"), Is.EqualTo(2f).Within(0.0001f));
        }

        [Test]
        public void RainFillsBarrelsAndTanksAndCaps()
        {
            var network = new WaterNetwork(null);
            network.AddBarrel(1L, 200f);
            network.AddTank(2L, "h", 30f);

            network.AdvanceTo(1d, 1f);
            Assert.That(network.WaterOf(1L), Is.EqualTo(4f).Within(0.001f));
            Assert.That(network.WaterOf(2L), Is.EqualTo(20f).Within(0.001f));

            network.AdvanceTo(100d, 1f);
            Assert.That(network.WaterOf(1L), Is.EqualTo(200f).Within(0.001f));
            Assert.That(network.WaterOf(2L), Is.EqualTo(30f).Within(0.001f));
        }

        [Test]
        public void OneShotJumpEqualsHourSteps()
        {
            var jump = new WaterNetwork(null);
            jump.AddBarrel(1L, 500f);
            jump.AddTank(2L, "h", 5000f);
            jump.AdvanceTo(168d, 0.5f);

            var steps = new WaterNetwork(null);
            steps.AddBarrel(1L, 500f);
            steps.AddTank(2L, "h", 5000f);
            for (var hour = 1; hour <= 168; hour++)
            {
                steps.AdvanceTo(hour, 0.5f);
            }

            Assert.That(jump.WaterOf(1L), Is.EqualTo(steps.WaterOf(1L)).Within(0.01f));
            Assert.That(jump.WaterOf(2L), Is.EqualTo(steps.WaterOf(2L)).Within(0.01f));
            Assert.That(jump.WaterOf(2L), Is.EqualTo(1680f).Within(0.01f));
        }

        [Test]
        public void BackwardClockDoesNotFill()
        {
            var network = new WaterNetwork(null);
            network.AddBarrel(1L, 500f);
            network.AdvanceTo(10d, 1f);
            var before = network.WaterOf(1L);

            network.AdvanceTo(5d, 1f);

            Assert.That(network.WaterOf(1L), Is.EqualTo(before).Within(0.001f));
        }

        [Test]
        public void BucketWorksWithNoGenerator()
        {
            var network = new WaterNetwork(null);
            network.AddBarrel(1L, 200f);
            network.AddTank(2L, "h", 100f);
            network.AdvanceTo(10d, 1f);

            Assert.That(network.TryDrawBucket(1L, 15f), Is.True);
            Assert.That(network.WaterOf(1L), Is.EqualTo(25f).Within(0.001f));
            Assert.That(network.TryDrawBucket(2L, 60f), Is.True);
            Assert.That(network.WaterOf(2L), Is.EqualTo(40f).Within(0.001f));
            Assert.That(network.TryDrawBucket(2L, 41f), Is.False);
            Assert.That(network.WaterOf(2L), Is.EqualTo(40f).Within(0.001f));
            Assert.That(network.TryDrawTap("h", 1f, 12, 10), Is.EqualTo(TapResult.NoMains));
        }

        [Test]
        public void TankBindsToOnlyItsOwnHouse()
        {
            var pump = new GeneratorFuelPump();
            pump.AddFuel("a", 5);
            pump.AddFuel("b", 5);
            var network = new WaterNetwork(pump);
            network.AddGenerator(9L, "a");
            network.AddGenerator(10L, "b");
            network.AddTank(5L, "a", 100f);
            network.AdvanceTo(5d, 1f);

            Assert.That(network.TryDrawTap("b", 10f, 12, 10), Is.EqualTo(TapResult.NoTank));
            Assert.That(network.WaterOf(5L), Is.EqualTo(100f).Within(0.001f));

            Assert.That(network.TryDrawTap("a", 10f, 12, 10), Is.EqualTo(TapResult.Flowed));
            Assert.That(network.WaterOf(5L), Is.EqualTo(90f).Within(0.001f));
            Assert.That(pump.FuelOf("a"), Is.EqualTo(4.8f).Within(0.0001f));
            Assert.That(pump.FuelOf("b"), Is.EqualTo(5f).Within(0.0001f));
        }

        [Test]
        public void WaterSaveRoundTrip()
        {
            var pump = new GeneratorFuelPump();
            var network = new WaterNetwork(pump);
            network.AddBarrel(1L, 200f);
            network.AddTank(2L, "house_a", 500f);
            network.AddGenerator(3L, "house_a");
            network.AdvanceTo(2d, 1f);
            pump.AddFuel("house_a", 3);

            var save = new WaterSaveData
            {
                hasShutoffDay = true,
                shutoffDay = 17,
                levels = network.ToSaveLevels(),
                fuel = pump.ToSave()
            };

            var restoredPump = new GeneratorFuelPump();
            var restored = new WaterNetwork(restoredPump);
            restored.AddBarrel(1L, 200f);
            restored.AddTank(2L, "house_a", 500f);
            restored.AddGenerator(3L, "house_a");
            restored.RestoreLevels(save.levels);
            restoredPump.Restore(save.fuel);

            Assert.That(restored.WaterOf(1L), Is.EqualTo(8f).Within(0.001f));
            Assert.That(restored.WaterOf(2L), Is.EqualTo(40f).Within(0.001f));
            Assert.That(restoredPump.FuelOf("house_a"), Is.EqualTo(3f).Within(0.0001f));
            Assert.That(WaterSaveData.ResolveShutoffDay(save, 999), Is.EqualTo(17));
            Assert.That(restored.TryDrawTap("house_a", 10f, 17, 17), Is.EqualTo(TapResult.Flowed));
        }

        [Test]
        public void AdvanceToOverOneHundredVesselsAllocatesNothing()
        {
            var network = new WaterNetwork(new GeneratorFuelPump());
            for (var i = 0; i < 100; i++)
            {
                network.AddBarrel(i);
                network.AddTank(1000L + i, "house", 500f);
            }

            network.AdvanceTo(1d, 0.5f);
            var before = GC.GetAllocatedBytesForCurrentThread();
            network.AdvanceTo(2d, 0.5f);
            var after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(after - before, Is.EqualTo(0));
            Assert.That(network.WaterOf(0L), Is.EqualTo(4f).Within(0.001f));
            Assert.That(network.WaterOf(1000L), Is.EqualTo(20f).Within(0.001f));
        }
    }
}
