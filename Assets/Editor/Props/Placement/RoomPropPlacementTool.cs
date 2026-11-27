#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Places props into a room and saves the result as a layout prefab — the machinery behind
    ///     <see cref="BuildPropPlacementWindow"/>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE WORKFLOW IS STAGE, PLACE, SAVE. A building prefab is instanced into the open scene so its
    ///     rooms can be inspected and hand-adjusted; placements live in the scene; a layout is written to
    ///     disk only when asked. The scene instance is a WORKBENCH, never a destination — nothing here
    ///     saves the scene, and discarding the instance loses only work the caller chose not to save.
    ///     </para>
    ///     <para>
    ///     SAVE IS TWO DIFFERENT OPERATIONS and the distinction matters:
    ///     <list type="bullet">
    ///     <item><description><see cref="SavePlacementToPrefab"/> writes what is IN THE SCENE. It is what
    ///     a hand adjustment is saved with, and it is correct after the user has moved things.</description></item>
    ///     <item><description><see cref="BuildLayoutPrefab"/> re-runs the placer and writes the result,
    ///     ignoring the scene. It is what "generate a layout" means.</description></item>
    ///     </list>
    ///     The auto-save toggle uses the second: re-running the placer is idempotent, whereas saving the
    ///     scene's current state after a re-place would be ambiguous.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacementTool
    {
        /// <summary>How far off a wall a doorway may sit and still be counted as being in it.</summary>
        private const float DoorWallTolerance = 0.6f;

        /// <summary>The cell size the generator builds rooms on, used to round a footprint into cells.</summary>
        public const float DefaultCellSize = 3f;

        /// <summary>A staged building instance and everything found in it.</summary>
        public sealed class Session
        {
            public GameObject Root;
            public string PrefabPath;
            public readonly List<RoomScan.RoomCandidate> Rooms = new(8);
            public string Report = string.Empty;
        }

        // ── Staging ───────────────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Instances a building prefab into the PROP STUDIO scene and scans its rooms, replacing any
        ///     previous session.
        /// </summary>
        /// <param name="prefabPath"><c>Assets/</c>-rooted path to a generated building prefab.</param>
        /// <param name="cellSize">Generator cell size, used to round a room's footprint into cells.</param>
        /// <param name="clearPrevious">True to remove any building already staged.</param>
        /// <param name="studioMessage">What happened to the studio scene, for the caller to report.</param>
        /// <returns>Null when the prefab is missing, or when the user declined to switch scenes.</returns>
        /// <remarks>
        ///     <para>
        ///     STAGING SWITCHES TO A DEDICATED SCENE, creating it if it does not exist. The active scene in
        ///     this project is usually a generated world, and a staged building dropped into it is lost
        ///     among a million other objects, one stray Ctrl+S away from being written into a ~1.7 GB scene
        ///     that must never be saved. <see cref="PropStudioScene"/> owns that transition, including
        ///     asking before unsaved work is discarded.
        ///     </para>
        ///     <para>
        ///     The instance is placed at the ORIGIN with identity rotation, and the studio scene is opened
        ///     SINGLE, so that origin is the scene's own. The prefab's children are authored at those
        ///     coordinates, so a building staged anywhere else is still correct — but at the origin it is
        ///     also directly comparable with what the generator produces.
        ///     </para>
        ///     <para>
        ///     TWO OVERLOADS RATHER THAN A DEFAULTED <c>clearPrevious</c>, because C# requires optional
        ///     parameters to come after required ones and an <c>out</c> parameter is always required.
        ///     </para>
        /// </remarks>
        public static Session Stage(
            string prefabPath, float cellSize, bool clearPrevious, out string studioMessage)
        {
            studioMessage = null;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                studioMessage = "No prefab at " + prefabPath;
                return null;
            }

            // Before anything is created, so a declined switch leaves the scene exactly as it was.
            if (!PropStudioScene.EnsureOpen(out studioMessage))
                return null;

            if (clearPrevious)
            {
                // Removes EVERY staged building, not just this session's. The studio persists between runs,
                // so a building staged in a previous session is still sitting there and would otherwise
                // accumulate one copy per stage.
                Discard();

                ClearAllPlacementContainers();
            }

            var session = new Session
            {
                Root = (GameObject)PrefabUtility.InstantiatePrefab(prefab),
                PrefabPath = prefabPath,
            };

            session.Root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            session.Root.name = prefab.name + "_Stage";

            // InstantiatePrefab puts the instance in the ACTIVE scene, which is the studio by this point;
            // moving explicitly keeps that true even if a caller opened the studio additively.
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(
                session.Root, UnityEngine.SceneManagement.SceneManager.GetActiveScene());

            session.Rooms.AddRange(RoomScan.FindRooms(session.Root, cellSize));
            session.Report = RoomScan.Describe(session.Rooms);

            Debug.Log($"[PropPlacement] Staged '{prefab.name}' in " + PropStudioScene.ScenePath +
                      $" with {session.Rooms.Count} room(s).\n" + session.Report);
            return session;
        }

        /// <summary>
        ///     Instances a building prefab into the Prop Studio scene, replacing any previous session.
        /// </summary>
        /// <remarks>For tooling and tests that only care whether staging succeeded.</remarks>
        public static Session Stage(string prefabPath, float cellSize, bool clearPrevious = true) =>
            Stage(prefabPath, cellSize, clearPrevious, out _);

        /// <summary>
        ///     Builds a session around a building ALREADY in the studio, without instancing another copy.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE STUDIO'S NORMAL FLOW STAGES ONCE AND THEN WORKS ON THAT COPY: Clear Placed, then Place.
        ///     This is that flow's missing entry point — the only alternatives were <see cref="Stage"/>, which
        ///     instantiates a SECOND building at the SAME ORIGIN so the two interpenetrate and the placer
        ///     looks like it is stacking props, or nothing at all.
        ///     </para>
        ///     <para>
        ///     MEASURED, WHICH IS WHY THIS EXISTS: three buildings ended up at the origin with identical
        ///     bounds — two hand-made references and one staged diagnostic copy — and every prop in the room
        ///     was then read as overlapping and mis-faced because three copies shared the space. Nothing was
        ///     wrong with any single copy.
        ///     </para>
        ///     <para>
        ///     It also does NOT touch the scene: no instantiation, no discard, no scene switch, so a caller
        ///     cannot disturb work that is already staged.
        ///     </para>
        /// </remarks>
        public static Session Adopt(GameObject root, float cellSize)
        {
            if (root == null)
                return null;

            var session = new Session { Root = root };
            session.Rooms.AddRange(RoomScan.FindRooms(root, cellSize));
            session.Report = RoomScan.Describe(session.Rooms);

            Debug.Log($"[PropPlacement] Adopted the staged '{root.name}' in place " +
                      $"({session.Rooms.Count} room(s)); nothing was instantiated or discarded.");
            return session;
        }

        /// <summary>Removes the staged building and any placements under it.</summary>
        public static void Discard()
        {
            // Matched on our own suffix. Nothing the user authored carries it, so a scene object is never
            // destroyed by a heuristic about what it looks like.
            var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
            {
                var go = roots[i];
                if (go == null || !go.name.EndsWith("_Stage", System.StringComparison.Ordinal))
                    continue;

                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        ///     Destroys any <c>RoomLayouts</c> container left at the studio's root.
        /// </summary>
        /// <remarks>
        ///     A safety net for a container whose parent building was already removed by hand. Normally it is
        ///     a child of the staged root and goes with it, but one orphaned at the root would otherwise
        ///     survive every re-stage and slowly fill the studio with furniture from earlier sessions.
        /// </remarks>
        private static void ClearAllPlacementContainers()
        {
            var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
            {
                var go = roots[i];
                if (go == null ||
                    !string.Equals(go.name, RoomObjectHierarchy.RootName, System.StringComparison.Ordinal))
                    continue;

                Object.DestroyImmediate(go);
            }
        }

        // ── Placement ─────────────────────────────────────────────────────────────────────────────

        /// <summary>A fresh seed for one placement, so pressing Place again is a re-roll.</summary>
        /// <remarks>
        ///     <para>
        ///     A GLOBAL RNG WOULD BE THE WRONG SOURCE. <c>UnityEngine.Random</c> is a single stream that the
        ///     world build and anything else in the editor also draw from, so seeding a room from it would both
        ///     disturb them and make the room depend on how much of the world had been generated first. A Guid
        ///     is independent of everything, costs one call per placement, and needs no state.
        ///     </para>
        ///     <para>
        ///     Masked to 31 bits because the placer indexes lists with the seed, and a negative value would
        ///     index backwards.
        ///     </para>
        /// </remarks>
        /// <summary>What one placement run produced.</summary>
        public struct PlacementResult
        {
            public bool Ok;
            public int Placed;
            public string Reason;

            /// <summary>
            ///     The room-local poses the placer actually used, in the order they were instantiated.
            /// </summary>
            /// <remarks>
            ///     Reported rather than discarded because instantiation and planning are separate steps: a
            ///     caller that re-plans to find out what happened gets a SECOND answer, and nothing
            ///     guarantees the two agree. That is exactly how a prop was diagnosed as breaching a room in
            ///     a frame the placer never used.
            /// </remarks>
            public List<RoomPropPlacement> Placements;
        }
    }
}
#endif
