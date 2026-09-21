#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Ocean;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// <see cref="WaterBodyReconciler" />: which host a body keeps across a rebuild, and which one is destroyed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     This is a pure function over two lists, so it is driven directly with no scene and no water system. That
    ///     matters because the defect it now guards was invisible from every other angle: on a real build the water
    ///     system reported <c>bodies ocean=1 lake=1 river=1 skips=0</c> and the volume registry answered queries
    ///     correctly, while the <c>Rivers</c> folder was EMPTY and nothing rendered.
    ///     </para>
    ///     <para>
    ///     THE RULE: a fingerprint match may only let a body keep its host while that host still EXISTS.
    ///     <c>WorldWaterSystem.EnsureGeneratedFolder</c> recreates each generated folder once per build, which destroys
    ///     every host beneath it before this reconciler runs - so an unchanged body whose host is gone must be
    ///     re-materialised, not left pointing at a destroyed GameObject.
    ///     </para>
    /// </remarks>
    public sealed class WaterBodyReconcilerTests
    {
        private readonly List<GameObject> _created = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null)
                    Object.DestroyImmediate(_created[i]);
            }

            _created.Clear();
        }

        [Test]
        public void Reconcile_UnchangedBodyWithALiveHost_KeepsTheExistingHost()
        {
            var existing = new List<WaterBodyRuntime>();
            var body = Lake(7UL, fingerprint: 100UL);
            var first = Host("Lake_7_first");
            Reconcile(existing, body, first);
            Assert.AreEqual(first, existing[0].MeshHost, "the first pass adopts its own host");

            // Same id, same fingerprint, a NEW host - the cheap path. Destroying the new host and keeping the old is the
            // entire reason the fingerprint exists, so it has to survive the destroyed-host fix.
            var again = Lake(7UL, fingerprint: 100UL);
            var second = Host("Lake_7_second");
            var destroy = new List<GameObject>();
            var result = Reconcile(existing, again, second, destroy);

            Assert.AreEqual(1, result.Unchanged);
            Assert.AreEqual(0, result.Updated);
            Assert.AreEqual(1, existing.Count);
            Assert.AreEqual(first, existing[0].MeshHost, "the live host is kept, not replaced");
            CollectionAssert.Contains(destroy, second, "the redundant new host is destroyed");
        }

        [Test]
        public void Reconcile_UnchangedBodyWhoseHostWasDestroyed_AdoptsTheNewHost()
        {
            var existing = new List<WaterBodyRuntime>();
            var body = Lake(7UL, fingerprint: 100UL);
            var first = Host("Lake_7_first");
            Reconcile(existing, body, first);

            // What EnsureGeneratedFolder does to every host, every build: destroys it with the folder.
            Object.DestroyImmediate(first);

            var again = Lake(7UL, fingerprint: 100UL);
            var second = Host("Lake_7_second");
            var destroy = new List<GameObject>();
            var result = Reconcile(existing, again, second, destroy);

            // Without the live-host check this reports Unchanged and DESTROYS `second`, leaving a registered body whose
            // MeshHost is a destroyed object - water that answers queries and draws nothing.
            Assert.AreEqual(0, result.Unchanged, "a body whose host is gone is not 'unchanged'");
            Assert.AreEqual(1, result.Updated);
            Assert.AreEqual(1, existing.Count);
            Assert.AreEqual(second, existing[0].MeshHost, "the freshly built host is adopted");
            CollectionAssert.DoesNotContain(destroy, second, "the only surviving host must not be destroyed");
        }

        [Test]
        public void Reconcile_MeshlessBodyPair_StaysUnchanged()
        {
            // A body that legitimately produced no mesh carries a null host on BOTH sides. It must stay Unchanged: the
            // destroyed-host fix must not mistake "never had a host" for "host was destroyed", or every mesh-less body
            // would be re-counted as Updated on every rebuild and the fingerprint gate would stop being a gate.
            var existing = new List<WaterBodyRuntime>();
            Reconcile(existing, Lake(7UL, 100UL), host: null);
            Assert.AreEqual(1, existing.Count);
            Assert.IsNull(existing[0].MeshHost);

            var result = Reconcile(existing, Lake(7UL, 100UL), host: null);

            Assert.AreEqual(1, result.Unchanged);
            Assert.AreEqual(0, result.Updated);
            Assert.IsTrue(result.IsNoOp, "an identical rebuild of a mesh-less body is still a no-op");
        }

        [Test]
        public void Reconcile_ChangedFingerprint_AdoptsTheNewHostAndDestroysTheOld()
        {
            var existing = new List<WaterBodyRuntime>();
            Reconcile(existing, Lake(7UL, 100UL), Host("Lake_7_a"));
            var old = existing[0].MeshHost;

            var changed = Lake(7UL, fingerprint: 200UL);
            var replacement = Host("Lake_7_b");
            var destroy = new List<GameObject>();
            var result = Reconcile(existing, changed, replacement, destroy);

            Assert.AreEqual(1, result.Updated);
            Assert.AreEqual(replacement, existing[0].MeshHost);
            CollectionAssert.Contains(destroy, old, "the superseded host is destroyed");
        }

        [Test]
        public void Reconcile_NewBody_IsCreated()
        {
            var existing = new List<WaterBodyRuntime>();
            var host = Host("Lake_7");

            var result = Reconcile(existing, Lake(7UL, 100UL), host);

            Assert.AreEqual(1, result.Created);
            Assert.AreEqual(1, existing.Count);
            Assert.AreEqual(host, existing[0].MeshHost);
        }

        [Test]
        public void Reconcile_BodyNoLongerWanted_IsRemovedWithItsHost()
        {
            var existing = new List<WaterBodyRuntime>();
            Reconcile(existing, Lake(7UL, 100UL), Host("Lake_7"));
            var stale = existing[0].MeshHost;

            var destroy = new List<GameObject>();
            var result = WaterBodyReconciler.Reconcile(
                WaterBodyKind.Lake, existing, new List<GeneratedBody>(), destroy, new List<WaterBodyRuntime>());

            Assert.AreEqual(1, result.Removed);
            Assert.AreEqual(0, existing.Count);
            CollectionAssert.Contains(destroy, stale, "a dropped body takes its host with it");
        }

        [Test]
        public void Reconcile_BodyWithoutTheGeometryItsKindNeeds_IsSkipped()
        {
            var existing = new List<WaterBodyRuntime>();
            // A lake with no outline cannot answer a containment test, so it is not a body the renderer should keep.
            var invalid = new WaterBodyRuntime(7UL, WaterBodyKind.Lake, 100UL, 0f, new Rect(0f, 0f, 1f, 1f));
            var host = Host("Lake_7_invalid");

            var result = Reconcile(existing, invalid, host);

            Assert.AreEqual(0, result.Created);
            Assert.AreEqual(0, existing.Count);
        }

        /// <summary>A valid lake body: a lake needs a ring of at least three points to be a body at all.</summary>
        private static WaterBodyRuntime Lake(ulong stableId, ulong fingerprint) => new(
            stableId,
            WaterBodyKind.Lake,
            fingerprint,
            30f,
            new Rect(0f, 0f, 100f, 100f),
            outlineXZ: new[]
            {
                new Vector2(0f, 0f), new Vector2(100f, 0f), new Vector2(100f, 100f)
            },
            maxCenterDepth: 6f);

        private GameObject Host(string name)
        {
            var host = new GameObject(name);
            _created.Add(host);
            return host;
        }

        private static WaterBodyReconciler.Result Reconcile(
            List<WaterBodyRuntime> existing,
            WaterBodyRuntime body,
            GameObject host,
            List<GameObject> destroy = null) =>
            WaterBodyReconciler.Reconcile(
                WaterBodyKind.Lake,
                existing,
                new List<GeneratedBody> { new(body, host, null) },
                destroy ?? new List<GameObject>(),
                new List<WaterBodyRuntime>());
    }
}
#endif
