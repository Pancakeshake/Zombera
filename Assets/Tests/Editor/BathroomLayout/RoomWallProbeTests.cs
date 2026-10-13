using System;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;
using Object = UnityEngine.Object;

namespace Zombera.Tests.Editor.BathroomLayout
{
    /// <summary>
    ///     Covers <see cref="RoomWallProbe"/> — reading a room's finished wall faces from the geometry around
    ///     its bounds.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THESE ARE WORTH HAVING because the probe's whole job is a sign, and getting that sign wrong
    ///     produces no symptom in the probe itself: it simply finds no wall and hands back the volume's
    ///     bounds, which is exactly the state that buried props in the plaster. Measured — the first version
    ///     computed the box's face AWAY from the room instead of toward it, rejected all four walls of the
    ///     5x5 bathroom, and reported all-zero insets that read as "this room has no wall inset".
    ///     </para>
    ///     <para>
    ///     THE GEOMETRY LIVES IN A PREVIEW SCENE, not in whatever the editor has open. A test that builds
    ///     cubes in the user's scene leaves it dirty, and a dirty scene is what makes the Test Runner offer to
    ///     save a ~1.7 GB generated world. Unity cubes have exactly their scaled extent as mesh bounds, so
    ///     every expected inset below is arithmetic rather than a recorded number.
    ///     </para>
    /// </remarks>
    public sealed class RoomWallProbeTests
    {
        /// <summary>A 4 x 4 m room on the origin, floor at y = 0.</summary>
        private static Rect Room() => Rect.MinMaxRect(0f, 0f, 4f, 4f);

        /// <summary>
        ///     Runs <paramref name="body"/> against a room root in its own scene, and destroys everything
        ///     afterwards — including on a failed assertion, so a failure cannot leak cubes into the editor.
        /// </summary>
        private static void InIsolatedRoom(Action<Transform> body)
        {
            var scene = EditorSceneManager.NewPreviewScene();
            var root = new GameObject("Room");
            SceneManager.MoveGameObjectToScene(root, scene);

            try
            {
                body(root.transform);
            }
            finally
            {
                Object.DestroyImmediate(root);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>
        ///     A wall-thickness box in the room's own scene.
        /// </summary>
        /// <remarks>
        ///     THE OBJECT IS MOVED INTO THE SCENE BEFORE IT IS PARENTED. <c>MoveGameObjectToScene</c> only
        ///     accepts a scene ROOT, so parenting first fails with "Gameobject is not a root in a scene" —
        ///     measured, that was all four of these tests. Once both are in the same scene, the parent is an
        ///     ordinary reparent, and the room root sits at the origin with identity rotation, so the local
        ///     position given here is also the world position.
        /// </remarks>
        private static void Box(Transform parent, string name, Vector3 centre, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            SceneManager.MoveGameObjectToScene(go, parent.gameObject.scene);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = centre;
            go.transform.localScale = size;
        }

        /// <summary>
        ///     A 0.2 m thick wall on the +X bound whose inner face is <paramref name="inset"/> inside it,
        ///     spanning the whole run so all three of the probe's samples land on it.
        /// </summary>
        private static void WallOnPlusX(Transform parent, float inset) =>
            Box(parent, "SM_Wall", new Vector3(4f - inset + 0.1f, 1.5f, 2f), new Vector3(0.2f, 3f, 4.4f));

        [Test]
        public void ResolveInterior_SeatsAgainstAThinnerWallFaceRatherThanTheBound()
        {
            InIsolatedRoom(root =>
            {
                WallOnPlusX(root, 0.1f);

                var insets = new float[RoomWallProbe.WallCount];
                var result = RoomWallProbe.ResolveInterior(root, Room(), 0f, insets, out var walls);

                Assert.GreaterOrEqual(walls, 1, "the +X wall is a plain upright slab and must be found");
                Assert.AreEqual(0.1f, insets[1], 0.002f,
                    "the +X face is 0.1 m inside its bound, so a prop seated off the bound is buried");
                Assert.AreEqual(3.9f, result.xMax, 0.002f, "the measured rectangle must end at the plaster");
                Assert.AreEqual(0f, result.xMin, 0.002f, "a wall that was not built must leave its bound alone");
            });
        }

        [Test]
        public void ResolveInterior_LeavesAFlushWallOnItsBound()
        {
            InIsolatedRoom(root =>
            {
                // The inner face is exactly on the bound and the piece extends OUTWARD from it, which is the
                // measured case for the 5x5 bathroom's -X and -Z walls.
                Box(root, "SM_Wall", new Vector3(4.1f, 1.5f, 2f), new Vector3(0.2f, 3f, 4.4f));

                var insets = new float[RoomWallProbe.WallCount];
                var result = RoomWallProbe.ResolveInterior(root, Room(), 0f, insets, out _);

                Assert.AreEqual(0f, insets[1], 0.002f, "a wall flush to the bound needs no inset");
                Assert.AreEqual(4f, result.xMax, 0.002f, "and must not pull the rectangle inward");
            });
        }

        [Test]
        public void ResolveInterior_KeepsTheAuthoredBoundsWhenThereIsNoWallGeometry()
        {
            InIsolatedRoom(root =>
            {
                // A floor slab only: short in Y, so it is not a wall, and there is nothing else to measure.
                Box(root, "SM_Floor", new Vector3(2f, -0.05f, 2f), new Vector3(4f, 0.1f, 4f));

                var insets = new float[RoomWallProbe.WallCount];
                var result = RoomWallProbe.ResolveInterior(root, Room(), 0f, insets, out var walls);

                Assert.AreEqual(0, walls, "a floor must not be read as a wall");
                Assert.AreEqual(0f, result.xMin, 0.0001f, "an unmeasurable room keeps its authored bounds");
                Assert.AreEqual(4f, result.xMax, 0.0001f, "an unmeasurable room keeps its authored bounds");
                Assert.AreEqual(0f, result.yMin, 0.0001f, "an unmeasurable room keeps its authored bounds");
                Assert.AreEqual(4f, result.yMax, 0.0001f, "an unmeasurable room keeps its authored bounds");
            });
        }

        [Test]
        public void ResolveInterior_IgnoresPropsThisToolPlaced()
        {
            InIsolatedRoom(root =>
            {
                var layouts = new GameObject(RoomObjectHierarchy.RootName);
                SceneManager.MoveGameObjectToScene(layouts, root.gameObject.scene);
                layouts.transform.SetParent(root, false);

                // A tall wardrobe overlapping the wall plane, and NOTHING else on the +X bound. It is upright,
                // thin across the axis it faces, covers every sample along the run and sits within the inset
                // band — so without the props rule it measures as a wall at 0.15 and the room shrinks to it.
                Box(layouts.transform, "Wardrobe", new Vector3(4f, 1f, 2f), new Vector3(0.3f, 2f, 1f));

                var insets = new float[RoomWallProbe.WallCount];
                RoomWallProbe.ResolveInterior(root, Room(), 0f, insets, out var walls);

                Assert.AreEqual(0, walls, "a placed prop must not be measured as the wall it stands in front of");
                Assert.AreEqual(0f, insets[1], 0.0001f, "and must not shrink the room");
            });
        }
    }
}
