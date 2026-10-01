#region

using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     Adding static blockers to the NavMesh bake must CARVE them out, and the result must be the same thing
    ///     the game does: <c>StreamingNavMeshTileService.AppendNavMeshBlockerSources</c>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS TEST EXISTS IN THIS SHAPE. Fences never blocked anything because
    ///         <c>BuildNavMeshSources</c> fed Recast the terrain plus allowlisted tunnel floors and nothing else,
    ///         while every unit moves by NavMeshAgent path - 51,510 fence pieces with enabled colliders and not one
    ///         polygon of NavMesh affected. The fix is small and its failure modes are all silent: a layer-mask
    ///         typo, an area that is still walkable, or geometry thin enough that Recast's erosion removes it. Each
    ///         produces a NavMesh that looks perfectly healthy and a unit that walks through a fence.
    ///     </para>
    ///     <para>
    ///         WHY IT IS SYNTHETIC. It measures the BAKE's behaviour, not the world's contents, so it needs no world
    ///         session, no 1.78 GB scene load and no baked tile cache. A flat ground box plus one fence panel is the
    ///         whole experiment.
    ///     </para>
    ///     <para>
    ///         WHY IT DRIVES THE PRODUCTION METHOD. A test that re-implemented the source construction would keep
    ///         passing while the service did something else. This appends whatever a real
    ///         <see cref="Zombera.World.StreamingNavMeshTileService" /> appends.
    ///     </para>
    /// </remarks>
    public sealed class FenceNavMeshBlockerTests
    {
        /// <summary>The fence panel's collision size, measured off the placed prefab: 4.00 x 3.01 x 0.29 m.</summary>
        private static readonly Vector3 FencePanelSize = new(4.00f, 3.01f, 0.29f);

        /// <summary>A ground box, so Recast has a walkable surface without dragging a terrain grid into the
        /// test.</summary>
        private static readonly Vector3 GroundSize = new(20f, 0.2f, 20f);

        /// <summary>Big enough that the build bounds never clip the ground or the panel.</summary>
        private static readonly Bounds BuildBounds = new(new Vector3(0f, 5f, 0f), new Vector3(30f, 20f, 30f));

        private GameObject _serviceRoot;
        private GameObject _fenceRoot;

        [TearDown]
        public void TearDown()
        {
            NavMesh.RemoveAllNavMeshData();
            if (_fenceRoot != null) Object.DestroyImmediate(_fenceRoot);
            if (_serviceRoot != null) Object.DestroyImmediate(_serviceRoot);
            _fenceRoot = null;
            _serviceRoot = null;
        }

        [Test]
        public void BlockerSource_RemovesWalkableAreaAtTheFence()
        {
            var ground = GroundSource();

            // THE ARMS ARE MEASURED ONE AT A TIME, WITH THE SESSION CLEARED BETWEEN THEM.
            // NavMesh.CalculateTriangulation() is session-wide, so registering both bakes and counting once returns
            // their SUM - which is how the first version of this test read 16 triangles against a control of 8 and
            // looked like "the blocker added geometry". Nothing here may assume the previous arm is gone.
            RemoveAllNavMesh();
            Bake(ground);
            var controlTriangles = CountTriangles();
            var walkableWithoutBlocker = IsWalkableAt(FenceCentre());
            RemoveAllNavMesh();

            Bake(ground, BlockerFor(FencePanelSize));
            var fenceTriangles = CountTriangles();
            var walkableWithBlocker = IsWalkableAt(FenceCentre());
            RemoveAllNavMesh();

            Assert.Greater(controlTriangles, 0, "the control bake produced no NavMesh - the harness is wrong, not the fence");
            Assert.IsTrue(
                walkableWithoutBlocker,
                "Without a blocker the fence's own position is NOT walkable, so this test cannot tell the two arms " +
                "apart. The ground box does not cover the panel.");

            Assert.IsFalse(
                walkableWithBlocker,
                "The fence's position is still walkable with the blocker added: " + fenceTriangles +
                " triangles against a control of " + controlTriangles + ". The blocker is not reaching Recast - " +
                "check the layer mask, and that its area overrides the ground's.");
        }

        /// <summary>
        ///     Gives <c>NavMeshBlockerMinThicknessMeters</c> its reason, in the same harness: a panel at its authored
        ///     0.29 m is thick enough to be FELT and too thin to be relied on in a voxel bake.
        /// </summary>
        /// <remarks>
        ///     This asserts the THICKENED panel works and that the auto-thickening rule is what produced it. If a
        ///     future change removes the thickening, this test documents the case it was added for - it does not
        ///     claim the thin panel is guaranteed to fail, because that is a Recast implementation detail rather
        ///     than a contract.
        /// </remarks>
        [Test]
        public void BlockerSource_ThickensAPanelToASizeTheBakeCanUse()
        {
            var thin = BlockerFor(FencePanelSize);
            var thinnest = Mathf.Min(thin.size.x, Mathf.Min(thin.size.y, thin.size.z));

            Assert.GreaterOrEqual(
                thinnest,
                0.5f,
                "The blocker source came out " + thinnest.ToString("F2") + "m thick at its thinnest. Recast " +
                "rasterises into ~0.17 m voxels and then erodes by the agent radius, so a " + FencePanelSize.z +
                "m panel is not reliably solid in the heightfield.");
        }

        // ---------------------------------------------------------------- harness

        /// <summary>
        ///     One blocker source for a fence panel of <paramref name="panelSize" />, built by the production
        ///     service so the test measures the code the game runs.
        /// </summary>
        private NavMeshBuildSource BlockerFor(Vector3 panelSize)
        {
            _fenceRoot = new GameObject("navmesh-blocker-fixture");
            _fenceRoot.layer = Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer;

            var box = _fenceRoot.AddComponent<BoxCollider>();
            box.size = panelSize;
            box.center = new Vector3(0f, panelSize.y * 0.5f, 0f);

            var sources = new List<NavMeshBuildSource>(1);
            BlockerService().AppendNavMeshBlockerSources(sources, BuildBounds);

            Assert.AreEqual(
                1,
                sources.Count,
                "the service appended " + sources.Count + " blocker source(s) for ONE BoxCollider on layer " +
                Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer +
                " - check the fixture's layer against the service's navMeshBlockerLayerMask.");
            Assert.AreEqual(
                1,
                sources[0].area,
                "the blocker was baked into area " + sources[0].area + ", which is Walkable for Unity's default " +
                "areas. A blocker must override the ground's area or the hole it carves is still walkable.");

            var source = sources[0];
            Object.DestroyImmediate(_fenceRoot);
            _fenceRoot = null;
            return source;
        }

        /// <summary>
        ///     The service under test, created INACTIVE so Awake/OnEnable do not run: OnEnable publishes a
        ///     process-wide bake hook and subscribes to tile-stream events, none of which a measurement wants.
        /// </summary>
        /// <remarks>
        ///     The component is what makes <c>navMeshBlockerLayerMask</c> and <c>navMeshBlockerArea</c> readable at
        ///     all - they are private serialized fields, and the defaults are the thing under test.
        /// </remarks>
        private Zombera.World.StreamingNavMeshTileService BlockerService()
        {
            if (_serviceRoot == null)
            {
                _serviceRoot = new GameObject("navmesh-blocker-service-probe");
                _serviceRoot.SetActive(false);
                _serviceRoot.AddComponent<Zombera.World.StreamingNavMeshTileService>();
            }

            return _serviceRoot.GetComponent<Zombera.World.StreamingNavMeshTileService>();
        }

        private static NavMeshBuildSource GroundSource() => new()
        {
            shape = NavMeshBuildSourceShape.Box,
            size = GroundSize,
            transform = Matrix4x4.TRS(new Vector3(0f, -GroundSize.y * 0.5f, 0f), Quaternion.identity, Vector3.one),
            area = 0
        };

        /// <summary>Where the panel stands: the middle of it, one metre up, at the origin.</summary>
        private static Vector3 FenceCentre() => new(0f, 1f, 0f);

        /// <summary>Registers a bake of exactly <paramref name="sources" /> and leaves it registered, so the
        /// caller measures only its own arm.</summary>
        private static void Bake(params NavMeshBuildSource[] sources)
        {
            var settings = NavMesh.GetSettingsByID(0);
            var data = NavMeshBuilder.BuildNavMeshData(
                settings, new List<NavMeshBuildSource>(sources), BuildBounds, Vector3.zero, Quaternion.identity);

            Assert.IsNotNull(data, "BuildNavMeshData returned null - the bake itself failed");
            Assert.IsTrue(NavMesh.AddNavMeshData(data).valid, "the baked NavMeshData could not be registered");
        }

        /// <summary>Triangles currently registered in the session. Callers must clear first - this is session-wide,
        /// not per-bake.</summary>
        private static int CountTriangles()
        {
            var triangulation = NavMesh.CalculateTriangulation();
            return triangulation.indices != null ? triangulation.indices.Length / 3 : 0;
        }

        private static bool IsWalkableAt(Vector3 point)
        {
            var filter = new NavMeshQueryFilter { areaMask = NavMesh.AllAreas, agentTypeID = 0 };
            return NavMesh.SamplePosition(point, out _, 1.0f, filter);
        }

        private static void RemoveAllNavMesh() => NavMesh.RemoveAllNavMeshData();
    }
}
