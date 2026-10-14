#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Dresses a generated building's rooms with the PALETTE-DRIVEN placer — the same
    ///     <see cref="RoomPropPlacer" /> the placement panel runs by hand.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     IT REPLACES THE SCATTER, IT DOES NOT JOIN IT. A room whose type has a palette is dressed here and
    ///     then marked in <c>dressedRooms</c>, which is the set <c>PlaceInteriorProps</c> already uses to stop
    ///     two systems dressing one room. Adding the palette rather than replacing would give a living room a
    ///     hand-placed lounge AND a scatter pass over the top of it.
    ///     </para>
    ///     <para>
    ///     THE PALETTE SAYS WHICH ROOM TYPE IT DRESSES, through <see cref="RoomPropPalette.roomTypeName" />.
    ///     There is no registry and none is needed: adding a palette asset for a type switches that type on,
    ///     and a type with no palette falls through to the scatter path exactly as before.
    ///     </para>
    ///     <para>
    ///     THE COORDINATE FRAME IS THE ONE THING THAT HAS TO BE RIGHT, and both systems have scar tissue about
    ///     it — a bathroom at x 7.50 once had its tub placed at x 17.35 because a building-local rect was used
    ///     where a room-local one was wanted, and a doorway converted twice landed 12 m outside its room.
    ///     <see cref="RoomPropPlacer" /> works in ROOM-LOCAL space with the origin at the room's own corner.
    ///     The rect and the openings are converted together, because they have to be in the same frame as each
    ///     other, and converted back on the way out.
    ///     </para>
    /// </remarks>
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>How many seeds a room may draw from, shared with the packer so one building seed holds.</summary>
        private const int PaletteSeedRange = 1 << 16;

        /// <summary>Palettes by room type name, rebuilt once per generation.</summary>
        /// <remarks>
        ///     CASE-INSENSITIVE, because a volume's <c>roomName</c> and a palette's <c>roomTypeName</c> reach
        ///     this from different places and the packer's own lookup already compares them ignoring case.
        /// </remarks>
        private static readonly Dictionary<string, RoomPropPalette> _paletteByRoomType =
            new(System.StringComparer.OrdinalIgnoreCase);

        /// <summary>Prefabs by name for the palettes in play, so a bulk generation loads each one once.</summary>
        private static readonly Dictionary<string, GameObject> _palettePrefabs = new();

        /// <summary>
        ///     Dresses every room whose type has a palette, and marks those rooms as taken.
        /// </summary>
        /// <returns>How many props were instantiated.</returns>
        private static int PlacePaletteRooms(
            GenerationContext context, Transform root, HashSet<string> dressedRooms)
        {
            var volumes = context.RoomVolumes;
            if (volumes == null || volumes.Count == 0)
                return 0;

            LoadPalettes();
            if (_paletteByRoomType.Count == 0)
                return 0;

            var made = 0;
            for (var i = 0; i < volumes.Count; i++)
            {
                var volume = volumes[i];
                if (volume == null || string.IsNullOrEmpty(volume.roomName))
                    continue;

                var key = RoomKey(volume.roomName, volume.floorIndex, RoomCentreOf(volume));
                if (dressedRooms.Contains(key))
                    continue;

                if (!_paletteByRoomType.TryGetValue(volume.roomName, out var palette))
                    continue;

                // A FITTED-RUN PALETTE IS NOT THIS PASS'S TO DRESS. RoomPropPlacementTool.Place branches to
                // PlaceFittedRun BEFORE it reaches the placer, because a kitchen is ONE OBJECT — a chained,
                // socket-to-socket run — where the scatter path hands each required role its own wall. This
                // pass calls the placer directly, so a fittedRun palette dressed as loose props is exactly
                // what it produced: a kitchen of six separate items. Skipped rather than dressed wrongly, and
                // skipped BEFORE the room is marked, so the generator's own kitchen route still gets it.
                if (palette.fittedRun)
                    continue;

                if (!RoomLayoutFitter.TryResolveRoomRect(volume, out var interior, out var floorY))
                    continue;

                floorY = RoomFloorProbe.ResolveFloorY(root, interior, floorY, out _);

                var placements = TryPackOneRoom(context, volume, interior, floorY, palette);
                if (placements == null)
                    continue;

                var target = new PackTarget(volume.floorIndex, floorY, RoomCentreOf(volume), placements);
                made += InstantiatePaletteRoom(context, root, target, interior, volume.roomName);

                // MARKED DRESSED EVEN WHEN NOTHING STOOD UP, so the scatter does not then fill a room the
                // palette was asked to furnish and could not — the two systems would otherwise disagree about
                // which one owns the room, which is the defect dressedRooms exists to prevent.
                dressedRooms.Add(key);
            }

            if (made > 0)
                Debug.Log($"[RoomProps] Palette placer dressed {made} prop(s) across the building.");

            return made;
        }

        /// <summary>
        ///     Packs one room from its palette, in ROOM-LOCAL space. Null means the room was left bare.
        /// </summary>
        private static List<RoomPropPlacement> TryPackOneRoom(
            GenerationContext context, RoomVolume volume, in Rect interior, float floorY,
            RoomPropPalette palette)
        {
            var modules = palette.BuildModules();
            if (modules.Count == 0)
                return null;

            // THE RECT AND THE OPENINGS ARE CONVERTED TOGETHER. They arrive in one shared frame — OpeningsNear
            // compares them against the rect — so subtracting the rect's own corner is what puts both into the
            // room-local frame the placer works in, and done to only one of them the doorways land outside.
            var doorways = new List<RoomDoorway>(8);
            foreach (var d in OpeningsNear(CollectInteriorDoorwaysFor(context, volume.floorIndex), interior))
                doorways.Add(new RoomDoorway(new Vector2(d.x - interior.xMin, d.z - interior.yMin)));

            var windows = new List<RoomWindow>(8);
            foreach (var w in OpeningsNear(CollectWindowsFor(context, volume.floorIndex), interior))
                windows.Add(new RoomWindow(new Vector2(w.x - interior.xMin, w.z - interior.yMin)));

            // ARCHES ARE OPENINGS TOO, and until they were here the placer had no idea they existed: its whole
            // world model is the room rectangle, its doorways and its windows. An open-plan divider is neither,
            // so a kitchen run or a bookcase was free to be seated straight across one — measured, seen in the
            // scene. They are handed over as doorways because that is the mechanism that RESERVES A WALL, and
            // an arch wants exactly what a doorway wants: the wall it sits in kept clear.
            foreach (var a in CollectArchOpenings(context, volume.floorIndex, interior))
                doorways.Add(new RoomDoorway(new Vector2(a.x - interior.xMin, a.z - interior.yMin)));

            var seed = context.Random.RangeExclusive(0, PaletteSeedRange);
            var request = BuildPaletteRequest(palette, volume, interior, floorY, doorways, windows, seed);

            var placements = new List<RoomPropPlacement>(16);
            if (RoomPropPlacer.TryPack(request, modules, palette.RequiredRoles, palette.OptionalRoles,
                    placements, out var reason))
                return placements.Count > 0 ? placements : null;

            Debug.LogWarning($"[RoomProps] Room '{volume.roomName}' L{volume.floorIndex} " +
                             $"({interior.width:F1}x{interior.height:F1} m) left EMPTY: {reason}.");
            return null;
        }

        /// <summary>
        ///     The placer's request for one generated room, in the room-local frame the placer works in.
        /// </summary>
        /// <remarks>
        ///     IT MIRRORS <c>RoomPropPlacementTool.BuildRequest</c> FIELD FOR FIELD. That one takes a
        ///     <c>RoomScan.RoomCandidate</c> from a staged room prefab, which a generated building does not
        ///     have; everything else about the request is the palette's own settings and must not drift from
        ///     the panel's, or the same room would dress differently generated than by hand.
        /// </remarks>
        private static RoomPlacementRequest BuildPaletteRequest(
            RoomPropPalette palette, RoomVolume volume, in Rect interior, float floorY,
            List<RoomDoorway> doorways, List<RoomWindow> windows, int seed)
        {
            var request = new RoomPlacementRequest
            {
                Interior = new Rect(0f, 0f, interior.width, interior.height),
                FloorY = floorY,
                DoorBand = palette.doorBand,
                WindowBand = palette.windowBand,
                ModuleGap = palette.moduleGap,
                EndInset = palette.endInset,
                FreestandingGap = palette.freestandingGap,
                WallBackGap = palette.wallBackGap,
                MaxAccessories = palette.maxAccessories,
                Label = volume.roomName,
                Seed = seed,
                RandomiseLayout = palette.randomiseLayout,

                // A GROUP ROLE, if the palette asks for one — chairs around a table. Parsed here rather than
                // stored as an enum on the palette so the asset keeps reading as text like requiredRoles does.
                SeatRole = ParseRole(palette.seatRole),
                SeatAnchorRole = ParseRole(palette.seatAnchorRole),

                // THE FOCAL WALL. A role named here goes in the middle of its run rather than at the end of it,
                // because the seating is aimed at it and a corner leaves the seating nowhere to stand.
                CentredRoles = palette.centredRoles,
                CornerClearance = palette.cornerClearance,

                PropBudget = palette.propBudget,
                BedsidePrefix = palette.bedsidePrefix,
                BedsideAnchorPrefix = palette.bedsideAnchorPrefix,
            };

            request.Doorways.AddRange(doorways);
            request.Windows.AddRange(windows);

            // A PALETTE CAN DEMAND THE DOORWAY WALL BE KEPT CLEAR, and then no session toggle can turn it off.
            request.BlockedWalls = palette.avoidDoorWalls
                ? RoomPropPlacer.BuildDoorWallMask(request.Interior, request.Doorways, palette.doorBand)
                : 0;

            var fill = palette.FillRoles;
            for (var i = 0; i < fill.Count; i++)
                request.FillRoles.Add(fill[i]);

            var preferred = palette.BuildPreferredGroups();
            for (var i = 0; i < preferred.Count; i++)
                request.PreferredGroups.Add(preferred[i]);

            var attachments = palette.BuildAttachments();
            for (var i = 0; i < attachments.Count; i++)
                request.Attachments.Add(attachments[i]);

            return request;
        }

        /// <summary>An empty role token means "no group", which the request expresses as role == role.</summary>
        private static RoomPropRole ParseRole(string token) =>
            !string.IsNullOrWhiteSpace(token) &&
            System.Enum.TryParse<RoomPropRole>(token.Trim(), true, out var role)
                ? role
                : default;

        /// <summary>
        ///     Every arch tile on a floor that lies in this room, in the same frame as the room's openings.
        /// </summary>
        /// <remarks>
        ///     ONE POINT PER TILE, not one per span. An arch is an opening metres wide — a three-tile divider is
        ///     4.5 m — and the band the placer reserves around a single point would leave all but the middle of
        ///     it unprotected. The step is the same expression <c>CoveredCellEdges</c> uses to walk a span, so
        ///     the tiles counted here are the tiles the arch kit actually built.
        /// </remarks>
        private static List<Vector3> CollectArchOpenings(
            GenerationContext context, int floorIndex, in Rect interior)
        {
            var found = new List<Vector3>(8);

            var plans = context.Plan?.FloorRoomPlans;
            if (plans == null || floorIndex < 0 || floorIndex >= plans.Count)
                return found;

            var spans = plans[floorIndex].ArchSpans;
            if (spans == null || spans.Count == 0)
                return found;

            var origin = GetFloorOriginOffset(context, floorIndex);
            var tiles = new List<Vector3>(16);

            foreach (var span in spans)
            {
                var along = AxisOf(span.Rotation) == WallRunAxis.AlongZ
                    ? new Vector3(0f, 0f, 1f)
                    : new Vector3(1f, 0f, 0f);

                // POINTS EVERY 0.25 m, NOT ONE PER TILE. The band the placer reserves either side of a point
                // is about 0.7 m and tiles are 1.5 m apart, so one point per tile left gaps between them and a
                // run could thread through the middle of the opening. The row has to be denser than the band.
                // IT IS CENTRED ON THE SPAN'S MIDDLE: Position is the FIRST tile's centre, not the span's.
                var centre = span.Position + along * CellSize * ((span.Tiles - 1) * 0.5f);
                var width = span.Tiles * CellSize;
                var steps = Mathf.Max(1, Mathf.CeilToInt(width / 0.25f));

                for (var i = 0; i <= steps; i++)
                {
                    var offset = Mathf.Lerp(-width * 0.5f, width * 0.5f, (float)i / steps);
                    tiles.Add(centre + along * offset + origin);
                }
            }

            found.AddRange(OpeningsNear(tiles, interior));
            return found;
        }

        /// <summary>Instantiates one room's packed props under its own room folder.</summary>
        private static int InstantiatePaletteRoom(
            GenerationContext context, Transform root, in PackTarget room, in Rect interior, string typeName)
        {
            var container = RoomObjectHierarchy.EnsureRoomFolder(
                root, typeName, room.FloorIndex, room.RoomCentre);

            if (container == null)
                return 0;

            var origin = GetFloorOriginOffset(context, room.FloorIndex);
            var made = 0;

            foreach (var p in room.Placements)
            {
                var prefab = ResolvePalettePrefab(p.Prefab);
                if (prefab == null)
                    continue;

                // ROOM-LOCAL BACK TO THE ROOM'S OWN FRAME, then the floor origin, exactly as
                // InstantiatePackedRoom does it — that "+ origin" is what a multi-storey building needs.
                var local = new Vector3(
                    interior.xMin + p.Pivot.x, room.FloorY + p.Pivot.y, interior.yMin + p.Pivot.z) + origin;

                var instance = UnityEngine.Object.Instantiate(
                    prefab, root.TransformPoint(local), root.rotation * Quaternion.Euler(0f, p.Yaw, 0f),
                    container);

                instance.name = p.Prefab;
                made++;
            }

            return made;
        }

        /// <summary>Loads every palette once and indexes it by the room type it names.</summary>
        private static void LoadPalettes()
        {
            _paletteByRoomType.Clear();
            _palettePrefabs.Clear();

            foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
            {
                var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
                    AssetDatabase.GUIDToAssetPath(guid));

                if (palette == null || string.IsNullOrEmpty(palette.roomTypeName))
                    continue;

                // FIRST WINS, deterministically: two palettes claiming one room type is an authoring mistake,
                // and resolving it by asset order rather than by chance keeps a generation reproducible.
                if (!_paletteByRoomType.ContainsKey(palette.roomTypeName))
                    _paletteByRoomType.Add(palette.roomTypeName, palette);
            }
        }

        /// <summary>The prefab a placement names, loaded once per generation.</summary>
        private static GameObject ResolvePalettePrefab(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
                return null;

            if (_palettePrefabs.TryGetValue(prefabName, out var cached))
                return cached;

            GameObject found = null;
            foreach (var guid in AssetDatabase.FindAssets($"{prefabName} t:Prefab"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (System.IO.Path.GetFileNameWithoutExtension(path) != prefabName)
                    continue;

                found = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                break;
            }

            if (found == null)
                Debug.LogWarning($"[RoomProps] Missing prop prefab '{prefabName}'.");

            _palettePrefabs[prefabName] = found;
            return found;
        }
    }
}
#endif
