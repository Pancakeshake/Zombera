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
        /// The threshold is the difference between "the plan's fully obstructed" and "touched". A
        /// quarter-obstructed river survives (cities are sited near water, so every river grazes a pad);
        /// a half-obstructed one does not, and neither does a fully buried one. The <c>&gt;=</c> at
        /// exactly 1/2 is deliberate - it is the documented boundary, so it is asserted rather than left
        /// to drift.
        /// </summary>
        [Test]
        public void FilterFullyObstructed_RejectsAtOrAboveTheObstructionThreshold()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var profile = CreateProfile();

            var mask = new bool[field.Width * field.Height];
            mask[field.Index(8, 20)] = true;   // 1/4 of the grazed river
            mask[field.Index(8, 24)] = true;   // 2/4 of the half-buried river
            mask[field.Index(12, 24)] = true;
            mask[field.Index(4, 28)] = true;   // 4/4 of the buried river
            mask[field.Index(8, 28)] = true;
            mask[field.Index(12, 28)] = true;
            mask[field.Index(16, 28)] = true;

            var rivers = new[]
            {
                MakeRiver(field, 10, 20),
                MakeRiver(field, 20, 24),
                MakeRiver(field, 30, 28)
            };
            var rejected = new List<string>();

            var kept = HydrologyRiverFilter.FilterFullyObstructed(
                field, rivers, mask, null, profile,
                HydrologyPadProtection.FullyObstructedFraction, rejected);

            Assert.AreEqual(1, kept.Length, "only the quarter-obstructed river may survive");
            Assert.AreEqual(10UL, kept[0].StableId);
            Assert.AreEqual(2, rejected.Count, "every dropped river must produce a diagnostic");
            StringAssert.Contains("fully obstructed", rejected[0]);

            Object.DestroyImmediate(profile);
        }

        /// <summary>
        /// The threshold has to actually change the outcome, otherwise it is decoration. Same field,
        /// same mask, same river: the old reject-on-touch filter deletes it, the fully-obstructed filter
        /// keeps it. This is the rivers=0 regression locked in as an assertion.
        /// </summary>
        [Test]
        public void FilterFullyObstructed_KeepsTheRiverRejectOnTouchWouldDelete()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var profile = CreateProfile();

            var mask = new bool[field.Width * field.Height];
            mask[field.Index(8, 20)] = true;

            var rivers = new[] { MakeRiver(field, 42, 20) };

            var touchKept = HydrologyRiverFilter.Filter(
                field, rivers, mask, null, profile, new List<string>());
            Assert.AreEqual(0, touchKept.Length,
                "the touch filter is the behaviour the threshold replaced");

            var kept = HydrologyRiverFilter.FilterFullyObstructed(
                field, rivers, mask, null, profile,
                HydrologyPadProtection.FullyObstructedFraction, new List<string>());
            Assert.AreEqual(1, kept.Length, "a grazed river must survive pad protection");
            Assert.AreEqual(42UL, kept[0].StableId);

            Object.DestroyImmediate(profile);
        }

        /// <summary>
        ///     The obstruction counter must test the cell CONTAINING a control point.
        ///     <para>
        ///     It used to test a disc of radius 1 m, which on a 16 m grid satisfies no cell centre at all - a
        ///     control point's own cell centre is around 8-11 m away, so every candidate failed the distance test
        ///     and the count was always ZERO. The filter therefore kept every river while the footprint split
        ///     went on cutting those same rivers into runs that nothing could render. Measured on the production
        ///     seed, that mismatch promised 12 rivers and drew 9.7% of them, and no test covered the counter.
        ///     </para>
        ///     <para>
        ///     The second half exists because rivers do NOT share the lake threshold: at 0.5 a half-buried river
        ///     is deleted, even though the footprint can still split out its free half as a renderable run.
        ///     Twelve live rivers sat at 0-100% obstructed, so the lake threshold would have kept two of them.
        ///     </para>
        /// </summary>
        [Test]
        public void FilterFullyObstructed_CountsProtectedCellsAndSparesARiverWithAFreeCourse()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var profile = CreateProfile();
            var rivers = new[] { MakeRiver(field, 42, 20), MakeRiver(field, 43, 30) };

            // Buried completely: every one of its four controls sits in a protected cell.
            var buried = new bool[field.Width * field.Height];
            for (var x = 4; x <= 16; x++)
                buried[field.Index(x, 20)] = true;

            var rejected = new List<string>();
            var kept = HydrologyRiverFilter.FilterFullyObstructed(
                field, rivers, buried, null, profile,
                HydrologyPadProtection.FullyObstructedRiverFraction, rejected);

            Assert.AreEqual(
                1, kept.Length,
                "a river whose whole course is protected must be dropped, and the free one must survive");
            Assert.AreEqual(43UL, kept[0].StableId);
            Assert.AreEqual(1, rejected.Count, "the drop must be reported rather than silent");
            StringAssert.Contains("42", rejected[0]);

            // Half buried: two of four controls protected.
            var half = new bool[field.Width * field.Height];
            for (var x = 4; x <= 8; x++)
                half[field.Index(x, 20)] = true;

            var atLakeThreshold = HydrologyRiverFilter.FilterFullyObstructed(
                field, rivers, half, null, profile,
                HydrologyPadProtection.FullyObstructedFraction, null);
            Assert.AreEqual(1, atLakeThreshold.Length, "at the lake threshold the half-buried river is deleted");

            var atRiverThreshold = HydrologyRiverFilter.FilterFullyObstructed(
                field, rivers, half, null, profile,
                HydrologyPadProtection.FullyObstructedRiverFraction, null);
            Assert.AreEqual(
                2, atRiverThreshold.Length,
                "at the river threshold it survives, because the footprint can still render its free half");

            Object.DestroyImmediate(profile);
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
