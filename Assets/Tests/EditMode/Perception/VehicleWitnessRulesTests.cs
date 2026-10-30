// Vehicle perception core: theft and civilian run-over classification, append-only kind values, the engine noise
// radius and the vehicle witness key.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class VehicleWitnessRulesTests
    {
        [Test]
        public void TryTheftKindRejectsADriverlessVehicle()
        {
            Assert.That(VehicleWitnessRules.TryTheftKind(false, true, false, out var kind), Is.False);
            Assert.That(kind, Is.EqualTo(WitnessKind.Theft));
        }

        [Test]
        public void TryTheftKindRejectsAnOwnedVehicle()
        {
            Assert.That(VehicleWitnessRules.TryTheftKind(true, false, true, out var kind), Is.False);
            Assert.That(kind, Is.EqualTo(WitnessKind.Theft));
        }

        [Test]
        public void TryTheftKindReportsACivilianHotwireAsVehicleTheft()
        {
            Assert.That(VehicleWitnessRules.TryTheftKind(true, true, false, out var kind), Is.True);
            Assert.That(kind, Is.EqualTo(WitnessKind.VehicleTheft));
        }

        [Test]
        public void TryTheftKindReportsACarjackedPoliceVehicleAsPoliceVehicleTheft()
        {
            Assert.That(VehicleWitnessRules.TryTheftKind(true, true, true, out var kind), Is.True);
            Assert.That(kind, Is.EqualTo(WitnessKind.PoliceVehicleTheft));
        }

        [Test]
        public void TryCivilianRunOverKindIgnoresADriverlessCarAndAZombieDriver()
        {
            Assert.That(VehicleWitnessRules.TryCivilianRunOverKind(false, false, true, out var kind), Is.False);
            Assert.That(kind, Is.EqualTo(WitnessKind.Assault));
            Assert.That(VehicleWitnessRules.TryCivilianRunOverKind(true, true, true, out kind), Is.False);
            Assert.That(kind, Is.EqualTo(WitnessKind.Assault));
        }

        [Test]
        public void TryCivilianRunOverKindReportsAKnockdownAsAssault()
        {
            Assert.That(VehicleWitnessRules.TryCivilianRunOverKind(true, false, false, out var kind), Is.True);
            Assert.That(kind, Is.EqualTo(WitnessKind.Assault));
        }

        [Test]
        public void TryCivilianRunOverKindReportsAKillAsMurder()
        {
            Assert.That(VehicleWitnessRules.TryCivilianRunOverKind(true, false, true, out var kind), Is.True);
            Assert.That(kind, Is.EqualTo(WitnessKind.Murder));
        }

        [Test]
        public void WitnessKindValuesStayAppendOnly()
        {
            Assert.That((int)WitnessKind.Murder, Is.EqualTo(8));
            Assert.That((int)WitnessKind.VehicleTheft, Is.EqualTo(9));
            Assert.That((int)WitnessKind.PoliceVehicleTheft, Is.EqualTo(10));
        }

        [Test]
        public void EngineNoiseKindAndDefaultRadiusAreWired()
        {
            Assert.That((int)NoiseKind.Engine, Is.EqualTo(9));
            Assert.That(NoiseModel.DefaultRadius(NoiseKind.Engine, new PerceptionTuning()), Is.EqualTo(20f));
        }

        [Test]
        public void VehicleKeysUseTheirOwnKindAndNeverCollide()
        {
            Assert.That(PerceptionKeys.Vehicle(7), Is.Not.EqualTo(PerceptionKeys.Unit(7)));
            Assert.That(PerceptionKeys.Vehicle(7), Is.Not.EqualTo(PerceptionKeys.Person(7)));
            Assert.That(PerceptionKeys.Vehicle(7), Is.Not.EqualTo(PerceptionKeys.House(7)));
            Assert.That(PerceptionKeys.Vehicle(7), Is.Not.EqualTo(PerceptionKeys.Vehicle(8)));
        }
    }
}
