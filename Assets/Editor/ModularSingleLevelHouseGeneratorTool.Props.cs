#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private const string PropsContainerName = "InteriorProps";

        /// <summary>
        ///     Room types the authored-layout path is offered, in order.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THIS LIST IS THE LOOP, NOT A GUEST LIST. A type named here is only actually dressed when the
        ///     layout tree holds a prefab whose folder names it (see
        ///     <c>HasAuthoredLayouts</c>), so adding a room type to the tree is still enough to switch it on
        ///     — but a type has to be reachable from here for the attempt to be made at all.
        ///     </para>
        ///     <para>
        ///     Bathroom is first because it has the longest-standing authored set and a fixture PACKER
        ///     behind it; Kitchen follows with authored layouts only.
        ///     </para>
        /// </remarks>
        private static readonly RoomType[] LayoutRoomTypes =
        {
            RoomType.Bathroom,
            RoomType.Kitchen,
        };

        /// <summary>
        ///     Global scale normalizer applied to all instantiated props.
        ///     Set to 1.0 when prefabs are already at correct world scale.
        ///     Use per-prop scaleOverride on <see cref="PropPlacement"/> for
        ///     fine-tuning individual props.
        /// </summary>
        private const float GlobalPropScaleNormalizer = 1f;

        /// <summary>
        ///     Places interior props into every room of the generated building, driven by
        ///     the <see cref="InteriorPropConfig"/> assigned on <see cref="RoomSettings"/>.
        ///     Called after perimeter walls and room content are placed but before the
        ///     prefab is saved.
        /// </summary>
        private static void PlaceInteriorProps(GenerationContext context, Transform root)
        {
            PlaceInteriorPropsCore(context, root);

            // Generated paths never call RoomPropPlacementTool.Place, so this whole-house pass is what gives
            // their props house indices — once, after all four furnish paths and on every early return.
            HousePropTagStamper.StampWholeHouse(root.gameObject);

            // The stamp JOB adds ContainerBehaviour after stamping; generation must do the same or a fresh
            // house needs a save pass before containers exist. Idempotent, so the job's dry run reports 0.
            HousePrefabStampJob.StampContainers(root.gameObject);
            PlacePropBlockers(context, root.gameObject);
        }

        private static void PlaceInteriorPropsCore(GenerationContext context, Transform root)
        {
            // Hand-authored room layouts run FIRST and take precedence over scatter, and EVERY type the
            // layout tree covers gets a turn. A kitchen layout and a bathroom layout are not alternatives
            // to each other, so this cannot return after the first type that succeeds — that early return
            // is exactly why a building could ship a stamped bathroom and a completely bare kitchen.
            //
            // The rooms that DID take a layout are collected here and skipped by the scatter walk below,
            // which is what keeps the two systems from dressing one room twice.
            var dressedRooms = new HashSet<string>();

            PlaceLargeFixtureProps(context, root, dressedRooms); // large-program dispatch

            for (var i = 0; i < LayoutRoomTypes.Length; i++)
                PlaceRoomLayouts(context, root, LayoutRoomTypes[i], dressedRooms);

            // THE PALETTE PLACER REPLACES THE SCATTER for every room type it has a palette for. It runs after
            // the authored layouts, which are art-directed and win, and it marks each room it takes in
            // `dressedRooms` — the same set the scatter walk below checks, which is what stops one room being
            // dressed by two systems. A room type with no palette is untouched and scatters as it always did.
            PlaceRetailFixtures(context, root, dressedRooms);
            PlacePaletteRooms(context, root, dressedRooms);

            var config = context.Settings?.RoomSettings?.PropConfig;
            if (config == null)
            {
                Debug.LogWarning(
                    "[ModularSingleLevelHouseGeneratorTool] No InteriorPropConfig assigned to RoomSettings.PropConfig. " +
                    "Props won't be placed. Assign an InteriorPropConfig asset in RoomSettings.");
                return;
            }

            if (context.Plan.FloorRoomPlans.Count == 0)
                return;

            var totalProps = 0;
            foreach (var entry in config.roomEntries)
                totalProps += entry.props?.Length ?? 0;

            Debug.Log(
                $"[ModularSingleLevelHouseGeneratorTool] InteriorPropConfig: " +
                $"{config.roomEntries.Length} room entries, " +
                $"{totalProps} standalone props, " +
                $"fallback={config.fallbackProps.Length} props.");

            var propsRoot = new GameObject(PropsContainerName);
            propsRoot.transform.SetParent(root, false);

            for (var levelIdx = 0; levelIdx < context.Plan.FloorRoomPlans.Count; levelIdx++)
            {
                var floorPlan = context.Plan.FloorRoomPlans[levelIdx];
                if (floorPlan.Rooms == null || floorPlan.Rooms.Count == 0)
                    continue;

                var originOffset = GetFloorOriginOffset(context, levelIdx);
                var doorPositions = CollectDoorPositions(context, levelIdx, originOffset);

                // A ROOM'S INDEX IS ITS KEY INTO THE GRID, and both furnishing paths need it: the scatter to
                // ask whether this room was dressed, and the palette pass to answer. Rooms[ri] is what
                // BuildRoomAtGrid wrote, so the index and the grid agree by construction.
                for (var ri = 0; ri < floorPlan.Rooms.Count; ri++)
                    PlacePropsInRoom(context, config, propsRoot, floorPlan, floorPlan.Rooms[ri], ri, levelIdx,
                        originOffset, doorPositions, dressedRooms);
            }

            // Remove the container if nothing was placed.
            if (propsRoot.transform.childCount == 0)
            {
                Debug.LogWarning(
                    "[ModularSingleLevelHouseGeneratorTool] No props placed — " +
                    "check that arrangements have prefabs assigned and rooms are large enough.");
                Object.DestroyImmediate(propsRoot);
            }
            else
            {
                Debug.Log(
                    $"[ModularSingleLevelHouseGeneratorTool] Placed {propsRoot.transform.childCount} interior prop(s).");
            }
        }

        /// <summary>
        ///     Places props into a single room:
        ///     1. Guaranteed standalone props.
        ///     2. Weighted random fill from remaining spawn attempts.
        /// </summary>
        /// <summary>Places the authored retail fixtures and marks their rooms as dressed.</summary>
        private static int PlaceRetailFixtures(GenerationContext context, Transform root,
            HashSet<string> dressedRooms)
        {
            var kind = RetailFixtures.RetailKindFor(context.ActiveTemplate);
            if (kind == null || context.Plan == null)
                return 0;

            var placed = 0;
            foreach (var floor in context.Plan.FloorRoomPlans)
            {
                var rooms = new List<RetailRoomRect>(floor.Rooms.Count);
                foreach (var room in floor.Rooms)
                    rooms.Add(ToRetailRoom(room));

                var plan = RetailFixtures.BuildPlan(kind, rooms);
                if (plan.Placements.Count == 0)
                    continue;

                var origin = GetFloorOriginOffset(context, floor.Level);
                var floorY = LevelFloorSurfaceY(floor.Level);
                var container = new GameObject("RetailFixtures_L" + floor.Level);
                container.transform.SetParent(root, false);

                var dressedRoomsHere = new HashSet<int>();
                foreach (var placement in plan.Placements)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(placement.Prefab.Path);
                    if (prefab == null)
                    {
                        Debug.LogWarning("[RetailFixtures] prefab not found: " + placement.Prefab.Path);
                        continue;
                    }

                    var go = Object.Instantiate(prefab,
                        new Vector3(placement.X + origin.x, floorY + origin.y, placement.Z + origin.z),
                        Quaternion.Euler(0f, placement.Yaw, 0f), container.transform);
                    go.name = placement.Prefab.Name + "_" + placement.Prefab.Role;
                    placed++;
                    var roomIndex = RetailFixtures.RoomIndexForPlacement(rooms, placement);
                    if (roomIndex >= 0)
                        dressedRoomsHere.Add(roomIndex);
                }

                foreach (var roomIndex in dressedRoomsHere)
                    MarkRetailRoomDressed(dressedRooms, floor, roomIndex, origin);
            }

            if (placed > 0)
                Debug.Log($"[RetailFixtures] placed {placed} retail fixture(s).");
            return placed;
        }

        private static RetailRoomRect ToRetailRoom(RoomRegion room) =>
            new(room.RoomType, room.Ix0, room.Iz0, room.Ix1, room.Iz1);

        private static void MarkRetailRoomDressed(HashSet<string> dressedRooms, FloorRoomPlan floor,
            int roomIndex, Vector3 origin)
        {
            if (dressedRooms == null)
                return;
            var room = floor.Rooms[roomIndex];
            var typeName = Zombera.Data.RoomFloorSkinConfig.RoomTypeNameFromIndex((int)room.RoomType);
            if (string.IsNullOrEmpty(typeName))
                return;
            var centre = RoomCentreOfCells(floor.RoomAt, floor.FloorPlanWidth, floor.FloorPlanDepth,
                roomIndex) + origin;
            dressedRooms.Add(RoomKey(typeName, floor.Level, centre));
        }

        private static void PlacePropsInRoom(
            GenerationContext context,
            InteriorPropConfig config,
            GameObject propsRoot,
            FloorRoomPlan floorPlan,
            RoomRegion room,
            int roomIndex,
            int levelIdx,
            Vector3 originOffset,
            RoomDoorPositions doorPositions,
            HashSet<string> dressedRooms)
        {
            // A room that took an authored layout is FINISHED. Scattering into it as well is how a kitchen
            // ends up with loose props inside its cabinets, so the skip is the correctness mechanism rather
            // than an optimisation.
            if (IsAlreadyDressed(dressedRooms, room, roomIndex, floorPlan.RoomAt,
                    floorPlan.FloorPlanWidth, floorPlan.FloorPlanDepth, levelIdx, originOffset))
            {
                Debug.Log($"[Props] Room '{room.Name}' ({room.RoomType}) skipped: the palette pass dressed it.");
                return;
            }

            // A lift shaft is circulation only; neither the palette nor the global prop fallback may furnish it.
            if (room.RoomType == RoomType.LiftShaft)
                return;
            if (UsesWarehouseProgram(context.ActiveTemplate) &&
                WarehouseRoomLeftEmpty(room.Name)) // warehouse dispatch
                return;

            if (!TryResolveRoomEntry(config, room.RoomType,
                    out var props, out var fillAttempts))
            {
                Debug.LogWarning(
                    $"[Props] Room '{room.Name}' ({room.RoomType}): no props " +
                    $"in config entry and fallback is empty. Skipping.");
                return;
            }

            if (!TryBuildSpatialContext(floorPlan, room, originOffset, doorPositions,
                    config.doorClearanceRadius, config.interiorDoorClearanceRadius, out var spatial))
            {
                Debug.LogWarning(
                    $"[Props] Room '{room.Name}' ({room.RoomType}): bounds too small, skipping.");
                return;
            }

            Debug.Log(
                $"[Props] Room '{room.Name}' ({room.RoomType}): " +
                $"{props.Length} props, {fillAttempts} fill attempts, " +
                $"bounds=({spatial.Bounds.MinX:F1},{spatial.Bounds.MinZ:F1})-({spatial.Bounds.MaxX:F1},{spatial.Bounds.MaxZ:F1}), " +
                $"doors={doorPositions.Exterior.Count} exterior, {doorPositions.Interior.Count} interior.");

            var propCounts = new Dictionary<PropPlacement, int>();
            var footprints = new List<PropArrangementLayout.PlacedFootprint>();

            PlaceGuaranteedProps(context, propsRoot, props, spatial, propCounts, footprints);

            var fillPlaced = 0;
            for (var attempt = 0; attempt < fillAttempts; attempt++)
            {
                if (TrySpawnOneWeightedProp(context, propsRoot, props, spatial,
                        propCounts, footprints))
                    fillPlaced++;
            }

            if (fillPlaced > 0)
                Debug.Log(
                    $"[Props] Room '{room.Name}': weighted fill placed {fillPlaced} prop(s).");
        }

        /// <summary>
        ///     Resolves the room entry from config, falling back to global fallback
        ///     if the room type has no explicit entry.
        /// </summary>
        private static bool TryResolveRoomEntry(
            InteriorPropConfig config,
            RoomType roomType,
            out PropPlacement[] props,
            out int fillAttempts)
        {
            var entry = config.GetEntryForRoom(roomType);
            props = entry?.props ?? System.Array.Empty<PropPlacement>();
            fillAttempts = entry?.spawnAttempts ?? 0;

            // Fallback: use config-level fallback if entry has nothing.
            if (props.Length == 0)
            {
                props = config.fallbackProps ?? System.Array.Empty<PropPlacement>();
                fillAttempts = config.fallbackSpawnAttempts;
            }

            return props.Length > 0;
        }

        /// <summary>
        ///     Builds the spatial context (bounds, touches, lot limits, door clearance)
        ///     for a single room. Returns false if the room bounds are invalid.
        /// </summary>
        private static bool TryBuildSpatialContext(
            FloorRoomPlan floorPlan,
            RoomRegion room,
            Vector3 originOffset,
            RoomDoorPositions doorPositions,
            float doorClearanceRadius,
            float interiorDoorClearanceRadius,
            out PropSpatialCtx spatial)
        {
            spatial = default;

            if (!TryComputeRoomBounds(room, originOffset, out var bounds))
                return false;

            var planW = floorPlan.FloorPlanWidth;
            var planD = floorPlan.FloorPlanDepth;

            var touches = new RoomTouches(
                room.Ix0 == 0, room.Ix1 == planW,
                room.Iz0 == 0, room.Iz1 == planD);

            spatial = new PropSpatialCtx
            {
                FloorY = floorPlan.FloorY,
                Bounds = bounds,
                Touches = touches,
                LotMinX = originOffset.x - CellSize * 0.5f,
                LotMaxX = planW * CellSize - CellSize * 0.5f + originOffset.x,
                LotMinZ = originOffset.z - CellSize * 0.5f,
                LotMaxZ = planD * CellSize - CellSize * 0.5f + originOffset.z,
                DoorPositions = doorPositions.Exterior,
                DoorClearanceSq = doorClearanceRadius * doorClearanceRadius,
                InteriorDoorPositions = doorPositions.Interior,
                InteriorDoorClearanceSq = interiorDoorClearanceRadius * interiorDoorClearanceRadius,
            };

            return true;
        }

        // ── Phase 2 & 3: Standalone props ──────────────────────────────────

        /// <summary>
        ///     The centre of a room's ACTUAL CELLS, in the same terms <c>PlaceRoomVolume</c> writes volumes in.
        /// </summary>
        /// <remarks>
        ///     Taken from the cell-ownership grid, not from a <c>RoomRegion</c> rectangle. The two disagree:
        ///     a region keeps the rectangle the planner INTENDED, and <c>BuildRoomAtGrid</c> gives each
        ///     contested cell to the first room claiming it, so a room that lost one holds a rectangle
        ///     describing cells it does not own. MEASURED on one bathroom: region x[4..5] z[1..2] against a
        ///     volume covering x[4..4] z[0..1].
        /// </remarks>
        private static Vector3 RoomCentreOfCells(int[,] roomAt, int gridW, int gridD, int roomIndex)
        {
            if (roomAt == null || roomAt.GetLength(0) != gridW || roomAt.GetLength(1) != gridD)
                return Vector3.zero;

            var ix0 = int.MaxValue;
            var ix1 = int.MinValue;
            var iz0 = int.MaxValue;
            var iz1 = int.MinValue;

            for (var ix = 0; ix < gridW; ix++)
                for (var iz = 0; iz < gridD; iz++)
                {
                    if (roomAt[ix, iz] != roomIndex)
                        continue;

                    if (ix < ix0) ix0 = ix;
                    if (ix > ix1) ix1 = ix;
                    if (iz < iz0) iz0 = iz;
                    if (iz > iz1) iz1 = iz;
                }

            if (ix0 > ix1 || iz0 > iz1)
                return Vector3.zero;

            // The half-cell term keeps its sign on BOTH ends, which is what makes a run of N cells span
            // exactly N cells — the same expression PlaceRoomVolume uses.
            return new Vector3(
                (ix0 + ix1 + 1) * 0.5f * CellSize - CellSize * 0.5f,
                0f,
                (iz0 + iz1 + 1) * 0.5f * CellSize - CellSize * 0.5f);
        }

        /// <summary>
        ///     The room that owns the cell a building-local point falls in, or -1 when none does.
        /// </summary>
        /// <remarks>
        ///     This is how the palette pass finds the room index behind a <c>RoomVolume</c>: a volume's centre
        ///     is inside a cell that room owns, so the grid answers with the room that the volume is a
        ///     rectangle OF. Both furnishing paths then key on the same cell-derived centre.
        /// </remarks>
        private static int RoomIndexAtCell(int[,] roomAt, int gridW, int gridD, Vector3 buildingLocal)
        {
            if (roomAt == null || roomAt.GetLength(0) != gridW || roomAt.GetLength(1) != gridD)
                return -1;

            var ix = CellIndexFromPieceCoordinate(buildingLocal.x);
            var iz = CellIndexFromPieceCoordinate(buildingLocal.z);

            if (ix < 0 || ix >= gridW || iz < 0 || iz >= gridD)
                return -1;

            return roomAt[ix, iz];
        }

        /// <summary>
        ///     True when an authored layout already furnished this room, so the scatter path must leave it
        ///     alone.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE TWO PATHS NAME A ROOM DIFFERENTLY AND STILL HAVE TO AGREE. The layout path walks
        ///     <c>RoomVolume</c> bounds, which are already in the building's local space; the scatter path
        ///     walks <c>RoomRegion</c> CELL indices, which are not, and adds the floor origin offset
        ///     separately.
        ///     </para>
        ///     <para>
        ///     THE CELL RECTANGLE THIS KEYS ON IS THE ONE IN THE GRID. <c>RoomRegion.Ix0..Ix1</c> is the
        ///     planner's INTENT and is never reconciled with the ownership grid, so a room that lost a
        ///     contested cell still holds a rectangle describing cells it does not own. MEASURED: one
        ///     bathroom's region claimed x[4..5] z[1..2] while the volume the layout path filed covers
        ///     x[4..4] z[0..1] — whole cells out on BOTH axes, so no offset could reconcile them. Both paths
        ///     now take the room's cell bounds from <c>roomAt</c> and agree by construction.
        ///     </para>
        ///     <para>
        ///     MEASURED CONSEQUENCE, which is what this fixes: a bathroom came out dressed TWICE — eight
        ///     fixtures under <c>RoomLayouts/Bathroom/…</c> from the palette pass and, because the skip failed,
        ///     a further prop under the scatter's own <c>InteriorProps</c> object. The scatter's configured
        ///     room type 3 IS Bathroom, so it was the one type that showed.
        ///     </para>
        ///     <para>
        ///     <c>TryComputeRoomBounds</c>, the scatter path's OWN bounds, uses <c>ix1 * Cell</c> for its far
        ///     edge and is one cell short — <c>PlaceRoomVolume</c> documents that same expression as the defect
        ///     it fixed. Latent while every room type has a palette, but the same mistake and worth correcting
        ///     before the scatter is relied on again.
        ///     </para>
        /// </remarks>
        private static bool IsAlreadyDressed(
            HashSet<string> dressedRooms, in RoomRegion room, int roomIndex, int[,] roomAt,
            int gridW, int gridD, int levelIdx, Vector3 originOffset)
        {
            if (dressedRooms == null || dressedRooms.Count == 0)
                return false;

            // The palette pass registers a hospital room under its own NAME. Pre-hospital types keep
            // the base name lookup, including its null result for Workshop, Pharmacy and friends.
            var typeName = room.RoomType >= RoomType.Reception
                ? room.RoomType.ToString()
                : Zombera.Data.RoomFloorSkinConfig.RoomTypeNameFromIndex((int)room.RoomType);
            if (string.IsNullOrEmpty(typeName))
                return false;

            var centre = RoomCentreOfCells(roomAt, gridW, gridD, roomIndex) + originOffset;
            return dressedRooms.Contains(RoomKey(typeName, levelIdx, centre));
        }

        /// <summary>
        ///     Phase 2: Places guaranteed standalone props that have guaranteedCount &gt; 0.
        /// </summary>
        private static void PlaceGuaranteedProps(
            GenerationContext context,
            GameObject propsRoot,
            PropPlacement[] props,
            in PropSpatialCtx spatial,
            Dictionary<PropPlacement, int> propCounts,
            List<PropArrangementLayout.PlacedFootprint> footprints)
        {
            var placed = 0;
            foreach (var placement in props)
            {
                if (placement.guaranteedCount <= 0 || placement.prefab == null)
                    continue;

                for (var g = 0; g < placement.guaranteedCount; g++)
                {
                    if (TrySpawnOneProp(context, propsRoot, placement, spatial,
                            propCounts, footprints))
                        placed++;
                    else
                        break;
                }
            }

            if (placed > 0)
                Debug.Log($"[Props] Guaranteed phase placed {placed} prop(s).");
        }

        private struct PropSpatialCtx
        {
            public float FloorY;
            public RoomWorldBounds Bounds;
            public RoomTouches Touches;
            public float LotMinX, LotMaxX, LotMinZ, LotMaxZ;
            public List<Vector3> DoorPositions;
            /// <summary>Squared door clearance radius — hard exclusion zone around each exterior door.</summary>
            public float DoorClearanceSq;

            /// <summary>
            ///     Doorways BETWEEN rooms. Kept separate from the exterior set because the two get different
            ///     radii: blocking a room-to-room passage strands the inner room, while an exterior door is
            ///     only one way in from outside.
            /// </summary>
            public List<Vector3> InteriorDoorPositions;
            public float InteriorDoorClearanceSq;
        }

        private static bool TryComputeRoomBounds(RoomRegion room, Vector3 originOffset, out RoomWorldBounds bounds)
        {
            const float roomMargin = 0.4f;

            // Raw wall face positions (cell-aligned, no margin).
            var wallMinX = room.Ix0 * CellSize - CellSize * 0.5f + originOffset.x;
            var wallMaxX = room.Ix1 * CellSize - CellSize * 0.5f + originOffset.x;
            var wallMinZ = room.Iz0 * CellSize - CellSize * 0.5f + originOffset.z;
            var wallMaxZ = room.Iz1 * CellSize - CellSize * 0.5f + originOffset.z;

            // Interior safe zone (inset by margin for random prop placement).
            var minX = wallMinX + roomMargin;
            var maxX = wallMaxX - roomMargin;
            var minZ = wallMinZ + roomMargin;
            var maxZ = wallMaxZ - roomMargin;

            if (maxX <= minX || maxZ <= minZ)
            {
                bounds = default;
                return false;
            }

            bounds = new RoomWorldBounds
            {
                MinX = minX, MaxX = maxX, MinZ = minZ, MaxZ = maxZ,
                WallMinX = wallMinX, WallMaxX = wallMaxX,
                WallMinZ = wallMinZ, WallMaxZ = wallMaxZ,
            };
            return true;
        }

        // ── Prop placement helpers ────────────────────────────────────────

        /// <summary>
        ///     Attempts to place a single guaranteed prop (Phase 2).
        ///     Returns false if placement failed after all retries.
        /// </summary>
        private static bool TrySpawnOneProp(
            GenerationContext context,
            GameObject propsRoot,
            PropPlacement placement,
            in PropSpatialCtx spatial,
            Dictionary<PropPlacement, int> propCounts,
            List<PropArrangementLayout.PlacedFootprint> footprints)
        {
            if (placement.prefab == null)
                return false;

            if (!propCounts.TryGetValue(placement, out var placed))
                placed = 0;
            if (placed >= placement.maxPerRoom)
                return false;

            var ctx = BuildConstraintCtx(spatial);
            const int maxTries = 12;
            for (var trial = 0; trial < maxTries; trial++)
            {
                if (TryInstantiateProp(context, propsRoot, placement, spatial, ctx, footprints))
                {
                    propCounts[placement] = placed + 1;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        ///     Weighted pick + place (Phase 3). Selects a random prop from the weighted
        ///     list and attempts placement.
        /// </summary>
        private static bool TrySpawnOneWeightedProp(
            GenerationContext context,
            GameObject propsRoot,
            PropPlacement[] props,
            in PropSpatialCtx spatial,
            Dictionary<PropPlacement, int> propCounts,
            List<PropArrangementLayout.PlacedFootprint> footprints)
        {
            var placement = PickWeightedProp(props, context.Random);
            if (placement.prefab == null)
                return false;

            return TrySpawnOneProp(context, propsRoot, placement, spatial, propCounts, footprints);
        }

        /// <summary>
        ///     Generates a random or aligned position, validates it, and instantiates.
        /// </summary>
        private static bool TryInstantiateProp(
            GenerationContext context,
            GameObject propsRoot,
            PropPlacement placement,
            in PropSpatialCtx spatial,
            in PropConstraintCtx ctx,
            List<PropArrangementLayout.PlacedFootprint> footprints)
        {
            float cx, cz;

            if (placement.wallAlignment == WallAlignment.Centered)
            {
                cx = (spatial.Bounds.MinX + spatial.Bounds.MaxX) * 0.5f;
                cz = (spatial.Bounds.MinZ + spatial.Bounds.MaxZ) * 0.5f;
            }
            else
            {
                if (!PropArrangementLayout.TryPickAgainstWall(spatial.Bounds,
                        spatial.Touches, placement.prefab,
                        context.Random.ToSystemRandom(),
                        spatial.DoorPositions,
                        out var wallPos, out _))
                    return false;
                cx = wallPos.x;
                cz = wallPos.z;
            }

            if (!PassesAllChecks(cx, cz, placement, ctx, footprints))
                return false;

            var yaw = ResolveSnappedYaw(
                placement.randomiseYaw ? context.Random.Value01() * 360f : 0f,
                placement);

            InstantiateProp(propsRoot, placement,
                new Vector3(cx, spatial.FloorY + placement.yOffset, cz), yaw, null);

            if (placement.footprintRadius > 0f)
                PropArrangementLayout.RecordFootprint(
                    new Vector2(cx, cz), placement.footprintRadius, footprints);

            return true;
        }

        /// <summary>
        ///     Instantiates the prop prefab and sets name, rotation, and scale.
        /// </summary>
        private static void InstantiateProp(
            GameObject propsRoot,
            PropPlacement placement,
            Vector3 worldPos,
            float yaw,
            RoomRegion? room)
        {
            var rot = Quaternion.Euler(0f, yaw, 0f);
            var go = Object.Instantiate(placement.prefab, worldPos, rot, propsRoot.transform);

            var roomName = room?.Name;
            go.name = roomName != null
                ? $"{placement.prefab.name}_{roomName}"
                : placement.prefab.name;

            var scale = GlobalPropScaleNormalizer * placement.scaleOverride;
            if (scale <= 0f) scale = 1f;
            go.transform.localScale = Vector3.one * scale;
        }

        // ── Helpers ────────────────────────────────────────────────────────────

        /// <summary>
        ///     Returns the floor origin offset for the given level index.
        ///     In skyscraper mode floors are centered within the base footprint.
        /// </summary>
        private static Vector3 GetFloorOriginOffset(GenerationContext context, int levelIdx)
        {
            if (context.Plan.SkyscraperMode &&
                context.Plan.FloorOffsets != null &&
                levelIdx < context.Plan.FloorOffsets.Length)
                return context.Plan.FloorOffsets[levelIdx];

            return Vector3.zero;
        }

        /// <summary>
        ///     Collects the door positions a room must keep clear, in the same local space the room bounds are
        ///     computed in.
        /// </summary>
        /// <remarks>
        ///     INTERIOR DOORWAYS USED TO BE MISSING ENTIRELY. This walked only <c>PerimeterWallPlans</c>, so
        ///     <c>doorClearanceRadius</c> protected the way in from outside while a prop could sit squarely in
        ///     the only opening between two rooms — which strands the inner room. They are collected here from
        ///     <c>FloorRoomPlan.InteriorWalls</c>, the same list <c>PlaceInteriorWallSegment</c> builds the
        ///     <c>IntWall_Door_*</c> geometry from, so the cleared volume and the visible doorway cannot
        ///     disagree about where a door is.
        /// </remarks>
        private static RoomDoorPositions CollectDoorPositions(
            GenerationContext context, int levelIdx, Vector3 originOffset)
        {
            var exterior = new List<Vector3>();
            var interior = new List<Vector3>();

            foreach (var wallPlan in context.Plan.PerimeterWallPlans)
            {
                if (wallPlan.Level != levelIdx)
                    continue;

                foreach (var seg in wallPlan.Segments)
                {
                    if (seg.IsDoor)
                        exterior.Add(seg.Segment.Position);
                }
            }

            foreach (var floorPlan in context.Plan.FloorRoomPlans)
            {
                if (floorPlan.Level != levelIdx) continue;

                foreach (var wall in floorPlan.InteriorWalls)
                {
                    if (!wall.IsDoorway) continue;

                    // Interior wall positions are authored without the floor offset (the wall placement
                    // adds it), while room bounds and perimeter doors already carry it.
                    interior.Add(wall.Segment.Position + originOffset);
                }
            }

            return new RoomDoorPositions(exterior, interior);
        }

        /// <summary>Exterior and interior door positions for one floor, kept apart so each can have its own radius.</summary>
        private readonly struct RoomDoorPositions
        {
            public readonly List<Vector3> Exterior;
            public readonly List<Vector3> Interior;

            public RoomDoorPositions(List<Vector3> exterior, List<Vector3> interior)
            {
                Exterior = exterior;
                Interior = interior;
            }
        }

        /// <summary>
        ///     Picks a prop from the weighted list. Returns the prop (not null) but prefab may be null.
        /// </summary>
        private static PropPlacement PickWeightedProp(PropPlacement[] props, GenerationRandom random)
        {
            if (props == null || props.Length == 0)
                return default;

            var total = 0f;
            foreach (var p in props)
                total += Mathf.Max(0f, p.weight);

            if (total <= 0f)
                return props[random.RangeExclusive(0, props.Length)];

            var roll = random.Value01() * total;
            var acc = 0f;
            foreach (var p in props)
            {
                acc += Mathf.Max(0f, p.weight);
                if (roll <= acc)
                    return p;
            }

            return props[props.Length - 1];
        }

        // ── Constraint checking ────────────────────────────────────────────

        /// <summary>
        ///     Validates a candidate world-space position against all placement constraints.
        /// </summary>
        private struct PropConstraintCtx
        {
            public bool touchesLeft, touchesRight, touchesBottom, touchesTop;
            public float lotMinX, lotMaxX, lotMinZ, lotMaxZ;
            public List<Vector3> doorPositions;
            public float doorClearanceSq;
            public List<Vector3> interiorDoorPositions;
            public float interiorDoorClearanceSq;
        }

        private static PropConstraintCtx BuildConstraintCtx(in PropSpatialCtx spatial)
        {
            return new PropConstraintCtx
            {
                touchesLeft = spatial.Touches.Left,
                touchesRight = spatial.Touches.Right,
                touchesBottom = spatial.Touches.Bottom,
                touchesTop = spatial.Touches.Top,
                lotMinX = spatial.LotMinX,
                lotMaxX = spatial.LotMaxX,
                lotMinZ = spatial.LotMinZ,
                lotMaxZ = spatial.LotMaxZ,
                doorPositions = spatial.DoorPositions,
                doorClearanceSq = spatial.DoorClearanceSq,
                interiorDoorPositions = spatial.InteriorDoorPositions,
                interiorDoorClearanceSq = spatial.InteriorDoorClearanceSq,
            };
        }

        /// <summary>Runs all placement checks: constraints, door zone, overlap, room bounds.</summary>
        private static bool PassesAllChecks(
            float cx, float cz, PropPlacement placement,
            in PropConstraintCtx ctx,
            List<PropArrangementLayout.PlacedFootprint> footprints)
        {
            if (!PassesConstraints(cx, cz, placement, ctx)) return false;
            if (!CheckDoorClearanceZone(cx, cz, ctx)) return false;
            if (PropArrangementLayout.HasOverlap(
                    new Vector2(cx, cz), placement.footprintRadius, footprints))
                return false;
            return true;
        }

        private static bool PassesConstraints(float cx, float cz, PropPlacement placement, in PropConstraintCtx ctx)
        {
            if (!CheckWallDistance(cx, cz, placement, ctx)) return false;
            if (!CheckDoorDistance(cx, cz, placement, ctx)) return false;
            if (cx < ctx.lotMinX || cx > ctx.lotMaxX || cz < ctx.lotMinZ || cz > ctx.lotMaxZ)
                return false;
            return true;
        }

        /// <summary>
        ///     Hard exclusion zone: a circle around each door position. No prop may be placed inside.
        ///     Exterior and interior doorways are tested against their own radii — see
        ///     <see cref="InteriorPropConfig.interiorDoorClearanceRadius" /> for why they differ.
        /// </summary>
        private static bool CheckDoorClearanceZone(float cx, float cz, in PropConstraintCtx ctx)
        {
            if (!OutsideRadius(cx, cz, ctx.doorPositions, ctx.doorClearanceSq))
                return false;

            return OutsideRadius(cx, cz, ctx.interiorDoorPositions, ctx.interiorDoorClearanceSq);
        }

        private static bool OutsideRadius(float cx, float cz, List<Vector3> positions, float radiusSq)
        {
            if (radiusSq <= 0f || positions == null || positions.Count == 0)
                return true;

            foreach (var doorPos in positions)
            {
                var dx = cx - doorPos.x;
                var dz = cz - doorPos.z;
                if (dx * dx + dz * dz < radiusSq)
                    return false;
            }

            return true;
        }

        private static bool CheckWallDistance(float cx, float cz, PropPlacement placement, in PropConstraintCtx ctx)
        {
            if (placement.minWallDistance <= 0f) return true;
            var nearestWallDist = float.MaxValue;
            if (ctx.touchesLeft)   nearestWallDist = Mathf.Min(nearestWallDist, cx - ctx.lotMinX);
            if (ctx.touchesRight)  nearestWallDist = Mathf.Min(nearestWallDist, ctx.lotMaxX - cx);
            if (ctx.touchesBottom) nearestWallDist = Mathf.Min(nearestWallDist, cz - ctx.lotMinZ);
            if (ctx.touchesTop)    nearestWallDist = Mathf.Min(nearestWallDist, ctx.lotMaxZ - cz);
            return nearestWallDist >= placement.minWallDistance;
        }

        private static bool CheckDoorDistance(float cx, float cz, PropPlacement placement, in PropConstraintCtx ctx)
        {
            if (placement.minDoorDistance <= 0f || ctx.doorPositions.Count == 0) return true;
            var minDistSq = placement.minDoorDistance * placement.minDoorDistance;
            var nearestDoorSq = float.MaxValue;
            foreach (var doorPos in ctx.doorPositions)
            {
                var dx = cx - doorPos.x;
                var dz = cz - doorPos.z;
                var distSq = dx * dx + dz * dz;
                if (distSq < nearestDoorSq) nearestDoorSq = distSq;
            }
            return nearestDoorSq >= minDistSq;
        }

        // ── Yaw snapping ──────────────────────────────────────────────────

        /// <summary>
        ///     Snaps a yaw angle to the nearest multiple of yawSnapDegrees when configured.
        ///     Falls back to the raw yaw if snapping is disabled or yawSnapDegrees ≤ 0.
        /// </summary>
        private static float ResolveSnappedYaw(float rawYaw, PropPlacement placement)
        {
            if (!placement.randomiseYaw)
                return 0f;

            if (placement.yawSnapDegrees <= 0f)
                return rawYaw;

            var snap = placement.yawSnapDegrees;
            var steps = Mathf.RoundToInt(360f / snap);
            var snappedIndex = Mathf.RoundToInt(rawYaw / snap) % steps;
            if (snappedIndex < 0) snappedIndex += steps;
            return snappedIndex * snap;
        }

        /// <summary>Returns true if the XZ point is within the room bounds.</summary>
        private static bool IsInRoomBounds(float x, float z, in RoomWorldBounds bounds)
        {
            return x >= bounds.MinX && x <= bounds.MaxX
                && z >= bounds.MinZ && z <= bounds.MaxZ;
        }

        // ── Room cell decomposition ────────────────────────────────────────
        //
        // Shared by PlaceRoomVolume (ModularSingleLevelHouseGeneratorTool.Building.cs) and
        // BuildRoomFloorBounds below, so the shipped RoomVolume boxes and the floor-material lookup describe
        // the same cells by construction. It lives here rather than in its own partial because a NEW source
        // file added under Assets/ did not get a .meta generated by the import pipeline on this machine, so it
        // never entered the compilation and the assembly would not build.

        /// <summary>
        ///     The maximal rectangles one room's cells form, in the room's own cell indices.
        /// </summary>
        /// <remarks>
        ///     Decomposed rather than bounding-boxed so a non-rectangular room cannot describe floor it does
        ///     not own. Two passes: every maximal vertical run of the room within a column, then a horizontal
        ///     extension that groups runs spanning IDENTICAL rows. Because each cell belongs to exactly one
        ///     run and each run to exactly one rectangle, the result cannot overlap itself — which an
        ///     adjacent-row merge pass could not promise on a room with a hole in it.
        ///
        ///     The second pass CONSUMES what the first pass claimed, which is what makes the result disjoint.
        ///     Without that, every run in a column independently extended rightward into the next column's
        ///     matching run and the same cells were claimed twice — MEASURED as `overlaps=3 KitchenxKitchen
        ///     LivingRoomxLivingRoom BedroomxBedroom` on a generated 4x5, with a Kitchen ledgered at 4 cells
        ///     shipping 6. A run whose cells are already covered is skipped, so each cell ends up in exactly
        ///     one rectangle.
        ///
        ///     A plain rectangle still comes out as the single box it always was: on a 2x2 its two columns
        ///     carry runs [0..1] and merge into one rectangle covering both columns.
        /// </remarks>
        private static List<RoomRect> DecomposeRoom(int[,] roomAt, int gridW, int gridD, int ri)
        {
            var rects = new List<RoomRect>();
            if (roomAt == null) return rects;
            if (roomAt.GetLength(0) != gridW || roomAt.GetLength(1) != gridD) return rects;

            var claimed = new bool[gridW, gridD];

            var ix = 0;
            while (ix < gridW)
            {
                var runs = new List<CellRun>();
                CollectColumnRuns(roomAt, gridD, ri, ix, runs);

                for (var i = 0; i < runs.Count; i++)
                {
                    var run = runs[i];
                    if (claimed[ix, run.Z0]) continue;

                    var last = ix;
                    var nx = ix + 1;

                    while (nx < gridW
                           && !claimed[nx, run.Z0]
                           && HasRunAt(roomAt, gridD, ri, nx, run))
                    {
                        last = nx;
                        nx++;
                    }

                    for (var cx = ix; cx <= last; cx++)
                        for (var cz = run.Z0; cz <= run.Z1; cz++)
                            claimed[cx, cz] = true;

                    rects.Add(new RoomRect(ix, run.Z0, last, run.Z1));
                }

                ix++;
            }

            return rects;
        }

        private static void CollectColumnRuns(int[,] roomAt, int gridD, int ri, int ix, List<CellRun> into)
        {
            var iz = 0;
            while (iz < gridD)
            {
                if (roomAt[ix, iz] != ri) { iz++; continue; }

                var start = iz;
                while (iz < gridD && roomAt[ix, iz] == ri) iz++;

                into.Add(new CellRun(start, iz - 1));
            }
        }

        /// <summary>
        ///     True when column <paramref name="ix"/> holds this room across EXACTLY <c>run</c>'s rows — the
        ///     same cells and no more. Requiring an exact match is what keeps the rectangles disjoint: a run
        ///     may only be extended sideways into a column where it is a whole run, never into one where it
        ///     is a fragment of a taller run that has already been emitted.
        /// </summary>
        private static bool HasRunAt(int[,] roomAt, int gridD, int ri, int ix, in CellRun run)
        {
            if (run.Z0 < 0 || run.Z1 >= gridD) return false;

            for (var iz = run.Z0; iz <= run.Z1; iz++)
                if (roomAt[ix, iz] != ri) return false;

            var above = run.Z0 - 1;
            if (above >= 0 && roomAt[ix, above] == ri) return false;

            var below = run.Z1 + 1;
            if (below < gridD && roomAt[ix, below] == ri) return false;

            return true;
        }

        /// <summary>One maximal vertical run of a room's cells within a single column.</summary>
        private readonly struct CellRun
        {
            public readonly int Z0;
            public readonly int Z1;

            public CellRun(int z0, int z1)
            {
                Z0 = z0;
                Z1 = z1;
            }
        }

        /// <summary>One axis-aligned run of cells a room owns, inclusive on all four edges.</summary>
        private readonly struct RoomRect
        {
            public readonly int Ix0;
            public readonly int Iz0;
            public readonly int Ix1;
            public readonly int Iz1;

            public RoomRect(int ix0, int iz0, int ix1, int iz1)
            {
                Ix0 = ix0;
                Iz0 = iz0;
                Ix1 = ix1;
                Iz1 = iz1;
            }
        }

        // ── Per-room floor materials ────────────────────────────────────────

        /// <summary>
        ///     After the main reskin pass, applies floor materials from the <see cref="RoomFloorSkinConfig" />
        ///     to floor renderers, resolved through the building's floor THEME rather than per room type.
        /// </summary>
        /// <remarks>
        ///     The per-type material is now a FALLBACK, used only for a rectangle the theme could not cover —
        ///     it is no longer what decides the floor. See <c>ResolveFloorThemeMaterials</c> for why a
        ///     type-keyed pick cannot be correct: it cuts a shared open-plan floor along a room boundary the
        ///     planner deliberately left unwalled.
        /// </remarks>
        /// <returns>How many floor renderers took a new material.</returns>
        private static int ApplyRoomFloorMaterials(GameObject root, GenerationContext context, RoomFloorSkinConfig config)
        {
            if (config == null)
                return 0;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return 0;

            var rects = BuildRoomFloorRects(context);
            if (rects.Count == 0)
                return 0;

            var themeMaterials = ResolveFloorThemeMaterials(rects, config, context.Random);
            var roomTypeMaterials = new Dictionary<string, Material>();

            var applied = 0;
            foreach (var r in renderers)
            {
                if (!IsFloorRenderer(r))
                    continue;

                if (TryApplyFloorMaterial(r, rects, themeMaterials, roomTypeMaterials, config))
                    applied++;
            }

            if (applied > 0)
            {
                Debug.Log(
                    $"[ModularSingleLevelHouseGeneratorTool] Applied floor materials to {applied} floor renderer(s) " +
                    $"from a {DescribeThemeSize(rects, themeMaterials)} theme.");
            }

            return applied;
        }

        /// <summary>One-line summary of which materials the theme settled on, for the generation log.</summary>
        private static string DescribeThemeSize(
            List<RoomFloorCellRect> rects,
            Dictionary<FloorCell, Material> themeMaterials)
        {
            var names = new List<string>();
            foreach (var rect in rects)
            {
                for (var ix = rect.Ix0; ix <= rect.Ix1; ix++)
                {
                    for (var iz = rect.Iz0; iz <= rect.Iz1; iz++)
                    {
                        var cell = new FloorCell(rect.Level, ix, iz);
                        if (!themeMaterials.TryGetValue(cell, out var mat) || mat == null)
                            continue;

                        if (!names.Contains(mat.name))
                            names.Add(mat.name);
                    }
                }
            }

            return names.Count == 0 ? "0-material (per-type fallback)" : $"{names.Count}-material [{string.Join(", ", names)}]";
        }

        /// <summary>
        ///     One resolved floor rectangle per room per level, in CELL indices and carrying the owning plan,
        ///     so the theme pass can rebuild each level's connectivity without re-deriving the grid.
        /// </summary>
        /// <remarks>
        ///     ONE ENTRY PER CELL RECTANGLE, derived from the same ownership grid the walls are built from —
        ///     not from <c>RoomRegion.Ix0/Ix1</c>.
        ///
        ///     MEASURED DEFECT. Reading the region rectangles made this pass cover ground that belongs to no
        ///     room's cells, and MISS ground that does. On a generated 6x6 the ledger reports LivingRoom
        ///     `cells=12` over a 3x3 block and Bedroom `cells=5` over a 2x3 block, while this method produced
        ///     LivingRoom at z[1.5..10.5] and Bedroom at x[4.5..10.5] z[7.5..13.5] — one to three cells off the
        ///     slabs. The result was `applied=0` on two consecutive runs: not one floor slab matched a room, so
        ///     every slab kept the part prefab's own `M_Grid_Grey_01` and the building shipped with strip of
        ///     untextured grid floor along its front row. That is the visible "some ground has no material".
        ///
        ///     A region rectangle is the PLANNER's intent and is never reconciled with the grid:
        ///     <c>BuildRoomAtGrid</c> gives each cell to the first room claiming it, so a room that loses an
        ///     overlap keeps a rectangle describing cells it does not own. Decomposing the grid instead makes
        ///     this pass and the geometry agree by construction.
        /// </remarks>
        private static List<RoomFloorCellRect> BuildRoomFloorRects(GenerationContext context)
        {
            var rects = new List<RoomFloorCellRect>();

            for (var levelIdx = 0; levelIdx < context.Plan.FloorRoomPlans.Count; levelIdx++)
            {
                var floorPlan = context.Plan.FloorRoomPlans[levelIdx];
                if (floorPlan.Rooms == null || floorPlan.RoomAt == null)
                    continue;

                var originOffset = GetFloorOriginOffset(context, levelIdx);
                var gridW = floorPlan.FloorPlanWidth;
                var gridD = floorPlan.FloorPlanDepth;

                for (var ri = 0; ri < floorPlan.Rooms.Count; ri++)
                {
                    var room = floorPlan.Rooms[ri];
                    var typeName = Zombera.Data.RoomFloorSkinConfig.RoomTypeNameFromIndex((int)HospitalPropFallback(room.RoomType));
                    if (string.IsNullOrEmpty(typeName))
                        continue;

                    foreach (var cellRect in DecomposeRoom(floorPlan.RoomAt, gridW, gridD, ri))
                    {
                        rects.Add(new RoomFloorCellRect(
                            floorPlan,
                            floorPlan.Level,
                            ri,
                            room.RoomType,
                            cellRect.Ix0,
                            cellRect.Iz0,
                            cellRect.Ix1,
                            cellRect.Iz1,
                            gridW,
                            gridD,
                            originOffset));
                    }
                }
            }

            return rects;
        }

        /// <summary>
        ///     A room's decomposed cell rectangle, plus everything needed to place it in the plan it came from.
        /// </summary>
        /// <remarks>
        ///     Cell indices, not world metres: the theme pass compares a slab's grid cell against these, which
        ///     removes the half-cell origin arithmetic that used to be duplicated between the bounds builder
        ///     and the placer and that the "some ground has no material" defect lived in.
        /// </remarks>
        private readonly struct RoomFloorCellRect
        {
            internal readonly FloorRoomPlan Plan;
            internal readonly int Level;
            internal readonly int RoomIndex;
            internal readonly RoomType RoomType;
            internal readonly int Ix0;
            internal readonly int Iz0;
            internal readonly int Ix1;
            internal readonly int Iz1;
            internal readonly int GridWidth;
            internal readonly int GridDepth;
            internal readonly Vector3 OriginOffset;

            internal RoomFloorCellRect(
                FloorRoomPlan plan, int level, int roomIndex, RoomType roomType,
                int ix0, int iz0, int ix1, int iz1,
                int gridWidth, int gridDepth, Vector3 originOffset)
            {
                Plan = plan;
                Level = level;
                RoomIndex = roomIndex;
                RoomType = roomType;
                Ix0 = ix0;
                Iz0 = iz0;
                Ix1 = ix1;
                Iz1 = iz1;
                GridWidth = gridWidth;
                GridDepth = gridDepth;
                OriginOffset = originOffset;
            }

            /// <summary>World Y of this level's floor surface, in the prefab's own space.</summary>
            internal float FloorY => FloorSurfaceY + Level * WallHeight + OriginOffset.y;
        }

        /// <summary>
        ///     World-space XZ bounds and floor Y per room rectangle, for the passes that match renderers
        ///     POSITIONALLY rather than by cell: interior wall paint and ceilings.
        /// </summary>
        /// <remarks>
        ///     Derived from <see cref="BuildRoomFloorRects"/> rather than rebuilt, so the half-cell origin
        ///     arithmetic lives in exactly one place. Two independent conversions between the cell grid and
        ///     world metres is the shape the "some ground has no material" defect had.
        /// </remarks>
        private static List<(Rect xz, string roomTypeName, float floorY)> BuildRoomFloorBounds(
            GenerationContext context)
        {
            var bounds = new List<(Rect xz, string roomTypeName, float floorY)>();

            foreach (var rect in BuildRoomFloorRects(context))
            {
                var typeName = Zombera.Data.RoomFloorSkinConfig.RoomTypeNameFromIndex((int)HospitalPropFallback(rect.RoomType));
                if (string.IsNullOrEmpty(typeName))
                    continue;

                var origin = rect.OriginOffset;
                var minX = rect.Ix0 * CellSize - CellSize * 0.5f + origin.x;
                var maxX = (rect.Ix1 + 1) * CellSize - CellSize * 0.5f + origin.x;
                var minZ = rect.Iz0 * CellSize - CellSize * 0.5f + origin.z;
                var maxZ = (rect.Iz1 + 1) * CellSize - CellSize * 0.5f + origin.z;

                bounds.Add((Rect.MinMaxRect(minX, minZ, maxX, maxZ), typeName, rect.FloorY));
            }

            return bounds;
        }

        /// <summary>
        ///     Detects floor renderers by name (own or parent contains "floor").
        /// </summary>
        private static bool IsFloorRenderer(Renderer r)
        {
            if (r.name.IndexOf("floor", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            return r.transform.parent != null
                   && r.transform.parent.name.IndexOf("floor", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        ///     Tries to match a floor renderer to a room rectangle and apply that rectangle's material.
        ///     Returns true when a material was applied.
        /// </summary>
        private static bool TryApplyFloorMaterial(
            Renderer r,
            List<RoomFloorCellRect> rects,
            Dictionary<FloorCell, Material> themeMaterials,
            Dictionary<string, Material> roomTypeMaterials,
            RoomFloorSkinConfig config)
        {
            var pos = r.transform.position;

            foreach (var rect in rects)
            {
                if (Mathf.Abs(pos.y - rect.FloorY) > WallHeight * 0.5f)
                    continue;

                var ix = CellIndexFromPieceCoordinate(pos.x - rect.OriginOffset.x);
                var iz = CellIndexFromPieceCoordinate(pos.z - rect.OriginOffset.z);
                if (ix < rect.Ix0 || ix > rect.Ix1 || iz < rect.Iz0 || iz > rect.Iz1)
                    continue;

                var mat = ResolveFloorMaterialForCell(rect, new FloorCell(rect.Level, ix, iz),
                    themeMaterials, roomTypeMaterials, config);
                if (mat == null || mat == r.sharedMaterial)
                    return false;

                Undo.RecordObject(r, "Apply Room Floor Material");
                r.sharedMaterial = mat;
                EditorUtility.SetDirty(r);
                return true;
            }

            return false;
        }

        /// <summary>
        ///     The material for one floor cell: the theme's pick when the theme covered this cell, otherwise
        ///     this room type's own weighted pick, resolved once and cached.
        /// </summary>
        private static Material ResolveFloorMaterialForCell(
            in RoomFloorCellRect rect,
            FloorCell cell,
            Dictionary<FloorCell, Material> themeMaterials,
            Dictionary<string, Material> roomTypeMaterials,
            RoomFloorSkinConfig config)
        {
            if (themeMaterials.TryGetValue(cell, out var themed) && themed != null)
                return themed;

            var typeName = Zombera.Data.RoomFloorSkinConfig.RoomTypeNameFromIndex((int)HospitalPropFallback(rect.RoomType));
            if (string.IsNullOrEmpty(typeName))
                return null;

            if (roomTypeMaterials.TryGetValue(typeName, out var cached))
                return cached;

            var picked = config.PickFloorMaterial(typeName);
            roomTypeMaterials[typeName] = picked;
            return picked;
        }

        // ── Per-room interior wall paint materials ──────────────────────────

        /// <summary>
        ///     After the main reskin pass, applies per-room-type interior wall paint
        ///     materials from the <see cref="RoomFloorSkinConfig"/> to interior wall
        ///     renderers (<c>IntWall_*</c>) that fall within each room's world-space bounds.
        /// </summary>
        /// <returns>true if any interior wall materials were changed.</returns>
        private static bool ApplyRoomInteriorWallMaterials(GameObject root, GenerationContext context, RoomFloorSkinConfig config)
        {
            if (config == null)
                return false;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return false;

            var roomBounds = BuildRoomFloorBounds(context);
            if (roomBounds.Count == 0)
                return false;

            var roomTypeMaterials = PrePickRoomWallMaterials(config, roomBounds);
            if (roomTypeMaterials.Count == 0)
                return false;

            var applied = 0;
            foreach (var r in renderers)
            {
                if (!IsInteriorWallRenderer(r))
                    continue;

                if (TryApplyWallMaterial(r, roomBounds, roomTypeMaterials))
                    applied++;
            }

            if (applied > 0)
                Debug.Log(
                    $"[ModularSingleLevelHouseGeneratorTool] Applied per-room interior wall paint to {applied} wall renderer(s).");

            return applied > 0;
        }

        /// <summary>
        ///     Pre-picks one wall paint material per room type name for consistent per-room results.
        /// </summary>
        private static Dictionary<string, Material> PrePickRoomWallMaterials(
            RoomFloorSkinConfig config,
            List<(Rect xz, string roomTypeName, float floorY)> roomBounds)
        {
            var materials = new Dictionary<string, Material>();
            foreach (var (_, roomTypeName, _) in roomBounds)
            {
                if (string.IsNullOrEmpty(roomTypeName) || materials.ContainsKey(roomTypeName))
                    continue;

                var mat = config.PickWallPaintMaterial(roomTypeName);
                if (mat != null)
                    materials[roomTypeName] = mat;
            }

            return materials;
        }

        /// <summary>
        ///     Returns true when the renderer or its parent is an interior wall piece
        ///     (name contains "IntWall" or "InteriorWall").
        /// </summary>
        private static bool IsInteriorWallRenderer(Renderer r)
        {
            if (r.name.IndexOf("IntWall", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (r.name.IndexOf("InteriorWall", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            if (r.transform.parent != null)
            {
                var parentName = r.transform.parent.name;
                if (parentName.IndexOf("IntWall", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                if (parentName.IndexOf("InteriorWall", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Tries to match a renderer to a room and apply the room-type's wall paint material.
        ///     Returns true when a material was applied.
        /// </summary>
        private static bool TryApplyWallMaterial(
            Renderer r,
            List<(Rect xz, string roomTypeName, float floorY)> roomBounds,
            Dictionary<string, Material> roomTypeMaterials)
        {
            var pos = r.transform.position;

            foreach (var (xz, roomTypeName, floorY) in roomBounds)
            {
                if (string.IsNullOrEmpty(roomTypeName))
                    continue;

                if (Mathf.Abs(pos.y - floorY) > WallHeight * 0.5f)
                    continue;

                if (!xz.Contains(new Vector2(pos.x, pos.z)))
                    continue;

                if (!roomTypeMaterials.TryGetValue(roomTypeName, out var mat) || mat == r.sharedMaterial)
                    return false;

                Undo.RecordObject(r, "Apply Room Wall Material");
                r.sharedMaterial = mat;
                EditorUtility.SetDirty(r);
                return true;
            }

            return false;
        }

        // ── Per-room ceiling materials ──────────────────────────────────────

        /// <summary>
        ///     After the main reskin pass, applies per-room-type ceiling materials
        ///     from the <see cref="RoomFloorSkinConfig"/> to ceiling renderers that
        ///     fall within each room's world-space bounds.
        /// </summary>
        /// <returns>true if any ceiling materials were changed.</returns>
        private static bool ApplyRoomCeilingMaterials(GameObject root, GenerationContext context, RoomFloorSkinConfig config)
        {
            if (config == null)
                return false;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return false;

            var roomBounds = BuildRoomFloorBounds(context);
            if (roomBounds.Count == 0)
                return false;

            var roomTypeMaterials = PrePickRoomCeilingMaterials(config, roomBounds);
            if (roomTypeMaterials.Count == 0)
                return false;

            var applied = 0;
            foreach (var r in renderers)
            {
                if (!IsCeilingRenderer(r))
                    continue;

                if (TryApplyCeilingMaterial(r, roomBounds, roomTypeMaterials))
                    applied++;
            }

            if (applied > 0)
                Debug.Log(
                    $"[ModularSingleLevelHouseGeneratorTool] Applied per-room ceiling materials to {applied} ceiling renderer(s).");

            return applied > 0;
        }

        /// <summary>
        ///     Pre-picks one ceiling material per room type name for consistent per-room results.
        /// </summary>
        private static Dictionary<string, Material> PrePickRoomCeilingMaterials(
            RoomFloorSkinConfig config,
            List<(Rect xz, string roomTypeName, float floorY)> roomBounds)
        {
            var materials = new Dictionary<string, Material>();
            foreach (var (_, roomTypeName, _) in roomBounds)
            {
                if (string.IsNullOrEmpty(roomTypeName) || materials.ContainsKey(roomTypeName))
                    continue;

                var mat = config.PickCeilingMaterial(roomTypeName);
                if (mat != null)
                    materials[roomTypeName] = mat;
            }

            return materials;
        }

        /// <summary>
        ///     Returns true when the renderer or its parent is a ceiling piece
        ///     (name contains "Ceiling").
        /// </summary>
        private static bool IsCeilingRenderer(Renderer r)
        {
            if (r.name.IndexOf("Ceiling", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            return r.transform.parent != null
                   && r.transform.parent.name.IndexOf("Ceiling", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        ///     Tries to match a renderer to a room and apply the room-type's ceiling material.
        ///     Returns true when a material was applied.
        /// </summary>
        private static bool TryApplyCeilingMaterial(
            Renderer r,
            List<(Rect xz, string roomTypeName, float floorY)> roomBounds,
            Dictionary<string, Material> roomTypeMaterials)
        {
            var pos = r.transform.position;

            foreach (var (xz, roomTypeName, floorY) in roomBounds)
            {
                if (string.IsNullOrEmpty(roomTypeName))
                    continue;

                if (Mathf.Abs(pos.y - floorY) > WallHeight * 0.5f)
                    continue;

                if (!xz.Contains(new Vector2(pos.x, pos.z)))
                    continue;

                if (!roomTypeMaterials.TryGetValue(roomTypeName, out var mat) || mat == r.sharedMaterial)
                    return false;

                Undo.RecordObject(r, "Apply Room Ceiling Material");
                r.sharedMaterial = mat;
                EditorUtility.SetDirty(r);
                return true;
            }

            return false;
        }
    }

    internal readonly struct RoomTouches
    {
        public readonly bool Left, Right, Bottom, Top;
        public RoomTouches(bool left, bool right, bool bottom, bool top)
        {
            Left = left; Right = right; Bottom = bottom; Top = top;
        }
    }

    internal struct RoomWorldBounds
    {
        /// <summary>Interior bounds with margin (safe zone for random prop placement).</summary>
        public float MinX, MaxX, MinZ, MaxZ;

        /// <summary>Actual wall face positions (no margin) — use for wall-aligned placement.</summary>
        public float WallMinX, WallMaxX, WallMinZ, WallMaxZ;
    }

    /// <summary>
    ///     Spatial placement logic for props — wall-aligned positioning, centered positioning,
    ///     prefab edge-distance computation, and footprint overlap detection.
    /// </summary>
    internal static class PropArrangementLayout
    {
        private const float OverlapSpacing = 0.3f;

        /// <summary>Per-prefab cache of distances from local origin to cardinal renderer edges.</summary>
        private static readonly Dictionary<GameObject, (float plusX, float minusX, float plusZ, float minusZ)>
            s_PrefabEdgeCache = new();

        /// <summary>
        ///     Computes the distance from the prefab root pivot to each of the four cardinal
        ///     edges (+X, -X, +Z, -Z) of the combined renderer bounding box in local space.
        ///     Falls back to a 0.5 m default disc when the prefab has no renderers.
        /// </summary>
        private static (float plusX, float minusX, float plusZ, float minusZ) GetPivotToEdgeDistances(
            GameObject prefab)
        {
            if (prefab == null)
                return (0.5f, 0.5f, 0.5f, 0.5f);

            if (s_PrefabEdgeCache.TryGetValue(prefab, out var cached))
                return cached;

            var path = AssetDatabase.GetAssetPath(prefab);
            if (string.IsNullOrEmpty(path))
            {
                s_PrefabEdgeCache[prefab] = (0.5f, 0.5f, 0.5f, 0.5f);
                return s_PrefabEdgeCache[prefab];
            }

            var contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var extents = ComputeEdgeExtentsFromRoot(contents);
                s_PrefabEdgeCache[prefab] = extents;
                return extents;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>
        ///     Walks all renderers in the prefab hierarchy and returns the local-space
        ///     bounding-box distances from the root transform origin to each cardinal edge.
        /// </summary>
        private static (float plusX, float minusX, float plusZ, float minusZ) ComputeEdgeExtentsFromRoot(
            GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(false);
            if (renderers.Length == 0)
                return (0.5f, 0.5f, 0.5f, 0.5f);

            Bounds? combined = null;
            foreach (var r in renderers)
            {
                // Transform world-space renderer bounds back to root local space.
                var localMin = root.transform.InverseTransformPoint(r.bounds.min);
                var localMax = root.transform.InverseTransformPoint(r.bounds.max);
                var localCenter = (localMin + localMax) * 0.5f;
                var localSize = localMax - localMin;
                var localBounds = new Bounds(localCenter, localSize);

                if (combined == null)
                    combined = localBounds;
                else
                    combined.Value.Encapsulate(localBounds);
            }

            if (combined == null)
                return (0.5f, 0.5f, 0.5f, 0.5f);

            var b = combined.Value;
            return (
                plusX: Mathf.Max(0f, b.max.x),
                minusX: Mathf.Max(0f, -b.min.x),
                plusZ: Mathf.Max(0f, b.max.z),
                minusZ: Mathf.Max(0f, -b.min.z)
            );
        }

        private enum WallSide { Left, Right, Bottom, Top }

        /// <summary>
        ///     Picks a position against a room wall using a realistic placement
        ///     strategy: prefers exterior walls without doors, biases toward corners
        ///     rather than dead-center, and returns different positions on successive
        ///     calls so retries explore the room.
        /// </summary>
        public static bool TryPickAgainstWall(
            in RoomWorldBounds bounds,
            in RoomTouches touches,
            GameObject prefab,
            System.Random random,
            List<Vector3> doorPositions,
            out Vector3 anchorPos,
            out float anchorYaw)
        {
            const float wallSurfaceOffset = 0.05f;

            var (_, _, plusZ, _) = GetPivotToEdgeDistances(prefab);
            var walls = BuildWallCandidates(bounds, touches, plusZ,
                wallSurfaceOffset, doorPositions);

            return TryPickFromWallCandidates(walls, bounds, random,
                out anchorPos, out anchorYaw);
        }

        private static List<WallCandidate> BuildWallCandidates(
            in RoomWorldBounds bounds, in RoomTouches touches,
            float plusZ, float wallSurfaceOffset, List<Vector3> doorPositions)
        {
            var walls = new List<WallCandidate>(4);

            // WallCoord uses the UNMARGINED wall face position so the prop
            // sits flush against the actual wall. AlongMin/AlongMax use the
            // margined interior bounds to keep props away from corners.
            walls.Add(new WallCandidate
            {
                Side = WallSide.Left, Length = bounds.MaxZ - bounds.MinZ,
                IsExterior = touches.Left,
                WallCoordX = bounds.WallMinX + plusZ + wallSurfaceOffset,
                AlongMin = bounds.MinZ, AlongMax = bounds.MaxZ, Yaw = 270f,
                DoorCount = CountDoorsOnWall(WallSide.Left, bounds, doorPositions),
            });
            walls.Add(new WallCandidate
            {
                Side = WallSide.Right, Length = bounds.MaxZ - bounds.MinZ,
                IsExterior = touches.Right,
                WallCoordX = bounds.WallMaxX - plusZ - wallSurfaceOffset,
                AlongMin = bounds.MinZ, AlongMax = bounds.MaxZ, Yaw = 90f,
                DoorCount = CountDoorsOnWall(WallSide.Right, bounds, doorPositions),
            });
            walls.Add(new WallCandidate
            {
                Side = WallSide.Bottom, Length = bounds.MaxX - bounds.MinX,
                IsExterior = touches.Bottom,
                WallCoordZ = bounds.WallMinZ + plusZ + wallSurfaceOffset,
                AlongMin = bounds.MinX, AlongMax = bounds.MaxX, Yaw = 180f,
                DoorCount = CountDoorsOnWall(WallSide.Bottom, bounds, doorPositions),
            });
            walls.Add(new WallCandidate
            {
                Side = WallSide.Top, Length = bounds.MaxX - bounds.MinX,
                IsExterior = touches.Top,
                WallCoordZ = bounds.WallMaxZ - plusZ - wallSurfaceOffset,
                AlongMin = bounds.MinX, AlongMax = bounds.MaxX, Yaw = 0f,
                DoorCount = CountDoorsOnWall(WallSide.Top, bounds, doorPositions),
            });

            // Sort: exterior first, then fewest doors, then longest.
            walls.Sort((a, b) =>
            {
                var extCmp = b.IsExterior.CompareTo(a.IsExterior);
                if (extCmp != 0) return extCmp;
                var doorCmp = a.DoorCount.CompareTo(b.DoorCount);
                if (doorCmp != 0) return doorCmp;
                return b.Length.CompareTo(a.Length);
            });

            return walls;
        }

        private static bool TryPickFromWallCandidates(
            List<WallCandidate> walls, in RoomWorldBounds bounds,
            System.Random random, out Vector3 anchorPos, out float anchorYaw)
        {
            const float cornerMargin = 0.3f;
            const int maxWallCandidates = 3;
            const int positionsPerWall = 5;

            var candidateCount = Mathf.Min(walls.Count, maxWallCandidates);
            ShuffleTopWalls(walls, candidateCount, random);

            for (var wi = 0; wi < candidateCount; wi++)
            {
                var wall = walls[wi];
                for (var attempt = 0; attempt < positionsPerWall; attempt++)
                {
                    var along = PickPositionAlongWall(wall.AlongMin, wall.AlongMax,
                        cornerMargin, random, attempt, positionsPerWall);

                    float ax = wall.Side is WallSide.Left or WallSide.Right
                        ? wall.WallCoordX : along;
                    float az = wall.Side is WallSide.Left or WallSide.Right
                        ? along : wall.WallCoordZ;

                    if (ax < bounds.MinX || ax > bounds.MaxX ||
                        az < bounds.MinZ || az > bounds.MaxZ)
                        continue;

                    anchorPos = new Vector3(ax, 0f, az);
                    anchorYaw = wall.Yaw;
                    return true;
                }
            }

            anchorPos = Vector3.zero;
            anchorYaw = 0f;
            return false;
        }

        /// <summary>
        ///     Counts how many doors lie on (or very close to) the given wall face.
        ///     Uses the unmargined wall positions for accurate door-on-wall detection.
        /// </summary>
        private static int CountDoorsOnWall(
            WallSide side, in RoomWorldBounds bounds, List<Vector3> doorPositions)
        {
            const float threshold = 0.6f;

            if (doorPositions == null || doorPositions.Count == 0)
                return 0;

            var count = 0;
            foreach (var door in doorPositions)
            {
                var onWall = side switch
                {
                    WallSide.Left => Mathf.Abs(door.x - bounds.WallMinX) < threshold,
                    WallSide.Right => Mathf.Abs(door.x - bounds.WallMaxX) < threshold,
                    WallSide.Bottom => Mathf.Abs(door.z - bounds.WallMinZ) < threshold,
                    WallSide.Top => Mathf.Abs(door.z - bounds.WallMaxZ) < threshold,
                    _ => false,
                };
                if (onWall) count++;
            }
            return count;
        }

        /// <summary>
        ///     Picks a position along a wall that tends toward corners rather than
        ///     exact center. Early attempts go to the edges (corners); later attempts
        ///     fill in toward the center as a fallback.
        /// </summary>
        private static float PickPositionAlongWall(
            float alongMin, float alongMax, float cornerMargin,
            System.Random random, int attempt, int totalAttempts)
        {
            var span = alongMax - alongMin;
            if (span <= cornerMargin * 2f)
                return (alongMin + alongMax) * 0.5f;

            var usableMin = alongMin + cornerMargin;
            var usableMax = alongMax - cornerMargin;

            // First half of attempts: bias toward corners (both ends).
            if (attempt < totalAttempts / 2)
            {
                // Pick left corner or right corner with equal probability.
                var useLeftCorner = random.Next(2) == 0;
                // Corner zone: first 35% of usable range.
                var cornerRange = (usableMax - usableMin) * 0.35f;
                if (useLeftCorner)
                    return usableMin + (float)random.NextDouble() * cornerRange;
                else
                    return usableMax - (float)random.NextDouble() * cornerRange;
            }

            // Second half: anywhere in the usable range.
            return usableMin + (float)random.NextDouble() * (usableMax - usableMin);
        }

        /// <summary>
        ///     Fisher-Yates shuffle on the first N wall candidates so repeated calls
        ///     try different walls.
        /// </summary>
        private static void ShuffleTopWalls(List<WallCandidate> walls, int count, System.Random random)
        {
            for (var i = count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (walls[i], walls[j]) = (walls[j], walls[i]);
            }
        }

        private struct WallCandidate
        {
            public WallSide Side;
            public float Length;
            public bool IsExterior;
            public float WallCoordX, WallCoordZ;
            public float AlongMin, AlongMax;
            public float Yaw;
            public int DoorCount;
        }

        public static bool TryPickCentered(
            in RoomWorldBounds bounds,
            System.Random random,
            out Vector3 anchorPos,
            out float anchorYaw)
        {
            var cx = (bounds.MinX + bounds.MaxX) * 0.5f;
            var cz = (bounds.MinZ + bounds.MaxZ) * 0.5f;
            anchorPos = new Vector3(cx, 0f, cz);

            var dirs = new[] { 0f, 90f, 180f, 270f };
            anchorYaw = dirs[random.Next(dirs.Length)];
            return true;
        }

        internal struct PlacedFootprint
        {
            public Vector2 pos;
            public float radius;
        }

        public static bool HasOverlap(
            Vector2 candidate, float candidateRadius, List<PlacedFootprint> placed)
        {
            if (candidateRadius <= 0f || placed.Count == 0)
                return false;

            foreach (var fp in placed)
            {
                var combined = candidateRadius + fp.radius + OverlapSpacing;
                var dx = candidate.x - fp.pos.x;
                var dz = candidate.y - fp.pos.y;
                if (dx * dx + dz * dz < combined * combined)
                    return true;
            }

            return false;
        }

        public static void RecordFootprint(
            Vector2 pos, float radius, List<PlacedFootprint> placed)
        {
            if (radius > 0f)
                placed.Add(new PlacedFootprint { pos = pos, radius = radius });
        }
    }
}
#endif
