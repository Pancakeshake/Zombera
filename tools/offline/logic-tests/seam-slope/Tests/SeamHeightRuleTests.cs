using NUnit.Framework;
using Zombera.World;

namespace Zombera.LogicTests.SeamSlope
{
    /// <summary>
    ///     Regression tests for the seam-link height rule. The shipped rule compared a fixed 0.75 m against a
    ///     delta measured over 2 m, which refuses every walkable hillside steeper than 20.6 degrees even though
    ///     the bake allows 45, while a fixed 2.25 m would accept a roof or ledge 2 m above flat ground. The rule
    ///     under test adds the terrain's own rise across the same station, capped by what 45 degrees allows.
    /// </summary>
    public sealed class SeamHeightRuleTests
    {
        private const float Span = 2f;          // 2 * seamLinkInsetMeters (1 m each side)
        private const float BakeSlope = 45f;    // the bake's agentSlope
        private const float Margin = 0.3f;
        private const float BaseTolerance = 0.75f;
        private const float MaxWidth = 16f;

        private static float Tolerance(float terrainDelta)
        {
            return StreamingNavMeshTileService.MaxHeightDeltaForStation(
                terrainDelta, Span, BakeSlope, Margin, BaseTolerance);
        }

        [Test]
        public void FlatTerrain_KeepsTheOldFixedTolerance()
        {
            Assert.That(Tolerance(0f), Is.EqualTo(0.75f).Within(0.0001f));
        }

        [Test]
        public void TerrainRise_WidensTheToleranceByTheSameRise()
        {
            // 1.0 m of terrain rise over the 2 m span is a 26.6 degree hillside, walkable for the bake.
            Assert.That(Tolerance(1f), Is.EqualTo(1.3f).Within(0.0001f));
            Assert.That(Tolerance(-1f), Is.EqualTo(1.3f).Within(0.0001f), "the rise is a magnitude, not a sign");
        }

        [Test]
        public void Tolerance_IsCappedByWhatFortyFiveDegreesAllows()
        {
            // 2.0 m of rise over 2 m is exactly 45 degrees: allowed, plus the margin.
            Assert.That(Tolerance(2f), Is.EqualTo(2.3f).Within(0.0001f));
            // Anything steeper than 45 degrees cannot widen the tolerance further.
            Assert.That(Tolerance(9f), Is.EqualTo(2.3f).Within(0.0001f));
        }

        [Test]
        public void FlatTerrain_OneMetreMeshDelta_IsRefused()
        {
            // The base allowance itself must not accept a station above it when the terrain is flat. The
            // production caller clamps the serialized base to 0.75 for exactly this reason.
            var planner = new StreamingNavMeshTileService.SeamLinkRunPlanner();

            Assert.That(planner.AddStation(0, 100f, true, 0f, 1f, Tolerance(0f), MaxWidth), Is.False);
        }

        [Test]
        public void Tolerance_NonPositiveSpan_IsBaseOnly()
        {
            var delta = StreamingNavMeshTileService.MaxHeightDeltaForStation(0f, 0f, BakeSlope, Margin, BaseTolerance);
            Assert.That(delta, Is.EqualTo(0.75f).Within(0.0001f));
        }

        [Test]
        public void FlatTerrain_TwoMetreMeshDelta_IsRefused()
        {
            // The defect this rule exists for: flat ground must not link to anything 2 m above it.
            var planner = new StreamingNavMeshTileService.SeamLinkRunPlanner();

            var accepted = planner.AddStation(0, 100f, true, 0f, 2f, Tolerance(0f), MaxWidth);

            Assert.That(accepted, Is.False);
            Assert.That(planner.Segments, Is.Empty);
        }

        [Test]
        public void StructureOverFlatTerrain_IsRefused()
        {
            // Mesh 1.5 m above the other side while the terrain barely rises: a roof, bridge or ledge.
            var planner = new StreamingNavMeshTileService.SeamLinkRunPlanner();

            Assert.That(planner.AddStation(0, 100f, true, 0f, 1.5f, Tolerance(0.1f), MaxWidth), Is.False);
        }

        [Test]
        public void HillsideThatTheMeshFollows_IsAccepted()
        {
            var planner = new StreamingNavMeshTileService.SeamLinkRunPlanner();
            var delta = Tolerance(1f);

            Assert.That(planner.AddStation(0, 100f, true, 0f, 1f, delta, MaxWidth), Is.True);
            Assert.That(planner.AddStation(1, 101f, true, 0.5f, 1.5f, delta, MaxWidth), Is.True);

            planner.Complete();
            Assert.That(planner.Segments, Has.Count.EqualTo(1));
            Assert.That(planner.Segments[0].Width, Is.EqualTo(1f).Within(0.0001f));
        }

        [Test]
        public void SlopeSteeperThanTheBake_IsRefusedEvenWhenTerrainRises()
        {
            // 2.6 m of rise over 2 m is 52 degrees, beyond the bake: the terrain term must not rescue it.
            var planner = new StreamingNavMeshTileService.SeamLinkRunPlanner();

            Assert.That(planner.AddStation(0, 100f, true, 0f, 2.6f, Tolerance(2.6f), MaxWidth), Is.False);
        }

        [Test]
        public void OldFixedTolerance_RejectsAWalkableHillside_Repro()
        {
            var planner = new StreamingNavMeshTileService.SeamLinkRunPlanner();

            // 1.0 m over 2.0 m = 26.6 degrees, which the old fixed 0.75 m refused.
            Assert.That(planner.AddStation(0, 100f, true, 0f, 1f, BaseTolerance, MaxWidth), Is.False);
        }

        [Test]
        public void InvalidStation_IsRefused()
        {
            var planner = new StreamingNavMeshTileService.SeamLinkRunPlanner();

            Assert.That(planner.AddStation(0, 100f, false, 0f, 0f, Tolerance(0f), MaxWidth), Is.False);
        }
    }
}
