// Work-point tests (PLAN §6.1/§6.2): the builder stands on the footprint ring 0.6 m outside and the
// point never collapses onto the piece centre, including for a yawed piece.
using NUnit.Framework;
using Zombera.Building;
using Zombera.Jobs;

namespace Zombera.Tests.Building
{
    public sealed class ConstructionWorkPointTests
    {
        private static readonly Vec3 Centre = new(10f, 0f, 20f);

        [Test]
        public void ArrivalRadiusIsHalfTheLongestSidePlusTheOffset()
        {
            var wall = BuildCatalog.Get("wall");
            Assert.That(ConstructionWorkPoint.Radius(wall), Is.EqualTo(2.1f).Within(1e-4f));
        }

        [Test]
        public void PointIsOnTheRingOutsideTheFootprintNotTheCentre()
        {
            var wall = BuildCatalog.Get("wall");
            var point = ConstructionWorkPoint.NearestRingPoint(wall, Centre, 0f, new JobVec2(12.5f, 20f));

            Assert.That(point.X, Is.EqualTo(12.1f).Within(1e-4f));
            Assert.That(point.Z, Is.EqualTo(20f).Within(1e-4f));
            Assert.That(point.X - Centre.X, Is.GreaterThan(1.5f), "0.6 m outside the 3 m footprint");
        }

        [Test]
        public void WorkerAtTheCentreIsPushedToTheNearestFace()
        {
            var wall = BuildCatalog.Get("wall");
            var point = ConstructionWorkPoint.NearestRingPoint(wall, Centre, 0f, new JobVec2(Centre.X, Centre.Z));

            var offset = point.Distance(new JobVec2(Centre.X, Centre.Z));
            Assert.That(offset, Is.GreaterThan(ConstructionWorkPoint.OutsideOffsetMeters));
            Assert.That(point.Z, Is.EqualTo(Centre.Z + 0.725f).Within(1e-4f));
        }

        [Test]
        public void YawedPieceUsesItsRotatedRing()
        {
            var wall = BuildCatalog.Get("wall");
            var point = ConstructionWorkPoint.NearestRingPoint(wall, Centre, 90f, new JobVec2(10f, 120f));

            // At yaw 90 the wall's long axis is world Z, so the long face is 0.6 m outside z = 20.
            Assert.That(point.X, Is.EqualTo(10f).Within(1e-3f));
            Assert.That(point.Z, Is.EqualTo(22.1f).Within(1e-3f));
        }
    }
}
