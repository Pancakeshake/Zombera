using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The police prefab's exclusion from ambient traffic, and the catalog-or-Sedan choice for directed
    ///     Police. The index rule is asserted through the pure simulation (the same code the offline simulator
    ///     runs); the policy/catalog and wheel-name checks need the Unity assembly, so they are Editor-only.
    /// </summary>
    [TestFixture]
    public sealed class TrafficPolicePrefabTests
    {
        [Test]
        public void AmbientSpawnsNeverUseTheIndexReservedForThePolicePrefab()
        {
            const int ambientPrefabs = 3;
            const int policePrefabIndex = ambientPrefabs;

            var roads = new List<RoadPolyline>
            {
                new()
                {
                    id = 1,
                    roadClass = RoadClass.Local,
                    widthMeters = 10f,
                    pointsXZ = new List<Vector2> { new(-200f, 0f), new(200f, 0f) }
                }
            };
            var graph = TrafficLaneGraphBuilder.Build(roads, new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                LeftHandTraffic = true
            });

            var simulation = new TrafficSimulation(graph, roads, new TrafficSimulationSettings
            {
                MaxActiveCars = 4,
                SpawnIntervalSeconds = 0.05f,
                SpawnRingInnerMeters = 20f,
                SpawnRingOuterMeters = 80f,
                DespawnSoftRadiusMeters = 120f,
                DespawnHardRadiusMeters = 200f,
                SpawnAttemptsPerInterval = 8,
                // The traffic system passes the AMBIENT count here, so the police index is out of range.
                PrefabCount = ambientPrefabs,
                Motion = new TrafficMotionSettings()
            }, 17);

            var indices = new List<int>();
            for (var tick = 0; tick < 300; tick++)
            {
                simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);
                var spawned = simulation.SpawnedThisStep;
                for (var i = 0; i < spawned.Count; i++) indices.Add(spawned[i].PrefabIndex);
            }

            Assert.That(indices, Is.Not.Empty, "the fixture must spawn at least one ambient car");
            foreach (var index in indices)
            {
                Assert.That(index, Is.LessThan(policePrefabIndex),
                    "ambient traffic must never pick the index reserved for the police prefab");
                Assert.That(index, Is.InRange(0, ambientPrefabs - 1));
            }
        }

#if UNITY_EDITOR
        [Test]
        public void DirectedPoliceUsesTheCatalogIndexWithNoBodyTint()
        {
            const int catalogPoliceIndex = 5;
            Assert.AreEqual(catalogPoliceIndex,
                TrafficPrefabPolicy.ResolveDirectedPrefabIndex(VehicleKind.Police, catalogPoliceIndex, 0));
            Assert.IsFalse(TrafficPrefabPolicy.ShouldTintDirectedBody(VehicleKind.Police, catalogPoliceIndex),
                "the real police model must not be painted with the Sedan stand-in tint");
        }

        [Test]
        public void DirectedPoliceFallsBackToTheTintedSedanWhenTheCatalogIsMissing()
        {
            const int noPolicePrefab = -1;
            Assert.AreEqual(0,
                TrafficPrefabPolicy.ResolveDirectedPrefabIndex(VehicleKind.Police, noPolicePrefab, 0));
            Assert.IsTrue(TrafficPrefabPolicy.ShouldTintDirectedBody(VehicleKind.Police, noPolicePrefab),
                "the fallback is a Sedan and still needs the police tint");
        }

        [Test]
        public void ArmedResponseKeepsTheSedanAndItsTintEvenWhenTheCatalogExists()
        {
            Assert.AreEqual(0,
                TrafficPrefabPolicy.ResolveDirectedPrefabIndex(VehicleKind.ArmedResponse, 5, 0));
            Assert.IsTrue(TrafficPrefabPolicy.ShouldTintDirectedBody(VehicleKind.ArmedResponse, 5));
        }

        [Test]
        public void AmbientIndexResolutionStaysInsideTheParkedCarRange()
        {
            for (var requested = -1; requested <= 10; requested++)
            {
                var resolved = TrafficPrefabPolicy.ResolveAmbientPrefabIndex(requested, 3);
                Assert.That(resolved, Is.InRange(0, 2));
            }

            Assert.AreEqual(-1, TrafficPrefabPolicy.ResolveAmbientPrefabIndex(0, 0));
        }

        [Test]
        public void PoolVariantSeparatesTintedAndUntintedBodies()
        {
            Assert.AreNotEqual(TrafficPrefabPolicy.PoolVariant(VehicleKind.Civilian),
                TrafficPrefabPolicy.PoolVariant(VehicleKind.Police));
            Assert.AreNotEqual(TrafficPrefabPolicy.PoolVariant(VehicleKind.Police),
                TrafficPrefabPolicy.PoolVariant(VehicleKind.ArmedResponse));
        }

        [Test]
        public void CatalogExposesTheAssignedPolicePrefab()
        {
            var catalog = ScriptableObject.CreateInstance<TrafficVehicleCatalog>();
            var prefab = new GameObject("Police_Interceptor");
            try
            {
                Assert.IsFalse(catalog.HasPoliceCarPrefab);
                catalog.SetPoliceCarPrefab(prefab);
                Assert.IsTrue(catalog.HasPoliceCarPrefab);
                Assert.AreSame(prefab, catalog.PoliceCarPrefab);
            }
            finally
            {
                Object.DestroyImmediate(prefab);
                Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public void WheelBindingMatchesThePoliceWheelNamesBySuffix()
        {
            var root = new GameObject("Police_Interceptor");
            var lod0 = new GameObject("LOD0");
            lod0.transform.SetParent(root.transform, false);
            var suffixes = new[] { "FL", "FR", "RL", "RR" };
            foreach (var suffix in suffixes)
            {
                var wheel = new GameObject("Police_Interceptor_Wheel_" + suffix);
                wheel.transform.SetParent(lod0.transform, false);
            }

            try
            {
                var visual = root.AddComponent<TrafficCarVisual>();
                visual.Bind();
                Assert.AreEqual(4, visual.WheelCount,
                    "wheel spin must bind suffix-based wheel names, not the Sedan's full names");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
#endif
    }
}
