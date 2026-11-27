#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Places hand-authored <see cref="RoomLayoutSet"/> arrangements into generated rooms.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     This is a PARTIAL of the generator rather than a standalone class because it has to reuse the
    ///     generator's own door geometry and its seeded <c>context.Random</c>. A second copy of the
    ///     doorway walk would be free to disagree with the doorways the walls actually ship, which is the
    ///     exact class of defect already recorded against the doorway clearance radius.
    ///     </para>
    ///     <para>
    ///     A room that receives a layout here is NOT also filled by the prop-scatter path in
    ///     <c>PlaceInteriorProps</c>, so the two systems can never dress the same room twice. Rooms the
    ///     layout path declines (non-square footprint, no fitting layout) fall through to scatter rather
    ///     than being left bare.
    ///     </para>
    /// </remarks>
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     Reused across rooms so candidate collection allocates its list once per generation rather
        ///     than once per room. Reset before every use; never held across a call boundary.
        /// </summary>
        private static readonly List<RoomLayoutSet> _layoutScratch = new(8);

        /// <summary>
        ///     Dresses every room of the given type, preferring an AUTHORED layout, then falling back to
        ///     PACKING measured modules, and otherwise leaving the room bare.
        /// </summary>
        /// <returns>The number of rooms that received furniture. Zero means the caller should fall back.</returns>
        /// <remarks>
        ///     <para>
        ///     The two mechanisms cover different things and the order matters. An authored layout wins
        ///     because it is art-directed and fits its footprint exactly. The packer exists because the
        ///     generator produces room sizes no catalog can enumerate — measured bathrooms came out 3x6 m
        ///     and 6x6 m, never the 3x3 a square-cell assumption implies.
        ///     </para>
        ///     <para>
        ///     A room where neither applies is left EMPTY and reported. Walking into a bare bathroom is
        ///     obvious and diagnosable, where furniture that does not fit is a clipping bug that ships.
        ///     </para>
        ///     <para>
        ///     THE PACKER FALLBACK IS BATHROOM-ONLY, because the packer itself is: it is a catalogue of
        ///     bathroom fixtures placed along a wall run. A kitchen is dressed by an authored layout or by
        ///     the scatter path — never by the bathroom packer, which would put a toilet in it.
        ///     </para>
        /// </remarks>
        private static int PlaceRoomLayouts(
            GenerationContext context, Transform root, RoomType roomType, HashSet<string> dressedRooms)
        {
            if (context == null || root == null)
                return 0;

            if ((context.BuildingCategory == Zombera.World.City.CityDistrictType.Residential ||
                 DedicatedStore(context.ActiveTemplate) != null) &&
                HasCheckedResidentialPalette(roomType))
                return 0;

            var layoutSets = context.Settings?.RoomSettings?.LayoutSets;
            if (layoutSets == null || layoutSets.Length == 0)
                return 0;

            var authored = StampAuthoredLayouts(context, root, roomType, layoutSets, dressedRooms);
            if (authored > 0)
                return authored;

            if (roomType != RoomType.Bathroom)
                return 0;

            return PackRoomFixtures(context, root, roomType);
        }

        /// <summary>
        ///     True when the layout tree holds an authored arrangement for this room type, so the caller
        ///     knows a room of that type is worth trying before reaching for the scatter path.
        /// </summary>
        /// <remarks>
        ///     Keyed on the layout tree rather than on a list of room types in code: adding
        ///     <c>Prop_Placement/Kitchen/…</c> prefabs then running <c>RoomLayoutSetup.Wire()</c> is what
        ///     switches the kitchen path on, with no edit here. The room's TYPE comes from its own folder
        ///     name, which is the same rule <see cref="RoomLayoutSetup.RoomTypeOf"/> applies when it wires
        ///     the list.
        /// </remarks>
        private static bool HasAuthoredLayouts(RoomLayoutSet[] layoutSets, RoomType roomType)
        {
            if (layoutSets == null || layoutSets.Length == 0)
                return false;

            var typeName = Zombera.Data.RoomFloorSkinConfig.RoomTypeNameFromIndex((int)roomType);
            if (string.IsNullOrEmpty(typeName))
                return false;

            for (var i = 0; i < layoutSets.Length; i++)
            {
                var set = layoutSets[i];
                if (set == null)
                    continue;

                var path = UnityEditor.AssetDatabase.GetAssetPath(set);
                if (RoomLayoutSetup.RoomTypeOf(path) == typeName)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Stamps hand-authored layouts into rooms whose footprint one matches, each under its own room
        ///     folder in the shared hierarchy.
        /// </summary>
        private static int StampAuthoredLayouts(
            GenerationContext context, Transform root, RoomType roomType, RoomLayoutSet[] layoutSets,
            HashSet<string> dressedRooms)
        {
            var placements = CollectLayoutPlacements(context, layoutSets, roomType);
            if (placements.Count == 0)
                return 0;

            var typeName = Zombera.Data.RoomFloorSkinConfig.RoomTypeNameFromIndex((int)roomType);
            var placed = 0;

            for (var i = 0; i < placements.Count; i++)
            {
                // Resolved per room, so two bathrooms in one building do not share a folder. The centre comes
                // from the same volume the room rectangle was read from.
                var folder = RoomObjectHierarchy.EnsureRoomFolder(
                    root, typeName, placements[i].FloorIndex, placements[i].RoomCentre);

                if (folder == null)
                    continue;

                if (!StampLayout(context, folder, placements[i]))
                    continue;

                placed++;

                // Recorded so the scatter path can leave this room alone. Keyed on the same identifying
                // fields the scatter walk has to hand, so the two cannot disagree about which room it is.
                dressedRooms?.Add(RoomKey(typeName, placements[i].FloorIndex, placements[i].RoomCentre));
            }

            if (placed == 0)
                return 0;

            Debug.Log($"[RoomLayouts] Stamped authored layouts into {placed} {roomType} room(s).");
            return placed;
        }

        /// <summary>
        ///     The identity of one room instance, shared by the two furnishing paths.
        /// </summary>
        /// <remarks>
        ///     Derived from the room's own volume — type, floor and rounded centre X — which is exactly what
        ///     <see cref="RoomObjectHierarchy.RoomFolderName"/> keys on. Reading the identity off the folder
        ///     name instead would tie the check to a string built for humans.
        /// </remarks>
        private static string RoomKey(string typeName, int floorIndex, Vector3 roomCentre) =>
            RoomObjectHierarchy.RoomFolderName(typeName, floorIndex, roomCentre);

        /// <summary>
        ///     Finds every <see cref="RoomVolume"/> of the requested type that is square enough to rotate a
        ///     layout into, and pre-picks a fitting layout for each.
        /// </summary>
        /// <remarks>
        ///     Keyed on <see cref="RoomVolume"/> rather than on <c>RoomRegion</c> because a room is emitted
        ///     as ONE volume per cell RECTANGLE, and for an L-shaped room those rectangles are the only
        ///     description of the floor it truly owns. <c>RoomRegion</c> keeps the planner's unreconciled
        ///     intent and can describe cells another room actually won.
        /// </remarks>
        private static List<LayoutPlacement> CollectLayoutPlacements(
            GenerationContext context, RoomLayoutSet[] layoutSets, RoomType roomType)
        {
            var found = new List<LayoutPlacement>(4);
            var typeName = Zombera.Data.RoomFloorSkinConfig.RoomTypeNameFromIndex((int)roomType);
            if (string.IsNullOrEmpty(typeName))
                return found;

            var volumes = context.RoomVolumes;
            if (volumes == null || volumes.Count == 0)
                return found;

            for (var i = 0; i < volumes.Count; i++)
            {
                var volume = volumes[i];
                if (volume == null ||
                    !string.Equals(volume.roomName, typeName, System.StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!RoomLayoutFitter.TryResolveRoomRect(volume, out var interior, out var floorY))
                    continue;

                // An authored layout is seated on the room's FLOOR, so it needs the same measured surface the
                // packed fixtures get — otherwise the two paths would dress the same room at two heights.
                floorY = RoomFloorProbe.ResolveFloorY(volume.transform.root, interior, floorY, out _);

                // Rectangular rooms are NOT rejected here. A layout whose authored cell footprint matches
                // the room exactly is placed unrotated, which is how the common 1x2-cell (3x6 m) bathroom
                // gets dressed at all — it is the single most frequent shape the generator produces.
                // Only a footprint that fits by ROTATION has to be square.
                RoomLayoutFitter.CollectFittingLayouts(layoutSets, interior, CellSize, _layoutScratch);
                RoomLayoutFitter.KeepLargestFootprint(_layoutScratch);
                if (_layoutScratch.Count == 0)
                {
                    Debug.Log($"[RoomLayouts] Room '{volume.roomName}' L{volume.floorIndex} " +
                              $"({interior.width:F1}x{interior.height:F1} m) has no fitting layout.");
                    continue;
                }

                var pick = context.Random.RangeExclusive(0, _layoutScratch.Count);
                found.Add(new LayoutPlacement(
                    interior, floorY, volume.floorIndex, RoomCentreOf(volume), _layoutScratch[pick]));
            }

            _layoutScratch.Clear();
            return found;
        }

        /// <summary>
        ///     Instantiates one layout into one room rectangle, rotated onto the room's doorway wall.
        /// </summary>
        private static bool StampLayout(
            GenerationContext context, Transform container, in LayoutPlacement placement)
        {
            var set = placement.Layout;
            if (set == null)
                return false;

            var doorways = CollectInteriorDoorwaysFor(context, placement.FloorIndex);
            if (!RoomLayoutFitter.TryResolveDoorWall(
                    placement.Interior, placement.FloorY, doorways, out var doorWall))
            {
                Debug.LogWarning($"[RoomLayouts] '{set.name}' skipped: no interior doorway lies on the " +
                                 "room's walls, so there is no wall to orient against.");
                return false;
            }

            var yaw = set.seatOppositeDoorWall
                ? RoomLayoutFitter.ResolveStampYawOppositeDoorWall(set.authoredDoorWall, doorWall)
                : RoomLayoutFitter.ResolveStampYaw(set.authoredDoorWall, doorWall);
            RoomLayoutFitter.ResolveStampPose(placement.Interior, placement.FloorY, yaw,
                out var localPosition, out var localRotation);

            // The container is a direct child of the building root at the origin with identity rotation,
            // so its local space IS the building's local space that RoomVolume is authored in.
            var worldPosition = container.TransformPoint(localPosition);
            var worldRotation = container.rotation * localRotation;

            var instance = Object.Instantiate(set.gameObject, worldPosition, worldRotation, container);
            instance.name = $"{set.name}_L{placement.FloorIndex}";

            Debug.Log($"[RoomLayouts] '{set.name}' ({set.variantLabel}) stamped into room L{placement.FloorIndex}: " +
                      $"yaw={yaw:F0} authoredDoorWall={set.authoredDoorWall} actualDoorWall={doorWall}" +
                      (set.seatOppositeDoorWall ? " seatedOpposite=true" : string.Empty) +
                      $" footprint={placement.Interior.width:F1}x{placement.Interior.height:F1} m.");
            return true;
        }

        /// <summary>
        ///     The interior doorway positions for one floor, in building-local space, using the generator's
        ///     own doorway geometry so the cleared volume and the shipped doorway cannot disagree.
        /// </summary>
        private static List<Vector3> CollectInteriorDoorwaysFor(GenerationContext context, int floorIndex)
        {
            var interior = new List<Vector3>(8);
            var originOffset = GetFloorOriginOffset(context, floorIndex);

            foreach (var floorPlan in context.Plan.FloorRoomPlans)
            {
                if (floorPlan.Level != floorIndex)
                    continue;

                foreach (var wall in floorPlan.InteriorWalls)
                {
                    if (!wall.IsDoorway)
                        continue;

                    // Interior wall positions are authored WITHOUT the floor offset, while room bounds
                    // already carry it.
                    interior.Add(wall.Segment.Position + originOffset);
                }
            }

            return interior;
        }

        /// <summary>
        ///     The openings that belong to ONE room: those lying on or just outside its own walls.
        /// </summary>
        /// <param name="openings">Every opening on the floor, in building-local space.</param>
        /// <param name="interior">The room's interior rectangle, in the same frame.</param>
        /// <remarks>
        ///     <para>
        ///     SCOPING BY PROXIMITY, because an opening's own geometry does not record which room it serves.
        ///     A doorway is a gap in a wall, and a wall is shared by the two rooms on either side, so
        ///     membership has to be decided by where the opening sits.
        ///     </para>
        ///     <para>
        ///     THE BAND IS DELIBERATELY LOPSIDED INWARD. An opening slightly INSIDE the rectangle genuinely
        ///     intrudes on the floor and must be avoided; one slightly outside is in the wall thickness and
        ///     serves this room through it. Both are included, which is what
        ///     <see cref="OpeningBand"/> covers.
        ///     </para>
        /// </remarks>
        private static List<Vector3> OpeningsNear(List<Vector3> openings, in Rect interior)
        {
            var local = new List<Vector3>(openings.Count);

            for (var i = 0; i < openings.Count; i++)
            {
                var p = openings[i];
                if (p.x < interior.xMin - OpeningBand || p.x > interior.xMax + OpeningBand)
                    continue;
                if (p.z < interior.yMin - OpeningBand || p.z > interior.yMax + OpeningBand)
                    continue;

                local.Add(p);
            }

            return local;
        }

        /// <summary>
        ///     How far outside a room's rectangle an opening may sit and still be counted as the room's. A
        ///     kit wall is one cell thick at most, so half a metre covers a doorway set inside the wall.
        /// </summary>
        private const float OpeningBand = 0.5f;

    }
}
#endif
