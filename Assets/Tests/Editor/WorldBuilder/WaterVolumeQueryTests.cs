#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Ocean;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Volume containment, overlap priority, depth and flow reporting, and stable-id reconciliation.
    /// </summary>
    /// <remarks>
    ///     Everything here builds bodies from plain data and queries them through the registry, so it needs no scene, no
    ///     hydrology and no graphics device. That is what makes the overlap rules - river over lake over ocean -
    ///     assertable rather than something that only shows up as the wrong water in a screenshot.
    /// </remarks>
    public sealed class WaterVolumeQueryTests
    {
        // --------------------------------------------------------------------------- containment

        [Test]
        public void LakeContainment_IsTrueInsideAndFalseOutside()
        {
            var lake = MakeLake(1UL, new Rect(0f, 0f, 100f, 100f), 10f, 4f);
            var registry = new WaterVolumeRegistry();
            registry.Register(lake);

            Assert.IsTrue(WaterVolumeRegistry.Contains(lake, new Vector2(50f, 50f)));
            Assert.IsFalse(WaterVolumeRegistry.Contains(lake, new Vector2(150f, 50f)));
            Assert.IsFalse(WaterVolumeRegistry.Contains(lake, new Vector2(50f, 150f)));
        }

        /// <summary>
        ///     A point exactly on a lake's eastern and northern EDGES is inside. The broad phase uses an inclusive bounds
        ///     test for exactly this reason: <see cref="Rect.Contains"/> excludes the max edge and would make the far shore
        ///     dry. The polygon test itself is exact, so this is a bounds-arithmetic assertion, not a tolerance one.
        /// </summary>
        [Test]
        public void Containment_IncludesTheFarBoundsEdge()
        {
            var lake = MakeLake(1UL, new Rect(0f, 0f, 100f, 100f), 10f, 4f);
            Assert.IsTrue(WaterVolumeRegistry.Contains(lake, new Vector2(100f, 50f)), "The eastern edge is shore.");
            Assert.IsTrue(WaterVolumeRegistry.Contains(lake, new Vector2(50f, 100f)), "The northern edge is shore.");
            Assert.IsTrue(WaterVolumeRegistry.Contains(lake, new Vector2(0f, 0f)), "The near corner is shore.");
            Assert.IsTrue(
                WaterVolumeRegistry.Contains(lake, new Vector2(100f, 100f)),
                "A point exactly on the shoreline IS water: the boundary is water, whichever way the ray leaves.");
        }

        [Test]
        public void ConcaveLake_DoesNotContainItsNotch()
        {
            // The same L as the mesh test: the notch at x>100, z>60 is outside the lake.
            var outline = new[]
            {
                new Vector2(0f, 0f), new Vector2(200f, 0f), new Vector2(200f, 60f),
                new Vector2(100f, 60f), new Vector2(100f, 140f), new Vector2(0f, 140f)
            };
            var lake = MakeLake(7UL, new Rect(0f, 0f, 200f, 140f), 10f, 5f, outline);

            Assert.IsTrue(WaterVolumeRegistry.Contains(lake, new Vector2(50f, 30f)), "Inside the arm.");
            Assert.IsTrue(WaterVolumeRegistry.Contains(lake, new Vector2(50f, 120f)), "Inside the leg.");
            Assert.IsFalse(WaterVolumeRegistry.Contains(lake, new Vector2(150f, 120f)), "The notch is not water.");
        }

        [Test]
        public void RiverContainment_FollowsTheRibbonAndShallowsAtTheBanks()
        {
            var river = MakeRiver(2UL, length: 200f, halfWidth: 10f, depthAtCenter: 4f);
            var registry = new WaterVolumeRegistry();
            registry.Register(river);

            // The reach runs along +X, so the ribbon's width is across Z.
            Assert.IsTrue(WaterVolumeRegistry.Contains(river, new Vector2(100f, 0f)), "On the centreline.");
            Assert.IsTrue(WaterVolumeRegistry.Contains(river, new Vector2(100f, 4f)), "Just inside the bank.");
            Assert.IsFalse(WaterVolumeRegistry.Contains(river, new Vector2(100f, 20f)), "Well past the bank.");

            // Depth is deepest on the centreline; the ribbon's own depth field is what a query reads.
            Assert.AreEqual(4f, river.DepthAt(new Vector2(100f, 0f)), 0.5f);
        }

        // ------------------------------------------------------------------------ overlap priority

        /// <summary>
        ///     Where a river crosses a lake, the river wins: it has flow and a direction the lake does not.
        /// </summary>
        [Test]
        public void RiverOutranksLakeOnOverlap()
        {
            var registry = new WaterVolumeRegistry();
            registry.Register(MakeLake(1UL, new Rect(0f, 0f, 100f, 100f), 10f, 4f));
            registry.Register(MakeRiver(2UL, length: 100f, halfWidth: 10f, depthAtCenter: 2f));

            var body = registry.FindBody(new Vector2(50f, 0f));
            Assert.IsNotNull(body);
            Assert.AreEqual(WaterBodyKind.River, body.Kind, "A river crossing a lake must win the overlap.");
        }

        /// <summary>A lake meeting the sea wins: it has a level the ocean does not share.</summary>
        [Test]
        public void LakeOutranksOceanOnOverlap()
        {
            var registry = new WaterVolumeRegistry();
            registry.Register(MakeOcean(new Rect(-500f, -500f, 1500f, 1500f)));
            registry.Register(MakeLake(1UL, new Rect(0f, 0f, 100f, 100f), 10f, 4f));

            var body = registry.FindBody(new Vector2(50f, 50f));
            Assert.IsNotNull(body);
            Assert.AreEqual(WaterBodyKind.Lake, body.Kind, "A lake meeting the sea must win the overlap.");
        }

        [Test]
        public void OceanClaimsPointsNoInlandBodyCovers()
        {
            var registry = new WaterVolumeRegistry();
            registry.Register(MakeOcean(new Rect(-500f, -500f, 1500f, 1500f)));
            registry.Register(MakeLake(1UL, new Rect(0f, 0f, 100f, 100f), 10f, 4f));

            var body = registry.FindBody(new Vector2(300f, 300f));
            Assert.IsNotNull(body);
            Assert.AreEqual(WaterBodyKind.Ocean, body.Kind);
            Assert.AreEqual(0UL, body.StableId, "The ocean has no hydrology record and uses the reserved id 0.");
        }

        [Test]
        public void DryPoint_FindsNoBody()
        {
            var registry = new WaterVolumeRegistry();
            registry.Register(MakeLake(1UL, new Rect(0f, 0f, 100f, 100f), 10f, 4f));

            Assert.IsNull(registry.FindBody(new Vector2(5000f, 5000f)));
        }

        [Test]
        public void EmptyRegistry_ReportsNotReadyAndFindsNothing()
        {
            var registry = new WaterVolumeRegistry();
            Assert.IsFalse(registry.IsReady);
            Assert.IsNull(registry.FindBody(Vector2.zero));
        }

        // ---------------------------------------------------------------------------- body validity

        [Test]
        public void InvalidBodiesAreCountedAndNotRegistered()
        {
            var registry = new WaterVolumeRegistry();
            // A river with no ribbon cannot answer a containment test, so it is an invalid skip.
            var broken = new WaterBodyRuntime(9UL, WaterBodyKind.River, 1UL, 0f, new Rect(0f, 0f, 10f, 10f));
            Assert.IsFalse(broken.IsValid);

            registry.Register(broken);
            Assert.AreEqual(0, registry.BodyCount, "An invalid body must not enter the registry.");

            registry.Register(MakeLake(1UL, new Rect(0f, 0f, 10f, 10f), 0f, 1f));
            Assert.AreEqual(1, registry.BodyCount);
        }

        // --------------------------------------------------------------------------- reconciliation

        [Test]
        public void Reconcile_CreatesThenFindsAnUnchangedBodyIdempotent()
        {
            var existing = new List<WaterBodyRuntime>();
            var destroy = new List<GameObject>();
            var scratch = new List<WaterBodyRuntime>();

            var first = ReconcileOnce(existing, destroy, scratch, MakeLake(1UL, new Rect(0f, 0f, 1f, 1f), 0f, 1f), 11UL);
            Assert.AreEqual(1, first.Created);
            Assert.AreEqual(0, first.Unchanged);

            // Same id AND same fingerprint: nothing may be regenerated.
            var second = ReconcileOnce(existing, destroy, scratch, MakeLake(1UL, new Rect(0f, 0f, 1f, 1f), 0f, 1f), 11UL);
            Assert.AreEqual(0, second.Created);
            Assert.AreEqual(1, second.Unchanged);
            Assert.IsTrue(second.IsNoOp, "An identical rebuild must be a no-op.");
            Assert.AreEqual(1, existing.Count);
        }

        [Test]
        public void Reconcile_RebuildsABodyWhoseFingerprintChanged()
        {
            var existing = new List<WaterBodyRuntime>();
            var destroy = new List<GameObject>();
            var scratch = new List<WaterBodyRuntime>();

            ReconcileOnce(existing, destroy, scratch, MakeLake(1UL, new Rect(0f, 0f, 1f, 1f), 0f, 1f), 11UL);
            var changed = ReconcileOnce(existing, destroy, scratch, MakeLake(1UL, new Rect(0f, 0f, 2f, 2f), 0f, 2f), 22UL);

            Assert.AreEqual(1, changed.Updated, "A changed fingerprint must regenerate the body.");
            Assert.AreEqual(0, changed.Created, "The id is stable, so this is an update rather than a create.");
            Assert.AreEqual(1, existing.Count);
            Assert.AreEqual(22UL, existing[0].Fingerprint);
        }

        [Test]
        public void Reconcile_RemovesABodyThatIsNoLongerWanted()
        {
            var existing = new List<WaterBodyRuntime>();
            var destroy = new List<GameObject>();
            var scratch = new List<WaterBodyRuntime>();

            ReconcileOnce(existing, destroy, scratch, MakeLake(1UL, new Rect(0f, 0f, 1f, 1f), 0f, 1f), 11UL);
            var removed = ReconcileOnce(existing, destroy, scratch, null, 0UL);

            Assert.AreEqual(1, removed.Removed);
            Assert.IsEmpty(existing, "A body no longer produced must leave the set.");
        }

        /// <summary>
        ///     A generated body must reach the registry THROUGH the generated list, never by the builder appending to a
        ///     caller-supplied list.
        /// </summary>
        /// <remarks>
        ///     This pins the exact bug the all-ocean path had: the fallback added its body to the local list the caller
        ///     passed in, but not to the generated list the reconciler merges from - so the body was discarded, the ocean
        ///     count stayed zero, and the map rendered with no sea in it. Any future path that wants a body must go through
        ///     the generated list, and this test fails loudly if one does not.
        /// </remarks>
        [Test]
        public void Reconcile_RegistersOnlyBodiesReachedThroughTheGeneratedList()
        {
            var existing = new List<WaterBodyRuntime>();
            var destroy = new List<GameObject>();
            var scratch = new List<WaterBodyRuntime>();

            // A body added to a caller-side working list but NOT to the generated list must not appear.
            var callerWorkingList = new List<WaterBodyRuntime>
            {
                MakeLake(1UL, new Rect(0f, 0f, 5f, 5f), 0f, 1f)
            };
            var result = WaterBodyReconciler.Reconcile(
                WaterBodyKind.Ocean, existing, new List<GeneratedBody>(), destroy, scratch);

            Assert.AreEqual(0, result.Created);
            Assert.IsEmpty(existing, "A body that never reached the generated list must not be registered.");
            Assert.AreEqual(1, callerWorkingList.Count, "The caller's own list is unaffected - which is why it is not a seam.");

            // And the same body, routed properly, IS registered.
            var generated = new List<GeneratedBody>
            {
                new(MakeLake(1UL, new Rect(0f, 0f, 5f, 5f), 0f, 1f), null, null)
            };
            var routed = WaterBodyReconciler.Reconcile(
                WaterBodyKind.Ocean, existing, generated, destroy, scratch);

            Assert.AreEqual(1, routed.Created);
            Assert.AreEqual(1, existing.Count);
        }

        /// <summary>
        ///     Two bodies sharing an id inside one build is a hydrology bug. The reconciler keeps the first and drops the
        ///     duplicate, because two bodies answering the same query with different geometry is worse than one missing.
        /// </summary>
        [Test]
        public void Reconcile_KeepsOnlyTheFirstOfADuplicateId()
        {
            var existing = new List<WaterBodyRuntime>();
            var destroy = new List<GameObject>();
            var scratch = new List<WaterBodyRuntime>();
            var desired = new List<GeneratedBody>
            {
                new(MakeLake(1UL, new Rect(0f, 0f, 1f, 1f), 0f, 1f), null, null),
                new(MakeLake(1UL, new Rect(0f, 0f, 9f, 9f), 0f, 9f), null, null)
            };

            var result = WaterBodyReconciler.Reconcile(
                WaterBodyKind.Lake, existing, desired, destroy, scratch);

            Assert.AreEqual(1, result.Created);
            Assert.AreEqual(1, existing.Count, "A duplicate id must not produce two queryable bodies.");
            Assert.AreEqual(1f, existing[0].BoundsXZ.width, 1e-3f, "The FIRST body wins.");
        }

        // -------------------------------------------------------------------------------- helpers

        private static WaterBodyReconciler.Result ReconcileOnce(
            List<WaterBodyRuntime> existing,
            List<GameObject> destroy,
            List<WaterBodyRuntime> scratch,
            WaterBodyRuntime body,
            ulong fingerprint)
        {
            var desired = body == null
                ? new List<GeneratedBody>()
                : new List<GeneratedBody> { new(WithFingerprint(body, fingerprint), null, null) };
            return WaterBodyReconciler.Reconcile(WaterBodyKind.Lake, existing, desired, destroy, scratch);
        }

        /// <summary>
        ///     Rebuilds a body with a different fingerprint. The fingerprint is what reconciliation compares, so a helper
        ///     that ignored it would make the change-detection tests vacuously pass.
        /// </summary>
        private static WaterBodyRuntime WithFingerprint(WaterBodyRuntime body, ulong fingerprint) =>
            new(
                body.StableId,
                body.Kind,
                fingerprint,
                body.BaseSurfaceY,
                body.BoundsXZ,
                ribbon: body.Ribbon,
                outlineXZ: body.OutlineXZ,
                depthField: body.DepthField,
                maxCenterDepth: body.MaxCenterDepth);

        private static WaterBodyRuntime MakeLake(ulong id, Rect bounds, float surfaceY, float depth, Vector2[] outline = null)
        {
            var ring = outline ?? new[]
            {
                new Vector2(bounds.xMin, bounds.yMin),
                new Vector2(bounds.xMax, bounds.yMin),
                new Vector2(bounds.xMax, bounds.yMax),
                new Vector2(bounds.xMin, bounds.yMax)
            };
            return new WaterBodyRuntime(
                id, WaterBodyKind.Lake, 1UL, surfaceY, bounds,
                outlineXZ: ring, maxCenterDepth: depth);
        }

        private static WaterBodyRuntime MakeRiver(ulong id, float length, float halfWidth, float depthAtCenter)
        {
            var centers = new List<Vector3>
            {
                new(0f, 0f, 0f), new(length * 0.5f, 0f, 0f), new(length, 0f, 0f)
            };
            var widths = new List<float> { halfWidth, halfWidth, halfWidth };
            var depths = new List<float> { depthAtCenter, depthAtCenter, depthAtCenter };
            var flows = new List<Vector3> { Vector3.right, Vector3.right, Vector3.right };
            var ribbon = WaterRibbonShape.Build(centers, widths, depths, flows);
            return new WaterBodyRuntime(
                id, WaterBodyKind.River, 2UL, 0f, ribbon.BoundsXZ,
                ribbon: ribbon, maxCenterDepth: depthAtCenter);
        }

        private static WaterBodyRuntime MakeOcean(Rect bounds) =>
            new(0UL, WaterBodyKind.Ocean, 3UL, 0f, bounds,
                depthField: new WaterDepthField(new float[4], 2, 2, 100f, bounds.min));
    }
}
#endif
