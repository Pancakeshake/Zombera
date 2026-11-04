// Tests: shut-off day, generator fuel maths and the pump seam the water network draws through.
using NUnit.Framework;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class WaterPumpTests
    {
        [Test]
        public void ShutoffDayIsDeterministicInRangeAndEvenlySpread()
        {
            var counts = new int[ShutoffRules.MaxDay + 1];
            for (var seed = 0; seed < 1000; seed++)
            {
                var day = ShutoffRules.DayFor(seed);
                Assert.That(day, Is.GreaterThanOrEqualTo(ShutoffRules.MinDay), "seed " + seed);
                Assert.That(day, Is.LessThanOrEqualTo(ShutoffRules.MaxDay), "seed " + seed);
                Assert.That(ShutoffRules.DayFor(seed), Is.EqualTo(day), "seed " + seed);
                counts[day]++;
            }

            var mean = 1000f / (ShutoffRules.MaxDay - ShutoffRules.MinDay + 1);
            for (var day = ShutoffRules.MinDay; day <= ShutoffRules.MaxDay; day++)
            {
                Assert.That(counts[day], Is.GreaterThan(0), "day " + day);
                Assert.That(counts[day], Is.LessThanOrEqualTo(mean * 3f), "day " + day);
            }
        }

        [Test]
        public void IsOffAndIsSputteringAroundTheShutoffDay()
        {
            Assert.That(ShutoffRules.IsOff(9, 10), Is.False);
            Assert.That(ShutoffRules.IsOff(10, 10), Is.True);
            Assert.That(ShutoffRules.IsOff(11, 10), Is.True);
            Assert.That(ShutoffRules.IsSputtering(9, 10), Is.True);
            Assert.That(ShutoffRules.IsSputtering(10, 10), Is.False);
            Assert.That(ShutoffRules.IsSputtering(8, 10), Is.False);
        }

        [Test]
        public void SavedShutoffDayWinsEvenOutsideTheCurrentRange()
        {
            var saved = new WaterSaveData { hasShutoffDay = true, shutoffDay = 3 };
            Assert.That(WaterSaveData.ResolveShutoffDay(saved, 1234), Is.EqualTo(3));

            var noFlag = new WaterSaveData { hasShutoffDay = false, shutoffDay = 3 };
            Assert.That(
                WaterSaveData.ResolveShutoffDay(noFlag, 1234),
                Is.EqualTo(ShutoffRules.DayFor(1234)));

            Assert.That(
                WaterSaveData.ResolveShutoffDay(null, 1234),
                Is.EqualTo(ShutoffRules.DayFor(1234)));
        }

        [Test]
        public void FuelMathsUsesFiftyLitresPerUnit()
        {
            var pump = new GeneratorFuelPump();
            pump.AddFuel("a", 2);

            Assert.That(pump.FuelOf("a"), Is.EqualTo(2f).Within(0.0001f));
            Assert.That(pump.TryPump("a", 75f), Is.True);
            Assert.That(pump.FuelOf("a"), Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(pump.TryPump("a", 30f), Is.False);
            Assert.That(pump.FuelOf("a"), Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(pump.TryPump("a", 25f), Is.True);
            Assert.That(pump.FuelOf("a"), Is.EqualTo(0f).Within(0.0001f));
            Assert.That(GeneratorFuelPump.LitresPerFuel, Is.EqualTo(50f));
        }

        [Test]
        public void PumpRanFiresOncePerSuccessfulPump()
        {
            var pump = new GeneratorFuelPump();
            pump.AddFuel("a", 1);
            var houses = string.Empty;
            var litres = 0f;
            var calls = 0;
            pump.PumpRan += (houseKey, amount) =>
            {
                calls++;
                houses = houseKey;
                litres = amount;
            };

            Assert.That(pump.TryPump("a", 10f), Is.True);
            Assert.That(pump.TryPump("a", 100f), Is.False);

            Assert.That(calls, Is.EqualTo(1));
            Assert.That(houses, Is.EqualTo("a"));
            Assert.That(litres, Is.EqualTo(10f).Within(0.0001f));
        }

        [Test]
        public void PumpRefusesAnotherHouseAndKeepsItsOwnFuel()
        {
            var pump = new GeneratorFuelPump();
            pump.AddFuel("a", 1);

            Assert.That(pump.TryPump("b", 10f), Is.False);
            Assert.That(pump.FuelOf("a"), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(pump.FuelOf("b"), Is.EqualTo(0f));
        }

        [Test]
        public void ThePumpSeamIsTheOnlyRouteToFuel()
        {
            var fake = new FakePump { Result = true };
            var network = new WaterNetwork(fake);
            network.AddGenerator(1L, "house_a");
            network.AddTank(2L, "house_a", 20f);
            network.AdvanceTo(2d, 1f);

            Assert.That(network.TryDrawTap("house_a", 10f, 12, 10), Is.EqualTo(TapResult.Flowed));
            Assert.That(fake.Calls, Is.EqualTo(1));
            Assert.That(fake.LastHouse, Is.EqualTo("house_a"));
            Assert.That(fake.LastLitres, Is.EqualTo(10f).Within(0.0001f));
            Assert.That(network.WaterOf(2L), Is.EqualTo(10f).Within(0.001f));

            fake.Result = false;
            Assert.That(network.TryDrawTap("house_a", 10f, 12, 10), Is.EqualTo(TapResult.NoPower));
            Assert.That(fake.Calls, Is.EqualTo(2));
            Assert.That(network.WaterOf(2L), Is.EqualTo(10f).Within(0.001f));
        }

        [Test]
        public void FuelSaveRoundTripsByHouse()
        {
            var pump = new GeneratorFuelPump();
            pump.AddFuel("a", 3);
            pump.AddFuel("b", 1);
            pump.TryPump("a", 50f);

            var rows = pump.ToSave();
            var restored = new GeneratorFuelPump();
            restored.Restore(rows);

            Assert.That(restored.FuelOf("a"), Is.EqualTo(2f).Within(0.0001f));
            Assert.That(restored.FuelOf("b"), Is.EqualTo(1f).Within(0.0001f));
        }

        private sealed class FakePump : IWaterPumpPower
        {
            public bool Result;

            public int Calls;

            public string LastHouse;

            public float LastLitres;

            public bool TryPump(string houseKey, float litres)
            {
                Calls++;
                LastHouse = houseKey;
                LastLitres = litres;
                return Result;
            }
        }
    }
}
