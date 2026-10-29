using NUnit.Framework;
using UnityEngine;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>Pure spawn-budget rules: outbreak thinning, the 60-160 m ring and view-safe returns.</summary>
    [TestFixture]
    public sealed class TrafficSpawnPolicyTests
    {
        [Test]
        public void TargetCount_ScalesWithOutbreakProgress_AndRoundsDown()
        {
            Assert.AreEqual(40, TrafficSpawnPolicy.ResolveTargetCount(40, 0f));
            Assert.AreEqual(20, TrafficSpawnPolicy.ResolveTargetCount(40, 0.5f));
            Assert.AreEqual(0, TrafficSpawnPolicy.ResolveTargetCount(40, 1f));

            Assert.AreEqual(36, TrafficSpawnPolicy.ResolveTargetCount(40, 0.1f), "must round down");
            Assert.AreEqual(40, TrafficSpawnPolicy.ResolveTargetCount(40, -1f));
            Assert.AreEqual(0, TrafficSpawnPolicy.ResolveTargetCount(40, 2f));
            Assert.AreEqual(0, TrafficSpawnPolicy.ResolveTargetCount(40, float.NaN));
            Assert.AreEqual(0, TrafficSpawnPolicy.ResolveTargetCount(0, 0f));
        }

        [Test]
        public void DefaultCapIsForty()
        {
            Assert.AreEqual(40, new TrafficSimulationSettings().MaxActiveCars,
                "the sim and TrafficSystem serialized field must agree on the default cap");
        }

        [Test]
        public void SpawnRing_IsInclusiveAtBothEdges()
        {
            Assert.IsFalse(TrafficSpawnPolicy.IsInsideSpawnRing(59.9f, 60f, 160f));
            Assert.IsTrue(TrafficSpawnPolicy.IsInsideSpawnRing(60f, 60f, 160f));
            Assert.IsTrue(TrafficSpawnPolicy.IsInsideSpawnRing(100f, 60f, 160f));
            Assert.IsTrue(TrafficSpawnPolicy.IsInsideSpawnRing(160f, 60f, 160f));
            Assert.IsFalse(TrafficSpawnPolicy.IsInsideSpawnRing(160.1f, 60f, 160f));
        }

        [Test]
        public void Despawn_OnlyPoppingOutOverBudgetCarsBeyondTheSoftRadius()
        {
            // Inside the soft radius nothing is returned, even when the budget says there are too many.
            Assert.IsFalse(TrafficSpawnPolicy.ShouldDespawn(119f, true, 120f, 200f));
            // Beyond the soft radius an over-budget car returns.
            Assert.IsTrue(TrafficSpawnPolicy.ShouldDespawn(120f, true, 120f, 200f));
            // At or under budget the soft radius does not apply.
            Assert.IsFalse(TrafficSpawnPolicy.ShouldDespawn(150f, false, 120f, 200f));
            // The hard radius always applies.
            Assert.IsTrue(TrafficSpawnPolicy.ShouldDespawn(200f, false, 120f, 200f));
        }

        [Test]
        public void IsClearOfOtherCars_RejectsACandidateOnTopOfAnExistingCar()
        {
            var others = new[]
            {
                new Vector3(10f, 0f, 0f),
                new Vector3(0f, 0f, 40f)
            };

            Assert.IsFalse(TrafficSpawnPolicy.IsClearOfOtherCars(new Vector3(10f, 0f, 4f), others, 2, 8f));
            Assert.IsTrue(TrafficSpawnPolicy.IsClearOfOtherCars(new Vector3(10f, 0f, 8.5f), others, 2, 8f));
            Assert.IsTrue(TrafficSpawnPolicy.IsClearOfOtherCars(new Vector3(0f, 0f, 0f), others, 0, 8f));
        }

        [Test]
        public void HorizontalDistance_IgnoresY()
        {
            Assert.AreEqual(5f, TrafficSpawnPolicy.HorizontalDistance(
                new Vector3(3f, 100f, 0f), new Vector3(0f, -50f, 4f)), 0.001f);
        }
    }
}
