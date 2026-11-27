// Builds room-local requests and places the selected palette.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Data;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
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

            var reason = "no furniture layout with clear access";
            var planned = RoomPropPlacer.IsAccessPlannedResidentialRoom(room.RoomName) && !isFireStation
                ? RoomPropPlacer.TryPlanResidentialFurniture(request, palette, modules, placements, room.RoomName)
                : RoomPropPlacer.TryPack(request, modules, requiredRoles, optionalRoles, placements, out reason);
            if (!planned)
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
                FloorParts = room.FloorParts,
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

    }
}
#endif
