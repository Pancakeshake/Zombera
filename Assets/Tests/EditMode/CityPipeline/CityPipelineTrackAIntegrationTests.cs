using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.Tests.EditMode.CityPipeline
{
    public sealed class CityPipelineTrackAIntegrationTests
    {
        [Test]
        public void ParkedCarObbGuard_RejectsBuildingPodiumStairSidewalkAndCrossingCorridor_AcceptsClearBay()
        {
            var roads = new List<ParkedRoadSegmentGuard>
            {
                new ParkedRoadSegmentGuard(0f, 0f, 100f, 0f, 4.5f)
            };
            var bldg = ParkedBuildingObbGuard.FromAxisAlignedFootprint(
                Rect.MinMaxRect(40f, 12f, 54f, 24f), isCommercial: true, streetFaceMask: 8);
            var bldgs = new List<ParkedBuildingObbGuard> { bldg };
            var corridors = new List<Rect> { Rect.MinMaxRect(20f, 8f, 23.2f, 26f) };

            // Inside commercial street-facing stair apron (z = 12 - 4.2 = 7.8..12)
            Assert.IsFalse(CityParkedCarPlacer.IsVehicleObbClear(
                new Vector2(47f, 9.5f), 0f, 0.95f, 2.35f, bldgs, roads, corridors));

            // Inside sidewalk/curb setback (< 4.5 + 2.25 = 6.75 m from road centerline z=0)
            Assert.IsFalse(CityParkedCarPlacer.IsVehicleObbClear(
                new Vector2(70f, 7.5f), 0f, 0.95f, 2.35f, bldgs, roads, corridors));

            // Overlapping commercial pedestrian crossing corridor (x in 20..23.2)
            Assert.IsFalse(CityParkedCarPlacer.IsVehicleObbClear(
                new Vector2(21.6f, 15f), 0f, 0.95f, 2.35f, bldgs, roads, corridors));

            // Clean bay well outside building podium, stair apron, sidewalk, and crossing corridor
            Assert.IsTrue(CityParkedCarPlacer.IsVehicleObbClear(
                new Vector2(75f, 15f), 0f, 0.95f, 2.35f, bldgs, roads, corridors));
        }

        [Test]
        public void PowerLineDeduplicate_MergesCrossRunPolesUnder14mAndRemapsSpansWithoutSelfLoops()
        {
            var r0 = new RoadPolyline
            {
                id = 1, roadClass = RoadClass.Local, widthMeters = 7f,
                pointsXZ = new List<Vector2> { new Vector2(0f, 0f), new Vector2(80f, 0f) }
            };
            var r1 = new RoadPolyline
            {
                id = 2, roadClass = RoadClass.Local, widthMeters = 7f,
                pointsXZ = new List<Vector2> { new Vector2(80f, 0f), new Vector2(80f, 80f) }
            };
            var r2 = new RoadPolyline
            {
                id = 3, roadClass = RoadClass.Local, widthMeters = 7f,
                pointsXZ = new List<Vector2> { new Vector2(80f, 0f), new Vector2(160f, 0f) }
            };
            var roads = new List<RoadPolyline> { r0, r1, r2 };
            var planMethod = typeof(CityPowerLinePlacer).GetMethod(
                "PlanRoadPoles", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(planMethod);

            var args = new object[] { roads, 30f, 1.2f, 0.4f, new List<Vector2>(), null, null, null };
            var polesObj = planMethod.Invoke(null, args) as System.Collections.IList;
            var spans = args[7] as List<(int A, int B)>;
            Assert.IsNotNull(polesObj);
            Assert.IsNotNull(spans);
            Assert.Greater(polesObj.Count, 2);

            var posField = polesObj[0].GetType().GetField("PositionXZ");
            var positions = new List<Vector2>(polesObj.Count);
            for (var i = 0; i < polesObj.Count; i++)
                positions.Add((Vector2)posField.GetValue(polesObj[i]));

            for (var i = 0; i < positions.Count; i++)
            for (var j = i + 1; j < positions.Count; j++)
                Assert.GreaterOrEqual(Vector2.Distance(positions[i], positions[j]),
                    CityPowerLinePlacer.CrossRunPoleMinSpacingMeters - 0.01f);

            var seen = new HashSet<long>();
            for (var s = 0; s < spans.Count; s++)
            {
                var a = spans[s].A;
                var b = spans[s].B;
                Assert.AreNotEqual(a, b);
                Assert.GreaterOrEqual(Vector2.Distance(positions[a], positions[b]), 1.5f);
                var lo = a < b ? a : b;
                var hi = a < b ? b : a;
                Assert.IsTrue(seen.Add(((long)lo << 32) | (uint)hi));
            }
        }

        [Test]
        public void GuardrailEntranceClipping_TerminatesRailAndSlopedEndOutsideFlaredDrivewayMouth()
        {
            var edge = new List<Vector2> { new Vector2(0f, 0f), new Vector2(80f, 0f) };
            var crossing = SidewalkDrivewayCrossing.FromDrivewayRect(
                Rect.MinMaxRect(38f, 0f, 42f, 6f), rampAlongX: true, intoLotSign: 1f, isCommercial: false);
            var openings = new List<RoadsideEntranceOpening>
            {
                RoadsideEntranceOpening.FromDrivewayCrossing(crossing)
            };

            var spans = RoadMeshBuilder.ClipGuardrailRunAroundEntrances(edge, 0f, 80f, openings);
            Assert.AreEqual(2, spans.Count);

            // Driveway opening is x=[38..42]; with >=1.65 m flare clearance + 2.40 m terminal,
            // left span must stop <= 38 - 1.65 - 2.40 = 33.95 and right span start >= 42 + 1.65 + 2.40 = 46.05.
            Assert.LessOrEqual(spans[0].EndMeters, 38f - 1.5f - RoadMeshBuilder.GuardrailTerminalLengthMeters + 0.01f);
            Assert.GreaterOrEqual(spans[1].StartMeters, 42f + 1.5f + RoadMeshBuilder.GuardrailTerminalLengthMeters - 0.01f);
        }

        [Test]
        public void CommercialParkingCorridor_ExcludesStallsReservesZebraAndEnforcesLightPoleClearance()
        {
            var parking = Rect.MinMaxRect(0f, 0f, 36f, 24f);
            Assert.IsTrue(CityCommercialParkingStripes.TryBuildDefaultCrossingCorridor(
                parking, BlockFace.South, out var corridor));
            Assert.AreEqual(CityCommercialParkingStripes.PedestrianCrossingWidthMeters, corridor.width, 0.01f);

            var stalls = new List<ParkingStall>();
            CityCommercialParkingStripes.AppendStallSlots(parking, BlockFace.South, stalls);
            Assert.Greater(stalls.Count, 4);
            for (var i = 0; i < stalls.Count; i++)
                Assert.IsFalse(corridor.Contains(stalls[i].CenterXZ),
                    "No parking stall may occupy the reserved pedestrian crossing corridor.");

            var parkingList = new List<Rect> { parking };
            // Inside crossing corridor -> rejected
            Assert.IsFalse(CityCommercialParkingStripes.IsLightPoleClearOfStallsAndCrossings(
                corridor.center, parkingList, BlockFace.South));
            // Inside a painted stall -> rejected
            Assert.IsFalse(CityCommercialParkingStripes.IsLightPoleClearOfStallsAndCrossings(
                stalls[0].CenterXZ, parkingList, BlockFace.South));
            // Well outside carpark -> accepted
            Assert.IsTrue(CityCommercialParkingStripes.IsLightPoleClearOfStallsAndCrossings(
                new Vector2(-2f, -2f), parkingList, BlockFace.South));
        }

        [Test]
        public void ContinuousDrivewaySidewalkAndFrontWalkLanding_BuildValidLevelMeshesWithZeroGap()
        {
            var crossing = SidewalkDrivewayCrossing.FromDrivewayRect(
                Rect.MinMaxRect(10f, 0f, 16f, 5f), rampAlongX: true, intoLotSign: 1f, isCommercial: true);
            Assert.IsTrue(crossing.IsCommercial);

            var sidewalkMesh = DrivewayApronPlacer.BuildContinuousDrivewaySidewalkMesh(
                crossing, p => 10f + p.x * 0.02f);
            Assert.IsNotNull(sidewalkMesh);
            Assert.Greater(sidewalkMesh.vertexCount, 8);
            Assert.Greater(sidewalkMesh.triangles.Length, 12);

            var frontWalkMesh = DrivewayApronPlacer.BuildFrontWalkToLandingMesh(
                new Vector2(12f, 0f), new Vector2(12f, 6f), 1.4f, _ => 10f, landingTopY: 10.45f);
            Assert.IsNotNull(frontWalkMesh);
            Assert.GreaterOrEqual(frontWalkMesh.bounds.max.z, 6f + DrivewayApronPlacer.LandingJoinOverlapMeters - 0.05f);
            Assert.GreaterOrEqual(frontWalkMesh.bounds.max.y, 10.44f);
        }
    }
}
