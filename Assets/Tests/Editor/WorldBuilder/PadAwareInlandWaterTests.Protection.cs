#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Two-tier pad protection: the core/apron split, and the "fully obstructed" threshold that makes
    /// the core tier usable at all. Companion partial of <see cref="PadAwareInlandWaterTests"/> so no
    /// file exceeds the project's 500-line limit. Both tests are scoped to seed 1's live failure modes:
    /// rejecting against the apron (rivers=0 lakes=0) and rejecting on first touch (same, silently).
    /// </summary>
    public sealed partial class PadAwareInlandWaterTests
    {
        /// <summary>
        /// Core must be the plateau + prune margin; the apron must be the falloff + setback. If the
        /// two tiers ever collapse into one, rejection goes back to deleting ~20% of the map's water.
        /// The size comparison is the assertion that carries the design intent; the point probes only
        /// pin down where each boundary sits.
        /// </summary>
        [Test]
        public void BuildMask_CoreIsPruneBoundsAndApronIsFalloffPlusSetback()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var pad = new CityFlattenPad(new Rect(100f, 100f, 200f, 200f), LandY, 150f)
            {
                HydrologyPruneMarginMeters = 16f
            };
            var pads = new[] { pad };

            var core = HydrologyPadProtection.BuildMask(
                field, pads, 64f, HydrologyPadProtection.PadFootprint.Core);
            var apron = HydrologyPadProtection.BuildMask(
                field, pads, 64f, HydrologyPadProtection.PadFootprint.Apron);

            // Core: plateau (100..300) plus the 16 m prune margin, so cell centres 84..316.
            Assert.IsTrue(CellBlocked(core, field, new Vector2(200f, 200f)), "plateau is core");
            Assert.IsTrue(CellBlocked(core, field, new Vector2(88f, 200f)), "prune margin is core");
            Assert.IsFalse(CellBlocked(core, field, new Vector2(72f, 200f)), "core stops at the prune margin");
            Assert.IsFalse(CellBlocked(core, field, new Vector2(328f, 200f)), "the falloff annulus is not core");
            Assert.IsFalse(CellBlocked(core, field, new Vector2(408f, 200f)), "the setback band is not core");

            // Apron: falloff 150 + setback 64 reaches cell centres out to 514.
            Assert.IsTrue(CellBlocked(apron, field, new Vector2(72f, 200f)));
            Assert.IsTrue(CellBlocked(apron, field, new Vector2(328f, 200f)));
            Assert.IsTrue(CellBlocked(apron, field, new Vector2(408f, 200f)));
            Assert.IsTrue(CellBlocked(apron, field, new Vector2(504f, 200f)), "setback edge is apron");
            Assert.IsFalse(CellBlocked(apron, field, new Vector2(520f, 200f)), "past setback is clear");

            Assert.Less(
                HydrologyPadProtection.CountBlocked(core),
                HydrologyPadProtection.CountBlocked(apron),
                "the whole point of the split: core must be a small fraction of the apron");

            // The setback-only overload predates the tiers; it must stay the apron footprint.
            var defaulted = HydrologyPadProtection.BuildMask(field, pads, 64f);
            CollectionAssert.AreEqual(apron, defaulted, "the 3-arg overload is the apron footprint");
        }


        /// <summary>
        /// Four control points, one per cell centre, 64 m apart inside a Z row. The spacing matters:
        /// every width here resolves to a 4 m disc, which reaches the containing cell and nothing else,
        /// so the blocked fraction lands on an exact 1/4, 2/4 or 4/4 instead of a fuzzy neighbourhood.
        /// </summary>
        private static RiverPolyline MakeRiver(LandformField field, ulong stableId, int cellZ)
        {
            var points = new[]
            {
                field.CellCenterXZ(4, cellZ),
                field.CellCenterXZ(8, cellZ),
                field.CellCenterXZ(12, cellZ),
                field.CellCenterXZ(16, cellZ)
            };
            return new RiverPolyline
            {
                StableId = stableId,
                RiverSystemStableId = stableId,
                PointsXZ = points,
                WidthMeters = new[] { 8f, 8f, 8f, 8f },
                DepthMeters = new[] { 4f, 4f, 4f, 4f },
                FlowAccumulation = 100f
            };
        }
    }
}
#endif
