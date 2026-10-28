using NUnit.Framework;
using UnityEngine;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Pure bike-rider rules: which prefabs carry a rider, the bike-local anchor math, the deterministic
    ///     body choice and the cull threshold. No scene, no catalog.
    /// </summary>
    [TestFixture]
    public sealed class TrafficRiderPolicyTests
    {
        [Test]
        public void DefaultPolicy_RidesHarley_NotASedan()
        {
            var policy = new TrafficRiderPolicy();

            Assert.IsTrue(policy.CarriesRider("Harley"));
            Assert.IsTrue(policy.CarriesRider("Harley_Traffic"), "the pooled instance appends _Traffic");
            Assert.IsFalse(policy.CarriesRider("Sedan"));
            Assert.IsFalse(policy.CarriesRider(string.Empty));
            Assert.IsFalse(policy.CarriesRider(null));
        }

        [Test]
        public void Policy_PrefabFragmentList_IsConfigurableAndCaseInsensitive()
        {
            var policy = new TrafficRiderPolicy(new[] { "Jeep" });

            Assert.IsTrue(policy.CarriesRider("Black_Jeep"));
            Assert.IsTrue(policy.CarriesRider("black_jeep_traffic"));
            Assert.IsFalse(policy.CarriesRider("Harley"));
            Assert.IsFalse(policy.CarriesRider("Sedan"));
        }

        [Test]
        public void Anchors_DefaultOffsets_SitOnTheResearchPose()
        {
            var policy = new TrafficRiderPolicy();
            var anchors = policy.ResolveAnchors(TrafficBikeBounds.Default);

            AssertVector(new Vector3(0f, 0.70f, -0.55f), anchors.Seat);
            AssertVector(new Vector3(0.33f, 0.95f, 0.62f), anchors.RightBar);
            AssertVector(new Vector3(-0.33f, 0.95f, 0.62f), anchors.LeftBar);
            AssertVector(new Vector3(0.22f, 0.35f, 0.05f), anchors.RightPeg);
            AssertVector(new Vector3(-0.22f, 0.35f, 0.05f), anchors.LeftPeg);
        }

        [Test]
        public void Anchors_SeatStaysBehindTheBarsByAtLeastPointNineMeters()
        {
            var policy = new TrafficRiderPolicy();
            var anchors = policy.ResolveAnchors(TrafficBikeBounds.Default);

            // A 2.39 m bike clamps the seat to ±1.195 m, so the −0.55 m default passes through intact.
            AssertVector(new Vector3(0f, 0.70f, -0.55f), policy.SeatOffset);
            Assert.GreaterOrEqual(anchors.RightBar.z - anchors.Seat.z, 0.9f,
                "the rider must sit behind the bars, not over the fuel tank");
        }

        [Test]
        public void Anchors_AreClampedInsideASmallerBike()
        {
            var policy = new TrafficRiderPolicy();
            var anchors = policy.ResolveAnchors(new TrafficBikeBounds(2f, 0.4f, 0.6f));

            AssertVector(new Vector3(0f, 0.60f, -0.55f), anchors.Seat);
            AssertVector(new Vector3(0.20f, 0.60f, 0.62f), anchors.RightBar);
            AssertVector(new Vector3(-0.20f, 0.60f, 0.62f), anchors.LeftBar);
            AssertVector(new Vector3(0.20f, 0.35f, 0.05f), anchors.RightPeg);
        }

        [Test]
        public void BodyChoice_IsDeterministicAndInRange()
        {
            var policy = new TrafficRiderPolicy();

            Assert.AreEqual(1, policy.ResolveBodyIndex(5, 4));
            Assert.AreEqual(1, policy.ResolveBodyIndex(5, 4), "the same car id must keep the same body");
            Assert.AreEqual(3, policy.ResolveBodyIndex(-1, 4), "negative ids still map into range");
            Assert.AreEqual(2, policy.ResolveBodyIndex(9, 4, 2), "an explicit body index wins");
            Assert.AreEqual(1, policy.ResolveBodyIndex(9, 4, 7), "an invalid explicit index falls back");
            Assert.AreEqual(-1, policy.ResolveBodyIndex(3, 0), "no catalog, no body");
        }

        [Test]
        public void Cull_ThresholdIsExclusiveAtTheConfiguredDistance()
        {
            var policy = new TrafficRiderPolicy();

            Assert.IsFalse(policy.IsBeyondCullDistance(99.99f));
            Assert.IsFalse(policy.IsBeyondCullDistance(100f), "the edge itself stays visible");
            Assert.IsTrue(policy.IsBeyondCullDistance(100.01f));
            Assert.IsFalse(policy.ShouldShowRider(20f, false), "an inactive bike never draws its rider");
            Assert.IsTrue(policy.ShouldShowRider(20f, true));

            policy.CullDistanceMeters = 50f;
            Assert.IsTrue(policy.IsBeyondCullDistance(50.01f));
        }

        private static void AssertVector(Vector3 expected, Vector3 actual)
        {
            Assert.AreEqual(expected.x, actual.x, 0.0001f);
            Assert.AreEqual(expected.y, actual.y, 0.0001f);
            Assert.AreEqual(expected.z, actual.z, 0.0001f);
        }
    }
}
