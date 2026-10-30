// VehicleModelResolver tests: LOD0 child names resolve to presets, and bike/police flags are case-insensitive.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleModelResolverTests
    {
        [Test]
        public void LodNames_ResolveToTheirPreset()
        {
            Assert.That(VehicleModelResolver.ResolveTuning("Sedan_LOD0").MaxForwardSpeed, Is.EqualTo(28f));
            Assert.That(VehicleModelResolver.ResolveTuning("White_Jeep_LOD0").MaxForwardSpeed, Is.EqualTo(25f));
            Assert.That(VehicleModelResolver.ResolveTuning("White_Ute_LOD0").MaxForwardSpeed, Is.EqualTo(24f));
            Assert.That(VehicleModelResolver.ResolveTuning("Police_Interceptor_LOD0").MaxForwardSpeed, Is.EqualTo(36f));
        }

        [Test]
        public void UnknownAndEmptyNames_FallBackToTheSedan()
        {
            Assert.That(VehicleModelResolver.ResolveTuning("ParkedCar_D3_7").MaxForwardSpeed, Is.EqualTo(28f));
            Assert.That(VehicleModelResolver.ResolveTuning(null).MaxForwardSpeed, Is.EqualTo(28f));
            Assert.That(VehicleModelResolver.ResolveTuning(string.Empty).MaxForwardSpeed, Is.EqualTo(28f));
        }

        [Test]
        public void TruckName_ResolvesToTheUte()
        {
            Assert.That(VehicleModelResolver.ResolveTuning("ParkedCar_Truck_Baked").MaxForwardSpeed, Is.EqualTo(24f));
        }

        [Test]
        public void NamesAreMatchedCaseInsensitively()
        {
            Assert.That(VehicleModelResolver.ResolveTuning("WHITE_JEEP_LOD0").MaxForwardSpeed, Is.EqualTo(25f));
            Assert.That(VehicleModelResolver.IsPolice("police_interceptor_lod0"), Is.True);
        }

        [Test]
        public void BikeNames_AreDetected()
        {
            Assert.That(VehicleModelResolver.IsBike("Harley_LOD0"), Is.True);
            Assert.That(VehicleModelResolver.IsBike("motorcycle"), Is.True);
            Assert.That(VehicleModelResolver.IsBike("Sedan_LOD0"), Is.False);
            Assert.That(VehicleModelResolver.IsBike(null), Is.False);
        }

        [Test]
        public void PoliceNames_AreDetected()
        {
            Assert.That(VehicleModelResolver.IsPolice("Police_Interceptor_LOD0"), Is.True);
            Assert.That(VehicleModelResolver.IsPolice("White_Jeep_LOD0"), Is.False);
            Assert.That(VehicleModelResolver.IsPolice(string.Empty), Is.False);
        }
    }
}
