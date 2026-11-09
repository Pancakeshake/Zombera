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
        public static int NewSeed() => System.Guid.NewGuid().GetHashCode() & 0x7FFFFFFF;

        /// <summary>
        ///     Runs the placer for one room and instantiates the result into the scene.
        /// </summary>
        /// <param name="session">The staged building.</param>
        /// <param name="room">The room to dress.</param>
        /// <param name="palette">Palette supplying the props, roles and clearances.</param>
        /// <param name="avoidDoorWall">
        ///     True to reserve the doorway's whole wall, keeping the entrance clear.
        /// </param>
        /// <param name="seed">
        ///     Chooses among equally good walls, modules and anchors, so two rooms of the same size need not
        ///     come out identical. 0 makes the layout deterministic, which is what a diagnostic wants; the
        ///     generator passes a real per-room value and the panel passes <see cref="NewSeed"/> so a second
        ///     press of Place is a re-roll rather than a replay.
        /// </param>
        public static PlacementResult Place(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette, bool avoidDoorWall,
            int seed = 0, bool isFireStation = false, // fire-station dispatch
            bool reserveAllDoorWalls = false) // high-school dispatch
        {
            var result = new PlacementResult();

            if (session?.Root == null || room == null || palette == null)
            {
                result.Reason = "nothing to place into — stage a prefab and pick a room and palette first";
                return result;
            }

            if (!palette.ValidateAndLog())
            {
                result.Reason = $"palette '{palette.name}' is not placeable — see the console";
                return result;
            }

            var request = BuildRequest(room, palette, avoidDoorWall, seed, reserveAllDoorWalls);

            // BEDROOM RULES GO ON THE REQUEST AFTER IT IS BUILT, because they need the SESSION: which bedroom is
            // the master depends on the other bedrooms in the same building, and BuildRequest only ever sees one
            // room. Silent for every room type that has not asked for them.
            ApplyBedroomArchetype(session, room, palette, ref request, seed);

            // And the living room's, which need nothing but the room. Silent for every other room type.
            ApplyLivingRoomArchetype(room, ref request);

            var modules = palette.BuildModules();
            var placements = new List<RoomPropPlacement>(8);

            // A KITCHEN IS ONE OBJECT, NOT ONE PROP PER ROLE. The scatter path below hands each required role its
            // own wall, which is what a bathroom wants; a fitted run is a single unbroken line and takes its own
            // path. Measured before this existed: an 11.8 x 5.9 m kitchen dressed with 4 props, one per role.
            if (palette.fittedRun)
            {
                var fitted = PlaceFittedRun(session, room, palette, request, modules, seed);
                HousePropTagStamper.StampHouse(session, modules);
                return fitted;
            }

            var requiredRoles = palette.RequiredRoles; // fire-station dispatch
            var optionalRoles = palette.OptionalRoles; // fire-station dispatch
            FireStationProps.Apply(isFireStation, room.RoomName, request, modules, ref requiredRoles, ref optionalRoles); // fire-station dispatch

            if (!RoomPropPlacer.TryPack(request, modules, requiredRoles, optionalRoles, // fire-station dispatch
                    placements, out var reason))
            {
                result.Reason = reason;
                Debug.LogWarning($"[PropPlacement] {room.Label} left EMPTY: {reason}.");
                return result;
            }

            var container = ReplaceContainer(session, room);
            result.Placements = placements;
            result.Placed = InstantiateAll(container.transform, session.Root.transform, room,
                palette, placements);
            HousePropTagStamper.StampHouse(session, modules);
            result.Ok = result.Placed > 0;
            result.Reason = result.Ok
                ? $"placed {result.Placed} prop(s) for {room.Label}"
                : "the placer returned a set but nothing instantiated";

            // The seed is logged because it is the only way to reproduce a layout that was accepted, or to
            // regenerate a room the user has since moved props in.
            Debug.Log($"[PropPlacement] {result.Reason} (seed={seed}, wall reserved mask={request.BlockedWalls}).");
            return result;
        }

        /// <summary>
        ///     Exposes the request the tool would build for a room, so a diagnostic can replay the placer
        ///     without restating the room-local conversion.
        /// </summary>
        public static RoomPlacementRequest BuildRequestForDiagnostics(
            RoomScan.RoomCandidate room, RoomPropPalette palette, bool avoidDoorWall, int seed = 0,
            bool reserveAllDoorWalls = false) =>
            BuildRequest(room, palette, avoidDoorWall, seed, reserveAllDoorWalls);

        /// <summary>
        ///     Builds the placer's request for one room, in the ROOM-LOCAL frame the placer works in.
        /// </summary>
        /// <remarks>
        ///     THE RECT IS CONVERTED HERE AND THE OPENINGS ALREADY ARE. <see cref="RoomScan"/> resolves a room's
        ///     rectangle at its BUILDING-LOCAL position, because that is how <c>RoomVolume</c> is authored,
        ///     while the placer works and reports in ROOM-LOCAL space with the origin at the room's own corner.
        ///     Passing the building-local rect straight through double-counts the room's position — measured, a
        ///     3x6 m bathroom at x 7.50..10.50 had its tub placed at world x 17.35 instead of 8.35, one whole
        ///     room-width and a half out.
        /// </remarks>
        private static RoomPlacementRequest BuildRequest(
            RoomScan.RoomCandidate room, RoomPropPalette palette, bool avoidDoorWall, int seed,
            bool reserveAllDoorWalls = false)
        {
            var request = new RoomPlacementRequest
            {
                Interior = new Rect(0f, 0f, room.Interior.width, room.Interior.height),
                FloorY = room.FloorY,
                DoorBand = palette.doorBand,
                WindowBand = palette.windowBand,
                ModuleGap = palette.moduleGap,
                EndInset = palette.endInset,
                FreestandingGap = palette.freestandingGap,
                WallBackGap = palette.wallBackGap,
                MaxAccessories = palette.maxAccessories,
                Label = room.Label,

                // WITHOUT THIS EVERY ROOM OF A GIVEN SIZE PLACES IDENTICALLY. Randomisation was implemented
                // and verified in the placer, but nothing in the generator path ever set the seed, so it was
                // dead code: two same-size bathrooms in one generated building came out byte-identical.
                Seed = seed,

                // GATED, AND OFF UNLESS THE PALETTE ASKS. With this false the placer produces exactly what it
                // produced before corners existed; with it true the run may turn an L or a U, and the seed picks
                // among the shapes the room can actually carry.
                RandomiseLayout = palette.randomiseLayout,

                // A GROUP ROLE, if the palette asks for one — chairs around a table. Parsed here rather than
                // stored as an enum on the palette so the asset keeps reading as text like requiredRoles does.
                SeatRole = ParseRole(palette.seatRole),
                SeatAnchorRole = ParseRole(palette.seatAnchorRole),

                // THE FOCAL WALL. A role named here goes in the middle of its run rather than at the end of it,
                // because the seating is aimed at it and a corner leaves the seating nowhere to stand.
                CentredRoles = palette.centredRoles,
                CornerClearance = palette.cornerClearance,

                // WHICH SIDES ARE REALLY WALL. Null for a rectangular room, which keeps all four solid;
                // otherwise each run is clipped to what the room's own rectangles say, and a side that is
                // entirely seam with the room's other arm comes back zero-length and stops being a candidate.
                WallSolid = room.WallSolid,
            };

            // THE OPENINGS ARE ALREADY ROOM-LOCAL, so the rect is the only thing converted. Measured: the 5x5
            // bathroom's door is at room-local (-0.03, 1.50), and subtracting the room's building-local corner
            // from that put the request's doorway at (-10.53, -6.00) — 12 m outside a 2.9 x 5.9 m room. Every
            // consequence of a doorway then silently did nothing: no wall was ever reserved, no keep-clear span
            // was ever cut out of a run, and furniture sat across the doorway on 8 seeds out of 8.
            for (var i = 0; i < room.Doorways.Count; i++)
                request.Doorways.Add(new RoomDoorway(room.Doorways[i].Position));

            for (var i = 0; i < room.Windows.Count; i++)
                request.Windows.Add(new RoomWindow(room.Windows[i].Position));

            // THE PALETTE CAN DEMAND IT, and then the window's toggle cannot turn it off. A persisted preference
            // is the wrong place for a rule about a room: the tool window remembers whatever was last clicked, so
            // a room type that needs its doorway kept clear would lose that the moment somebody unticked a box for
            // a different room.
            request.BlockedWalls = avoidDoorWall || palette.avoidDoorWalls
                ? RoomPropPlacer.BuildDoorWallMask(request.Interior, request.Doorways, DoorWallTolerance)
                : 0;
            if (reserveAllDoorWalls) request.BlockedWalls |= RoomPropPlacer.BuildAllDoorWallMask(request.Interior, request.Doorways, DoorWallTolerance); // high-school dispatch

            // THE PALETTE'S BUDGET AND FILL ROLES BELONG TO EVERY ROOM TYPE, not just the bedroom. Both used to be
            // copied inside `ApplyBedroomArchetype`, which returns unless the room is named a Bedroom — so a hallway
            // palette setting `propBudget = 3` had no effect at all and a 2.9 x 9.0 m hall came out with 4 props
            // against its own declared ceiling. Anything a palette states about how much a room holds is a statement
            // about the ROOM, and the room type it dresses does not change that.
            request.PropBudget = palette.propBudget;

            var fill = palette.FillRoles;
            for (var i = 0; i < fill.Count; i++)
                request.FillRoles.Add(fill[i]);

            // THE PALETTE'S OWN NAMED PIECES AND ATTACHMENTS, likewise for every room type. The bedroom's list is
            // built separately, in ApplyBedroomArchetype, because it needs the SESSION — which bedroom is the master
            // depends on the other bedrooms in the same building. These two need nothing but the palette.
            var preferred = palette.BuildPreferredGroups();
            for (var i = 0; i < preferred.Count; i++)
                request.PreferredGroups.Add(preferred[i]);

            var attachments = palette.BuildAttachments();
            for (var i = 0; i < attachments.Count; i++)
                request.Attachments.Add(attachments[i]);

            return request;
        }

        /// <summary>
        ///     Finds or creates the room folder that holds one room's props, clearing any previous run.
        /// </summary>
        /// <remarks>
        ///     The folder comes from <see cref="RoomObjectHierarchy"/>, so the tool writes exactly the
        ///     hierarchy the modular building generator writes: <c>RoomLayouts/&lt;RoomType&gt;/&lt;Room&gt;</c>.
        ///     A building dressed here and a building dressed by the generator then read the same way, and
        ///     anything that walks the hierarchy only has to understand one shape.
        /// </remarks>
        private static GameObject ReplaceContainer(Session session, RoomScan.RoomCandidate room)
        {
            ClearPlaced(session, room);

            var folder = RoomObjectHierarchy.EnsureRoomFolder(
                session.Root.transform, room.RoomName, RoomFloor(room), RoomCentre(room));

            return folder == null ? null : folder.gameObject;
        }

        /// <summary>
        ///     Destroys the props placed into one room, leaving the room itself untouched.
        /// </summary>
        /// <remarks>
        ///     Keyed on the ROOM FOLDER the shared hierarchy defines rather than on component types, so a
        ///     re-place can never delete a prop the user put there by hand outside this tool, and so it
        ///     removes exactly what a previous place put there.
        /// </remarks>
        public static void ClearPlaced(Session session, RoomScan.RoomCandidate room)
        {
            if (session?.Root == null || room == null)
                return;

            RoomObjectHierarchy.ClearRoomFolder(
                session.Root.transform, room.RoomName, RoomFloor(room), RoomCentre(room));
        }

        private static int RoomFloor(RoomScan.RoomCandidate room) =>
            room.Volume == null ? 0 : room.Volume.floorIndex;

        /// <summary>
        ///     The centre of a room's floor, in the building's local space — the frame its furniture folder
        ///     is placed at, so every prop's local position reads as room-centred.
        /// </summary>
        private static Vector3 RoomCentre(RoomScan.RoomCandidate room) =>
            room.Volume == null
                ? Vector3.zero
                : (room.Volume.boundsMin + room.Volume.boundsMax) * 0.5f;

        /// <summary>
        ///     The existing room folder for a room, or null when nothing has been placed into it.
        /// </summary>
        /// <remarks>
        ///     A LOOKUP, not <see cref="ReplaceContainer"/>. The save-what-is-in-the-scene path must never
        ///     create the folder it is about to read: doing so would delete the user's arrangement and then
        ///     report it as empty.
        /// </remarks>
        public static Transform FindRoomFolder(Session session, RoomScan.RoomCandidate room)
        {
            if (session?.Root == null || room == null)
                return null;

            var typeFolder = session.Root.transform
                .Find(RoomObjectHierarchy.RootName)?
                .Find(room.RoomName);

            return typeFolder?.Find(RoomObjectHierarchy.RoomFolderName(
                room.RoomName, RoomFloor(room), RoomCentre(room)));
        }

        // ── Plan-view visibility ──────────────────────────────────────────────────────────────────

        /// <summary>Name parts that mark a building group as cover over the rooms below it.</summary>
        private static readonly string[] s_CoverTokens = { "roof", "ceiling" };

        /// <summary>Every cover object hidden by <see cref="HideRoofAndCeiling"/>, so it can be undone.</summary>
        private static readonly List<GameObject> _hiddenCovers = new(8);

        /// <summary>
        ///     Hides the staged building's roof and ceiling, so a plan view shows the rooms rather than the
        ///     underside of a roof.
        /// </summary>
        /// <returns>How many cover groups were hidden.</returns>
        /// <remarks>
        ///     <para>
        ///     WHY THIS IS NEEDED AT ALL. "Frame In Scene" looks straight down, and a generated building
        ///     ships WITH its roof and ceilings — so a top-down view of a correctly framed room is a picture
        ///     of a roof. Measured: the first top-down capture came out as uniform roof surface, twice, once
        ///     even after the framing was widened to fit the whole room.
        ///     </para>
        ///     <para>
        ///     THIS SETS ACTIVE FLAGS ON SCENE OBJECTS; it deletes nothing. The staged instance is a scene
        ///     object in the Prop Studio, not the prefab asset, so <see cref="ShowRoofAndCeiling"/> can put
        ///     every flag back and the prefab on disk is never touched.
        ///     </para>
        ///     <para>
        ///     Matched on the OUTERMOST group whose name says roof or ceiling, then its whole subtree, so
        ///     one name rule covers a group of roof pieces rather than needing every child listed.
        ///     </para>
        /// </remarks>
        public static int HideRoofAndCeiling(Session session)
        {
            ShowRoofAndCeiling();
            if (session?.Root == null)
                return 0;

            var transforms = session.Root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < transforms.Length; i++)
            {
                var t = transforms[i];
                if (t == null || t.gameObject == session.Root || !IsCover(t.name) || !t.gameObject.activeSelf)
                    continue;

                // Only the outermost match: hiding a roof implies hiding the pieces inside it, and hiding
                // each child too would fill the undo list with redundant entries.
                if (t.parent != null && t.parent != session.Root.transform && IsCover(t.parent.name))
                    continue;

                t.gameObject.SetActive(false);
                _hiddenCovers.Add(t.gameObject);
            }

            Debug.Log($"[PropPlacement] Hid {_hiddenCovers.Count} roof/ceiling group(s) for the plan view.");
            return _hiddenCovers.Count;
        }

        /// <summary>Restores every object <see cref="HideRoofAndCeiling"/> hid.</summary>
        public static int ShowRoofAndCeiling()
        {
            var shown = 0;
            for (var i = 0; i < _hiddenCovers.Count; i++)
            {
                var go = _hiddenCovers[i];
                if (go == null || go.activeSelf)
                    continue;

                go.SetActive(true);
                shown++;
            }

            _hiddenCovers.Clear();
            return shown;
        }

        private static bool IsCover(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            var lower = name.ToLowerInvariant();
            for (var i = 0; i < s_CoverTokens.Length; i++)
                if (lower.Contains(s_CoverTokens[i]))
                    return true;

            return false;
        }

        /// <summary>
        ///     A role named in a palette, or the enum's default when blank — which reads as "no group", because
        ///     a seat group is only active when the two roles DIFFER. See <c>RoomPlacementRequest.SeatRole</c>.
        /// </summary>
        private static RoomPropRole ParseRole(string name) =>
            !string.IsNullOrEmpty(name) &&
            System.Enum.TryParse<RoomPropRole>(name.Trim(), true, out var role)
                ? role
                : default;

        /// <summary>
        ///     A child's room-local position: its parent's wall, seated from the child's OWN geometry.
        /// </summary>
        /// <remarks>
        ///     The arithmetic lives in <see cref="RoomPropPlacer.ChildRoomLocal"/> so that the placer keeps
        ///     ownership of how a prop is seated, and this only supplies what that needs — the parent's module
        ///     and the child's measured depth. Measuring the child here rather than storing extents in the
        ///     palette means a basin swapped for a deeper one is seated correctly with no data to re-measure;
        ///     it is one <c>GetComponentsInChildren</c> per child per placement.
        /// </remarks>
        private static Vector3 ChildRoomLocal(
            RoomPropPalette palette, in RoomPropPlacement parent, GameObject childPrefab, float height)
        {
            var module = FindModule(palette, parent.Prefab);
            if (!module.IsValid || !TryMeasureDepth(childPrefab, out var minDepth, out var maxDepth))
            {
                // Unmeasurable: keep the parent's pivot rather than placing the child at the origin.
                return new Vector3(parent.Pivot.x, height, parent.Pivot.z);
            }

            return RoomPropPlacer.ChildRoomLocal(parent, module, height, minDepth, maxDepth);
        }

        private static RoomPropModule FindModule(RoomPropPalette palette, string prefabName)
        {
            var modules = palette.BuildModules();
            for (var i = 0; i < modules.Count; i++)
                if (string.Equals(modules[i].Prefab, prefabName, System.StringComparison.Ordinal))
                    return modules[i];

            return default;
        }

        /// <summary>A prefab's own DEPTH extents, local Z — the axis a prop is seated on.</summary>
        private static bool TryMeasureDepth(GameObject prefab, out float minDepth, out float maxDepth)
        {
            minDepth = 0f;
            maxDepth = 0f;

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            var toLocal = prefab.transform.worldToLocalMatrix;
            var any = false;

            for (var i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                    continue;

                // The world bounds projected onto the prefab's local Z, which is exact for an axis-aligned
                // prefab and correct for a rotated one, where the box's own extents would overstate it.
                var bounds = r.bounds;
                var centre = toLocal.MultiplyPoint3x4(bounds.center);
                var half = Mathf.Abs(toLocal.m02) * bounds.extents.x +
                           Mathf.Abs(toLocal.m12) * bounds.extents.y +
                           Mathf.Abs(toLocal.m22) * bounds.extents.z;

                if (!any)
                {
                    minDepth = centre.z - half;
                    maxDepth = centre.z + half;
                    any = true;
                    continue;
                }

                minDepth = Mathf.Min(minDepth, centre.z - half);
                maxDepth = Mathf.Max(maxDepth, centre.z + half);
            }

            return any;
        }

        /// <summary>
        ///     Called with each instance the moment it is positioned, so a caller can re-seat it by its sockets.
        /// </summary>
        /// <remarks>
        ///     THE FITTED RUN NEEDS THIS because a socket chain is the only thing that makes a run continuous: each
        ///     piece's Left socket mates the previous piece's Right socket, which is exact to 0.0005 mm, whereas
        ///     placing pivots from summed widths accumulates the joint overlap into a visible gap. The hook is a
        ///     callback rather than a second instantiation path so the prefab resolution, the source-folder hint
        ///     and the child spawning stay in one place.
        /// </remarks>
        public delegate void PlacedHook(int index, in RoomPropPlacement placement, GameObject instance);

        private static int InstantiateAll(
            Transform container, Transform root, RoomScan.RoomCandidate room,
            RoomPropPalette palette, List<RoomPropPlacement> placements, PlacedHook afterPlace = null)
        {
            var made = 0;

            // Resolved once per place, not once per prop: the mapping from a prop's name to the folder the
            // palette listed it in is what lets a prop that exists in two sets resolve to the right one.
            var sourceFolders = BuildSourceFolderLookup(palette);

            for (var i = 0; i < placements.Count; i++)
            {
                var p = placements[i];
                sourceFolders.TryGetValue(p.Prefab, out var hint);
                var prefab = ResolveProp(palette, p.Prefab, p.Guid, hint);
                if (prefab == null)
                {
                    Debug.LogWarning($"[PropPlacement] Missing prop prefab '{p.Prefab}'.");
                    continue;
                }

                var world = room.ToWorld(root, p.Pivot);
                var rotation = root.rotation * Quaternion.Euler(0f, p.Yaw, 0f);

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, container);
                instance.transform.SetPositionAndRotation(world, rotation);
                instance.name = p.Prefab;
                made++;

                // The hook runs BEFORE the children are spawned, so a child placed off its parent follows the
                // parent's final socket-seated pose rather than the pose it was briefly in.
                afterPlace?.Invoke(i, in p, instance);

                made += InstantiateChildren(container, root, room, palette, p, rotation, instance.transform);
            }

            return made;
        }

        /// <summary>
        ///     Spawns the children a placed prop owns — a basin on a vanity — at their authored height.
        /// </summary>
        private static int InstantiateChildren(
            Transform container, Transform root, RoomScan.RoomCandidate room,
            RoomPropPalette palette, in RoomPropPlacement parent, Quaternion rotation,
            Transform parentInstance)
        {
            var rules = palette.ChildrenFor(parent.Prefab);

            // A ROLE RULE IS LOOKED UP TOO, so a cushion can be placed on any seat. Kept as a second list rather
            // than merged into ChildrenFor: that one answers "does this exact prefab take a child", which is a
            // different question from "does anything you sit on take one".
            rules.AddRange(palette.ChildrenForRole(parent.Role));
            var made = 0;

            for (var i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                var variants = ResolveChildVariants(palette, rule);
                if (variants.Count == 0)
                {
                    Debug.LogWarning($"[PropPlacement] Missing child prefab '{rule.prefabName}' " +
                                     $"for '{parent.Prefab}'.");
                    continue;
                }

                var childPrefab = variants[0];

                if (HasSocketPair(rule))
                {
                    made += InstantiateSocketChildren(container, parentInstance, parent, rule, variants);
                    continue;
                }

                // The child inherits the parent's XZ and yaw but takes its own authored height, which is
                // what makes a basin's floating origin correct rather than an approximation.
                var local = ChildRoomLocal(palette, parent, childPrefab, rule.height);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(childPrefab, container);
                instance.transform.SetPositionAndRotation(room.ToWorld(root, local), rotation);
                instance.name = rule.prefabName;
                made++;
            }

            return made;
        }

        /// <summary>True when a child rule connects by sockets rather than by an authored height.</summary>
        private static bool HasSocketPair(RoomPropPaletteChild rule) =>
            !string.IsNullOrEmpty(rule.parentSocket) && !string.IsNullOrEmpty(rule.childSocket);

        /// <summary>
        ///     Connects a child to EVERY socket on its parent whose name starts with the rule's socket name, and
        ///     mates each one onto it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ONE CHILD PER SOCKET IS THE WHOLE POINT OF THE NUMBERED ONES. A three-seat sofa carries
        ///     <c>SnapSocket_Seat_01</c> to <c>_03</c>, and a rule naming <c>SnapSocket_Seat</c> dresses all
        ///     three; a rule that took only the first would leave two seats bare and look like a bug in the
        ///     sofa rather than in the rule.
        ///     </para>
        ///     <para>
        ///     THE MATE GIVES THE CHILD ITS ROTATION AS WELL AS ITS POSITION, which is what an authored height
        ///     cannot do. A cushion's socket points OUT of its back and a seat's points OUT of the seat, so
        ///     mating them turns the cushion to face the room whichever way round its sofa was authored — and it
        ///     is the sofa that decides that, not this code.
        ///     </para>
        /// </remarks>
        private static int InstantiateSocketChildren(
            Transform container, Transform parentInstance, in RoomPropPlacement parent,
            RoomPropPaletteChild rule, List<GameObject> variants)
        {
            if (parentInstance == null)
                return 0;

            var sockets = new List<Transform>(4);
            PropSnapSockets.FindSocketsByPrefix(parentInstance, rule.parentSocket, sockets);

            if (sockets.Count == 0)
            {
                Debug.LogWarning($"[PropPlacement] '{parentInstance.name}' has no {rule.parentSocket} socket, " +
                                 $"so '{rule.prefabName}' has nothing to connect to.");
                return 0;
            }

            // ONE VARIANT FOR THE WHOLE LOUNGE. Cycling per socket — which is what this did — put a different
            // cushion on every seat of the same sofa, and a different one again on the next sofa of the same
            // run. See VariantFor.
            var made = 0;
            var pick = VariantFor(parent, parentInstance, variants.Count, rule.prefabName);

            for (var i = 0; i < sockets.Count; i++)
            {
                var childPrefab = variants[pick];
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(childPrefab, container);
                instance.name = childPrefab.name;

                if (!TryMateChild(instance.transform, rule.childSocket, sockets[i]))
                {
                    Object.DestroyImmediate(instance);
                    break;
                }

                made++;
            }

            return made;
        }

        /// <summary>Which variant dresses a prop's seats — ONE PER LOUNGE, not one per seat.</summary>
        /// <remarks>
        ///     A LOUNGE IS ONE PIECE OF FURNITURE however many props it is made of. Every seat in one lounge
        ///     therefore draws the same cushion, and two lounges draw independently — which is the difference
        ///     between a sofa set and a jumble sale. A prop in no lounge falls back to its own position, so a
        ///     loose chair still differs from the chair beside it.
        /// </remarks>
        private static int VariantFor(
            in RoomPropPlacement parent, Transform parentInstance, int count, string key)
        {
            if (count <= 1)
                return 0;

            if (parent.Group != 0)
                return (parent.Group & 0x7FFFFFFF) % count;

            return VariantOffset(parentInstance.position, count, key);
        }

        /// <summary>
        ///     Every prefab a child rule may draw from, by PREFIX, most specific first.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A RULE THAT NAMES ONE PREFAB DRESSES EVERY SEAT THE SAME, which is what shipped: the living-room
        ///     palette named <c>Cushion01 Variant</c> and every seat in every lounge came out with that one
        ///     cushion. A rule naming a STEM — <c>Cushion</c> — dresses all fifty.
        ///     </para>
        ///     <para>
        ///     IT READS THE PALETTE'S OWN ENTRIES rather than scanning the folder, so the variants are exactly
        ///     the prefabs this palette already measured and resolved, and a cushion that was moved or renamed
        ///     is reported as missing rather than silently skipped. DISABLED entries count here: the fifty
        ///     cushions are disabled so the placer never seats one ON ITS OWN, which says nothing about whether
        ///     one may be put on a sofa.
        ///     </para>
        /// </remarks>
        private static List<GameObject> ResolveChildVariants(RoomPropPalette palette, RoomPropPaletteChild rule)
        {
            var found = new List<GameObject>(4);
            if (palette == null || string.IsNullOrEmpty(rule.prefabName))
                return found;

            var entries = palette.entries;
            if (entries != null)
                for (var i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    if (entry == null || string.IsNullOrEmpty(entry.prefabName))
                        continue;

                    if (!entry.prefabName.StartsWith(rule.prefabName, System.StringComparison.Ordinal))
                        continue;

                    var prefab = ResolveProp(palette, entry.prefabName, entry.guid, entry.sourceFolder);
                    if (prefab != null)
                        found.Add(prefab);
                }

            // AN EXACT NAME IS ALWAYS A PREFIX OF ITSELF, so a rule that names one prefab still resolves to that
            // one — and one whose name is in no entry at all falls back to a plain lookup.
            if (found.Count == 0)
            {
                var single = ResolveProp(palette, rule.prefabName, null);
                if (single != null)
                    found.Add(single);
            }

            found.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return found;
        }

        /// <summary>Which variant a seat starts at, from the parent's position so it is stable and varied.</summary>
        private static int VariantOffset(Vector3 position, int count, string key)
        {
            if (count <= 1)
                return 0;

            unchecked
            {
                // Quantised to a centimetre so a float wobble cannot reshuffle the cushions between two runs of
                // the same placement, and salted with the rule's own name so a second rule on the same prop does
                // not start on the same variant as the first.
                var hash = Mathf.RoundToInt(position.x * 100f) * 73856093 ^
                           Mathf.RoundToInt(position.z * 100f) * 19349663 ^
                           (key?.Length ?? 0) * 83492791;

                return (hash & 0x7FFFFFFF) % count;
            }
        }

        /// <summary>Mates an instantiated child's socket onto a parent's, using the child's authored pose.</summary>
        private static bool TryMateChild(Transform child, string childSocketName, Transform parentSocket)
        {
            var socket = PropSnapSockets.FindSocket(child, childSocketName);
            if (socket == null)
            {
                Debug.LogWarning($"[PropPlacement] '{child.name}' has no {childSocketName} socket.");
                return false;
            }

            // Read BEFORE the move: both are properties of the child's AUTHORED pose, which the mate replaces.
            var offset = child.InverseTransformPoint(socket.position);
            var localRotation = Quaternion.Inverse(child.rotation) * socket.rotation;

            return PropSnapSockets.TryMate(offset, localRotation, parentSocket.position,
                parentSocket.rotation, out var position, out var rotation) &&
                   SetPose(child, position, rotation);
        }

        private static bool SetPose(Transform child, Vector3 position, Quaternion rotation)
        {
            child.SetPositionAndRotation(position, rotation);
            return true;
        }

        /// <summary>
        ///     Resolves a prop prefab by GUID first, then by name against the palette's folders.
        /// </summary>
        /// <param name="folderHint">
        ///     The folder the caller knows this prop came from — an entry's own source folder, or the
        ///     room's. Tried FIRST, so a prop that exists in two sets resolves to the one the palette
        ///     actually listed rather than whichever the scan happens to reach.
        /// </param>
        /// <remarks>
        ///     GUID first because a prop may be moved between folders without changing identity, and a
        ///     name lookup would then either fail or — worse — find a different prop of the same name.
        /// </remarks>
        public static GameObject ResolveProp(
            RoomPropPalette palette, string prefabName, string guid, string folderHint = null)
        {
            if (!string.IsNullOrEmpty(guid))
            {
                var byGuid = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (byGuid != null)
                    return byGuid;
            }

            if (string.IsNullOrEmpty(prefabName))
                return null;

            if (!string.IsNullOrEmpty(folderHint))
            {
                var hinted = FindByNameIn(folderHint, prefabName);
                if (hinted != null)
                    return hinted;
            }

            // Then every folder the palette draws from: the extras' own folders, and the room's set.
            var folders = palette?.BuildSearchFolders();
            if (folders != null)
                for (var i = 0; i < folders.Count; i++)
                {
                    var found = FindByNameIn(folders[i], prefabName);
                    if (found != null)
                        return found;
                }

            return null;
        }

        /// <summary>
        ///     Maps each prop name the palette lists to the folder that palette draws it from.
        /// </summary>
        /// <remarks>
        ///     A prop name can exist in more than one set — a generic chair under a shared folder and a
        ///     chair of the same name under a room's — so resolving purely by name is ambiguous. The palette
        ///     already knows which folder each of ITS entries came from; this is that answer, keyed by name
        ///     for the instantiation loop.
        /// </remarks>
        private static Dictionary<string, string> BuildSourceFolderLookup(RoomPropPalette palette)
        {
            var lookup = new Dictionary<string, string>(System.StringComparer.Ordinal);
            if (palette == null)
                return lookup;

            var sourced = palette.BuildSourcedModules();
            for (var i = 0; i < sourced.Count; i++)
            {
                var (module, folder) = sourced[i];
                if (string.IsNullOrEmpty(module.Prefab) || string.IsNullOrEmpty(folder))
                    continue;

                lookup[module.Prefab] = folder;
            }

            return lookup;
        }

        /// <summary>Finds a prefab by exact file name under one folder, recursively.</summary>
        private static GameObject FindByNameIn(string folder, string prefabName)        {
            if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
                return null;

            // The trailing space separates the name from the type filter; without it a name containing a
            // space searches as several loose terms and can match the wrong asset.
            var guids = AssetDatabase.FindAssets($"{prefabName} t:Prefab", new[] { folder });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.Equals(System.IO.Path.GetFileNameWithoutExtension(path), prefabName,
                        System.StringComparison.Ordinal))
                    continue;

                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset != null)
                    return asset;
            }

            return null;
        }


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
