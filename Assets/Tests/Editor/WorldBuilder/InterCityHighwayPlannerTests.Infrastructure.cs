#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>Soft-cost adapter + infrastructure polyline stitch coverage for highway planner.</summary>
    public sealed partial class InterCityHighwayPlannerTests
    {
        [Test]
        public void Planner_WithFlatCostField_RoutesPreserveWorldPathHighway()
        {
            var settings = ScriptableObject.CreateInstance<RoadNetworkSettings>();
            settings.connectCitiesWithHighways = true;
            settings.fallbackToStraightPathWhenPathfindingFails = false;
            settings.enableTerrainValidatedInfrastructureFallback = false;
            settings.highwayWidth = 12f;
            settings.maxHighwayRoadSlopeDegrees = 45f;
            settings.pathfindingMaxExpandedNodes = 50000;
            settings.highwayPathfindingCellSizeMeters = 50f;

            var siteA = new WorldCitySite
            {
                CenterXZ = new Vector2(200f, 200f),
                HalfWidthMeters = 80f,
                HalfDepthMeters = 80f
            };
            var siteB = new WorldCitySite
            {
                CenterXZ = new Vector2(800f, 200f),
                HalfWidthMeters = 80f,
                HalfDepthMeters = 80f
            };

            var worldField = new FlatTestWorldCostField(
                Rect.MinMaxRect(0f, 0f, 1000f, 400f),
                cellSizeMeters: 25f,
                heightWorldY: 10f);
            var costField = TerrainRoadCostField.FromWorldCostField(worldField);
            Assert.IsNotNull(costField);
            Assert.IsTrue(costField.IsValid);

            var ok = InterCityHighwayPlanner.TryValidateEdge(
                siteA, siteB, settings, costField, terrainQuery: null, landforms: null);
            Assert.IsTrue(ok, "Flat synthetic cost field should route a highway edge.");

            var road = new RoadPolyline
            {
                id = InterCityHighwayPlanner.HighwayIdBase,
                roadClass = RoadClass.Highway,
                widthMeters = settings.highwayWidth,
                preserveWorldPath = true,
                pointsXZ = new List<Vector2> { siteA.CenterXZ, siteB.CenterXZ }
            };
            Assert.IsTrue(road.preserveWorldPath);
            Assert.AreEqual(RoadClass.Highway, road.roadClass);
        }

        [Test]
        public void FromWorldCostField_BakesSoftCostFactorsIntoTraversal()
        {
            var worldField = new FlatTestWorldCostField(
                Rect.MinMaxRect(0f, 0f, 100f, 100f),
                cellSizeMeters: 10f,
                heightWorldY: 5f,
                softAdditive: 12f,
                softMultiplier: 2f);
            var costField = TerrainRoadCostField.FromWorldCostField(worldField);
            Assert.IsNotNull(costField);

            var withSoft = costField.GetTraversalCost(
                1, 1, 2, 1,
                maxSlopeRatio: 10f,
                slopeCostWeight: 0f,
                elevationCostWeight: 0f,
                mountainProximityCostWeight: 0f,
                minHeight: 0f,
                heightRange: 1f);
            // Soft is a bounded additive preference, not a multiplicative hard wall.
            Assert.Greater(withSoft, costField.CellSize);
            // SoftPreferenceMulMax=2.25, SoftPreferenceAddMaxCells=1.25
            var maxSoftBias = costField.CellSize * (2.25f - 1f) + 1.25f * costField.CellSize;
            Assert.Less(withSoft, costField.CellSize + maxSoftBias + 0.01f);
        }

        [Test]
        public void FromWorldCostField_ClampsExtremeSoftFactors()
        {
            var worldField = new FlatTestWorldCostField(
                Rect.MinMaxRect(0f, 0f, 100f, 100f),
                cellSizeMeters: 10f,
                heightWorldY: 5f,
                softAdditive: 1000f,
                softMultiplier: 99f);
            var costField = TerrainRoadCostField.FromWorldCostField(worldField);
            Assert.IsNotNull(costField);

            var cost = costField.GetTraversalCost(
                1, 1, 2, 1,
                maxSlopeRatio: 10f,
                slopeCostWeight: 0f,
                elevationCostWeight: 0f,
                mountainProximityCostWeight: 0f,
                minHeight: 0f,
                heightRange: 1f);
            var maxSoftBias = costField.CellSize * (2.25f - 1f) + 1.25f * costField.CellSize;
            Assert.LessOrEqual(cost, costField.CellSize + maxSoftBias + 0.01f);
            // Unclamped Ocean×99 would be ~100k; preference clamp keeps cost near one step.
            Assert.Less(cost, costField.CellSize * 5f);
        }

        [Test]
        public void InfrastructurePolyline_InsertsBoundariesForOrganicLocalBridge()
        {
            var bridge = new RoadPolyline
            {
                id = 94001, roadClass = RoadClass.Local, isOrganicRiverBridge = true,
                pointsXZ = new List<Vector2> { Vector2.zero, new(100f, 0f) }
            };
            var network = new RoadNetworkRuntime(1);
            network.AddRoad(bridge);
            var entry = new Vector2(40f, 0f);
            var exit = new Vector2(60f, 0f);
            WaterCrossingBuildCache.Set(new List<WaterCrossing>
            {
                new(1UL, bridge.id, entry, exit, 20f, 2f, 0f, RoadClass.Local)
            });

            try
            {
                Assert.That(HighwayInfrastructurePolylineUtility.InsertBoundaryPoints(network), Is.EqualTo(2));
                Assert.That(bridge.pointsXZ, Is.EqualTo(new[] { Vector2.zero, entry, exit, new Vector2(100f, 0f) }));
            }
            finally
            {
                WaterCrossingBuildCache.Set(null);
            }
        }

        [Test]
        public void InfrastructurePolyline_InsertsTunnelAndBridgeBoundaries()
        {
            var network = new RoadNetworkRuntime(1);
            network.AddRoad(new RoadPolyline
            {
                id = 200001,
                roadClass = RoadClass.Highway,
                widthMeters = 12f,
                preserveWorldPath = true,
                pointsXZ = new List<Vector2>
                {
                    new(0f, 0f),
                    new(100f, 0f)
                }
            });

            WaterCrossingBuildCache.Set(new List<WaterCrossing>
            {
                new(
                    1UL,
                    200001,
                    new Vector2(40f, 0f),
                    new Vector2(60f, 0f),
                    widthMeters: 20f,
                    maximumDepthMeters: 2f,
                    // DECK split the level `deckWorldY` into two deck ends. This fixture's intent
                    // is a LEVEL deck at Y 0, so both ends stay 0 - no assertion is weakened.
                    entryDeckWorldY: 0f,
                    exitDeckWorldY: 0f,
                    roadClass: RoadClass.Highway,
                    policy: WaterCrossingPolicy.Bridge)
            });
            MountainTunnelBuildCache.Set(new List<MountainTunnel>
            {
                new(
                    2UL,
                    200001,
                    new Vector2(10f, 0f),
                    new Vector2(30f, 0f),
                    0f,
                    0f,
                    20f,
                    25f,
                    8f)
            });

            try
            {
                var inserted = HighwayInfrastructurePolylineUtility.InsertBoundaryPoints(network);
                Assert.GreaterOrEqual(inserted, 4);
                var points = network.Roads[0].pointsXZ;
                Assert.That(points, Has.Some.EqualTo(new Vector2(10f, 0f)));
                Assert.That(points, Has.Some.EqualTo(new Vector2(30f, 0f)));
                Assert.That(points, Has.Some.EqualTo(new Vector2(40f, 0f)));
                Assert.That(points, Has.Some.EqualTo(new Vector2(60f, 0f)));
            }
            finally
            {
                MountainTunnelBuildCache.Clear();
                WaterCrossingBuildCache.Set(null);
            }
        }

        private sealed class FlatTestWorldCostField : IWorldCostField
        {
            private readonly float _heightWorldY;
            private readonly float _softAdditive;
            private readonly float _softMultiplier;

            public FlatTestWorldCostField(
                Rect boundsXZ,
                float cellSizeMeters,
                float heightWorldY,
                float softAdditive = 0f,
                float softMultiplier = 1f)
            {
                BoundsXZ = boundsXZ;
                CellSizeMeters = Mathf.Max(0.01f, cellSizeMeters);
                Width = Mathf.Max(2, Mathf.CeilToInt(boundsXZ.width / CellSizeMeters));
                Height = Mathf.Max(2, Mathf.CeilToInt(boundsXZ.height / CellSizeMeters));
                _heightWorldY = heightWorldY;
                _softAdditive = softAdditive;
                _softMultiplier = Mathf.Max(0.01f, softMultiplier);
            }

            public Rect BoundsXZ { get; }
            public float CellSizeMeters { get; }
            public int Width { get; }
            public int Height { get; }

            public bool HasSample(int x, int z) =>
                x >= 0 && z >= 0 && x < Width && z < Height;

            public bool IsTraversable(int x, int z, RoadClass roadClass) => HasSample(x, z);

            public float GetHeight(int x, int z) => _heightWorldY;

            public float GetTraversalCost(int fromX, int fromZ, int toX, int toZ, RoadClass roadClass)
            {
                if (!IsTraversable(toX, toZ, roadClass))
                    return float.PositiveInfinity;
                var step = CellSizeMeters;
                if (fromX != toX && fromZ != toZ)
                    step *= 1.41421356f;
                GetSoftCostFactors(toX, toZ, roadClass, out var additive, out var mul);
                return (step + additive) * mul;
            }

            public void GetSoftCostFactors(
                int x,
                int z,
                RoadClass roadClass,
                out float additive,
                out float multiplier)
            {
                additive = _softAdditive;
                multiplier = _softMultiplier;
            }
        }
    }
}
namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    ///     DECK v3.4: the stored ramp profile and the cell-wise embankment cross-section are pure arithmetic, so
    ///     they can be pinned without a Terrain. The profile is what the stage-27 stamp and the stage-28 asphalt
    ///     sampler both read; these tests keep it from drifting from the rule.
    /// </summary>
    public sealed class BridgeRampProfileTests
    {
        [Test]
        public void Profile_FromFlatGround_FollowsTheRuleGradeAndIsWalked()
        {
            var profile = BridgeRampProfile.Build(
                new Vector2(0f, 0f), Vector2.up, 100f, 112f, 12f,
                infeasible: false, blocked: false, _ => 100f);

            Assert.IsTrue(profile.Walked);
            Assert.IsFalse(profile.Infeasible);
            Assert.AreEqual(112f, profile.TargetAt(0f), 0.001f);
            Assert.AreEqual(106f, profile.TargetAt(50f), 0.001f);
            Assert.AreEqual(100f, profile.TargetAt(100f), 0.001f);
            Assert.AreEqual(0.12f, profile.MaxGrade, 0.001f);
            Assert.AreEqual(0.12f, profile.RuleGrade, 0.001f);
        }

        [Test]
        public void Profile_InfeasibleOrBlocked_IsNotWalked()
        {
            var infeasible = BridgeRampProfile.Build(
                Vector2.zero, Vector2.up, 40f, 120f, 12f,
                infeasible: true, blocked: false, _ => 100f);
            var blocked = BridgeRampProfile.Build(
                Vector2.zero, Vector2.up, 40f, 120f, 12f,
                infeasible: false, blocked: true, _ => 100f);

            Assert.IsFalse(infeasible.Walked);
            Assert.IsFalse(blocked.Walked);
            Assert.IsTrue(infeasible.Infeasible);
        }

        [Test]
        public void Profile_Projection_IsStationAlongAndSignedLateral()
        {
            var profile = BridgeRampProfile.Build(
                Vector2.zero, Vector2.up, 100f, 110f, 12f,
                infeasible: false, blocked: false, _ => 100f);

            profile.Project(new Vector2(3f, 25f), out var station, out var lateral);
            Assert.AreEqual(25f, station, 0.001f);
            Assert.AreEqual(-3f, lateral, 0.001f);
        }
    }

    /// <summary>The embankment cross-section: flat band, 1:2 side, smooth toe, and the capped re-grade.</summary>
    public sealed class BridgeRampEmbankmentTests
    {
        [Test]
        public void Fill_IsFlatToTheCrest_ThenFallsAtOneToTwo_AndMeetsNaturalAtTheToe()
        {
            Assert.IsTrue(BridgeRampEmbankment.TryResolveHeight(
                110f, 90f, 8f, 8f, 2f, 60f, 2f, out var crest));
            Assert.AreEqual(110f, crest, 0.001f);

            Assert.IsTrue(BridgeRampEmbankment.TryResolveHeight(
                110f, 90f, 28f, 8f, 2f, 60f, 2f, out var mid));
            Assert.AreEqual(100f, mid, 0.001f);

            Assert.IsTrue(BridgeRampEmbankment.TryResolveHeight(
                110f, 90f, 48f, 8f, 2f, 60f, 2f, out var toe));
            Assert.AreEqual(90f, toe, 0.001f);

            Assert.IsFalse(BridgeRampEmbankment.TryResolveHeight(
                110f, 90f, 65f, 8f, 2f, 60f, 2f, out _));
        }

        [Test]
        public void Cut_RisesAtOneToTwo()
        {
            Assert.IsTrue(BridgeRampEmbankment.TryResolveHeight(
                90f, 110f, 28f, 8f, 2f, 60f, 2f, out var mid));
            Assert.AreEqual(100f, mid, 0.001f);
        }

        [Test]
        public void Cap_RegradesToMeetNaturalAtTheClaim_AndReportsTheSteeperSlope()
        {
            Assert.IsTrue(BridgeRampEmbankment.TryResolveHeight(
                110f, 90f, 28f, 8f, 2f, 28f, 2f, out var capped));
            Assert.AreEqual(90f, capped, 0.001f);
            Assert.AreEqual(45f, BridgeRampEmbankment.CappedSlopeDegrees(110f, 90f, 20f), 0.01f);
        }
    }

    /// <summary>
    ///     DECK v3.5: the ramp length is solved against the ground at the OUTER end, on the same line the profile
    ///     reads. These pin the two behaviours the brief turned on: a long ramp when the joint understates the
    ///     rise, and an honest infeasible fit when the available run cannot reach the cap.
    /// </summary>
    public sealed class BridgeRampRuleV35Tests
    {
        [Test]
        public void Resolve_SolvesAgainstTheOuterGround_NotTheJoint()
        {
            // The joint is 1 m below the deck (the v3.4 rule would plan an 8 m ramp at 12%), but the ground
            // falls to 20 m below and then flattens: only a ~167 m ramp is at most 12%.
            Func<float, float> ground = station => Math.Max(80f, 100f - 0.5f * station);
            var fit = BridgeRampRule.Resolve(100f, 0.12f, 400f, ground);

            Assert.IsFalse(fit.Infeasible);
            Assert.LessOrEqual(fit.Grade, 0.1201f);
            Assert.GreaterOrEqual(fit.RampMeters, 160f);
            Assert.AreEqual(fit.RiseMeters / fit.RampMeters, fit.Grade, 0.0001f);
        }

        [Test]
        public void Resolve_WhenTheRunCannotReachTheCap_ReportsInfeasibleAtTheTrueGrade()
        {
            var fit = BridgeRampRule.Resolve(100f, 0.12f, 100f, _ => 70f);

            Assert.IsTrue(fit.Infeasible);
            Assert.AreEqual(100f, fit.RampMeters, 0.001f);
            Assert.AreEqual(0.30f, fit.Grade, 0.001f);
        }
    }
}
#endif
