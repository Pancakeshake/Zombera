#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Linking a routed river to the lake it leaves or runs into.
    /// </summary>
    /// <remarks>
    ///     The link is what stops the carve raising a concealed bank across the junction: the footprint plan turns
    ///     <c>SourceLakeStableId</c> / <c>JoinLakeStableId</c> into a <c>PointRole.LakeConnection</c> on the river's
    ///     end control, and a lake's own downstream control is tagged independently. Tag ONE side and the junction
    ///     still gets a wall; tag neither and nothing connects at all.
    /// </remarks>
    public sealed class InlandWaterTopologyLinkerTests
    {
        private const float Cell = 16f;
        private const int Side = 64;
        private const ulong LakeId = 7UL;
        private const ulong RiverId = 21UL;

        [Test]
        public void Link_RiverLeavingALake_SetsTheSourceLinkAndTheLakesOutlet()
        {
            // The river's UPSTREAM control sits inside the ring, which is what "this river drains the lake" looks
            // like geometrically.
            var plan = Plan(
                River(RiverId, new Vector2(400f, 400f), new Vector2(400f, 700f), new Vector2(400f, 1000f)),
                SquareLake(LakeId));

            var links = InlandWaterTopologyLinker.Link(plan);

            Assert.AreEqual(1, links);
            Assert.AreEqual(LakeId, plan.Rivers[0].SourceLakeStableId);
            Assert.AreEqual(0UL, plan.Rivers[0].JoinLakeStableId, "the far end is dry land, not a lake");

            var lake = plan.Lakes[0];
            Assert.IsTrue(lake.HasOutlet, "a river that leaves the lake IS its outlet");
            Assert.AreEqual(RiverId, lake.OutletRiverStableId);
            Assert.AreEqual(new Vector2(400f, 400f), lake.OutletXZ);
            Assert.AreEqual(plan.Rivers[0].RiverSystemStableId, lake.ConnectedRiverSystemStableId);
        }

        [Test]
        public void Link_RiverEndingInALake_SetsTheJoinLinkAndTheLakesInlet()
        {
            var plan = Plan(
                River(RiverId, new Vector2(400f, 1000f), new Vector2(400f, 700f), new Vector2(400f, 400f)),
                SquareLake(LakeId));

            InlandWaterTopologyLinker.Link(plan);

            Assert.AreEqual(0UL, plan.Rivers[0].SourceLakeStableId, "the upstream end is dry land");
            Assert.AreEqual(LakeId, plan.Rivers[0].JoinLakeStableId);

            var lake = plan.Lakes[0];
            Assert.IsFalse(lake.HasOutlet, "a river running INTO a lake is an inlet, not an outlet");
            CollectionAssert.Contains(lake.InletRiverStableIds, RiverId);
        }

        [Test]
        public void Link_RiverThatReachesTheSea_KeepsNoLakeLink()
        {
            // Both ends on dry ground far from the lake: the river reaches the ocean, so the mouth machinery owns it
            // and a lake link would only mislabel the junction.
            var plan = Plan(
                River(RiverId, new Vector2(800f, 900f), new Vector2(900f, 950f)),
                SquareLake(LakeId));

            var links = InlandWaterTopologyLinker.Link(plan);

            Assert.AreEqual(0, links);
            Assert.AreEqual(0UL, plan.Rivers[0].SourceLakeStableId);
            Assert.AreEqual(0UL, plan.Rivers[0].JoinLakeStableId);
            Assert.IsFalse(plan.Lakes[0].HasOutlet);
        }

        [Test]
        public void Link_EndpointJustOutsideTheRing_StillLinksWithinOnePlanningCell()
        {
            // A routed course is snapped to the grid it was traced on, so its end can land just OUTSIDE the ring the
            // author drew. One planning cell of tolerance is what makes the common case connect at all.
            var plan = Plan(
                River(RiverId, new Vector2(610f, 400f), new Vector2(700f, 400f)),
                SquareLake(LakeId));

            Assert.AreEqual(1, InlandWaterTopologyLinker.Link(plan));
            Assert.AreEqual(LakeId, plan.Rivers[0].SourceLakeStableId);
        }

        [Test]
        public void Link_EndpointBeyondTheTolerance_DoesNotLink()
        {
            var plan = Plan(
                River(RiverId, new Vector2(630f, 400f), new Vector2(700f, 400f)),
                SquareLake(LakeId));

            Assert.AreEqual(0, InlandWaterTopologyLinker.Link(plan),
                "30 m from the ring is more than one 16 m cell, so this is a river that merely passes nearby");
        }

        [Test]
        public void Link_LeavesAnAlreadyAuthoredLinkAlone()
        {
            var river = River(RiverId, new Vector2(400f, 400f), new Vector2(400f, 1000f));
            river.SourceLakeStableId = 999UL;
            var plan = Plan(river, SquareLake(LakeId));

            InlandWaterTopologyLinker.Link(plan);

            Assert.AreEqual(999UL, plan.Rivers[0].SourceLakeStableId, "an authored link is not overwritten");
        }

        [Test]
        public void Link_WithoutLakes_IsANoOp()
        {
            var plan = Plan(River(RiverId, new Vector2(400f, 400f), new Vector2(400f, 1000f)));

            Assert.AreEqual(0, InlandWaterTopologyLinker.Link(plan));
            Assert.AreEqual(0UL, plan.Rivers[0].SourceLakeStableId);
        }

        /// <summary>A lake whose ring is the 200..600 square, centred in the 1024 m fixture.</summary>
        private static LakeRecord SquareLake(ulong stableId) => new()
        {
            StableId = stableId,
            CenterXZ = new Vector2(400f, 400f),
            SurfaceWorldY = 30f,
            MaxDepthMeters = 6f,
            BoundsXZ = new Rect(200f, 200f, 400f, 400f),
            OutlineXZ = new[]
            {
                new Vector2(200f, 200f), new Vector2(600f, 200f),
                new Vector2(600f, 600f), new Vector2(200f, 600f)
            },
            BasinCellCentersXZ = new[] { new Vector2(400f, 400f) }
        };

        private static RiverPolyline River(ulong stableId, params Vector2[] points) => new()
        {
            StableId = stableId,
            RiverSystemStableId = stableId,
            Kind = RiverKind.MainStem,
            PointsXZ = points,
            WidthMeters = new float[points.Length],
            DepthMeters = new float[points.Length]
        };

        private static HydrologyPlan Plan(RiverPolyline river, params LakeRecord[] lakes) =>
            WorldBuilderTestFixtures.CreateWaterPlan(
                Side, Side, Cell, new[] { river }, lakes);
    }
}
#endif
