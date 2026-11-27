#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Interiors;
using Zombera.World.City;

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
    ///     other, and converted back on the way out. None of that arithmetic lives here any more: it is
    ///     <see cref="RoomScan" />'s and <see cref="RoomPropPlacementTool" />'s, and this file only decides
    ///     WHICH rooms get dressed and by WHICH palette.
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

        /// <summary>
        ///     Dresses every room whose type has a palette, and marks those rooms as taken.
        /// </summary>
        /// <returns>How many props were instantiated.</returns>
        /// <remarks>
        ///     <para>
        ///     THE GENERATOR AND THE PLACEMENT PANEL RUN THE SAME CODE, NOT TWO IMPLEMENTATIONS OF IT.
        ///     The rooms are read with <see cref="RoomScan.FindRooms" /> and each one is dressed through
        ///     <see cref="RoomPropPlacementTool.Place" /> — the panel's own candidate builder and its own entry
        ///     point. The branch on <c>palette.fittedRun</c> lives inside <c>Place</c> and is deliberately not
        ///     repeated here.
        ///     </para>
        ///     <para>
        ///     IT USED TO BE A PARALLEL IMPLEMENTATION, and every field it restated was a chance to drift.
        ///     Measured against the panel it had drifted seven ways at once:
        ///     <list type="bullet">
        ///     <item><description>it planned against the volume's BOUNDS, not the measured wall faces, so a
        ///     kitchen stood up to a decimetre inside the plaster on every wall that is not flush;</description></item>
        ///     <item><description>it never called <c>ApplyBedroomArchetype</c>, so a generated building had NO
        ///     main bedroom and every bedroom drew its bed from all fifty — a cot in the master was the
        ///     documented symptom of exactly that rule being absent;</description></item>
        ///     <item><description>it never spawned CHILD props, so no vanity had a basin and no seat had a
        ///     cushion;</description></item>
        ///     <item><description>it resolved prefabs by NAME across the whole project rather than by GUID and
        ///     source folder, which is ambiguous for a prop that exists in two sets;</description></item>
        ///     <item><description>it built its door-wall mask at <c>palette.doorBand</c> where the panel uses
        ///     <c>DoorWallTolerance</c>;</description></item>
        ///     <item><description>it collected openings by walking the generator's own plan lists rather than
        ///     the built geometry, at a different band and without the panel's de-duplication;</description></item>
        ///     <item><description>it added the floor origin a SECOND time, which <c>RoomVolume</c> had already
        ///     applied — see <c>PlaceRoomVolume</c>, whose bounds carry <c>ctx.OriginOffset</c>. On a
        ///     multi-storey building that offset every scatter prop by a whole storey.</description></item>
        ///     </list>
        ///     </para>
        ///     <para>
        ///     THE ROOMS COME FROM <c>RoomScan</c> FOR THE SAME REASON. That is what yields ONE candidate per
        ///     room — grouped by name and floor, keeping the LARGEST rectangle — where walking
        ///     <c>context.RoomVolumes</c> dressed every rectangle of an L-shaped room separately and so
        ///     invented a room that does not exist. It is also what applies <see cref="RoomWallProbe" /> and
        ///     <see cref="RoomFloorProbe" />, so a generated room and a staged one are described by identical
        ///     rectangles.
        ///     </para>
        ///     <para>
        ///     THE PALETTE'S OWN <c>avoidDoorWalls</c> IS STILL HONOURED, through <c>BuildRequest</c>. The
        ///     panel's extra checkbox is a per-session override persisted in EditorPrefs; a batch generator has
        ///     no session to override, and inventing one here would make a generated building depend on which
        ///     box was last ticked by hand.
        ///     </para>
        /// </remarks>
        private static int PlacePaletteRooms(
            GenerationContext context, Transform root, HashSet<string> dressedRooms)
        {
            if (context.RoomVolumes == null || context.RoomVolumes.Count == 0)
                return 0;

            LoadPalettes();
            if (_paletteByRoomType.Count == 0)
                return 0;

            // ONE SESSION FOR THE WHOLE BUILDING, which is what the panel has: the bedroom archetype asks which
            // bedroom is the LARGEST, and that is a question about every room in the building rather than about
            // the one being dressed. A per-room session answers it "none", and every bedroom then comes out a
            // child's room.
            var session = new RoomPropPlacementTool.Session { Root = root.gameObject };
            session.Rooms.AddRange(RoomScan.FindRooms(root.gameObject, CellSize));

            var made = 0;
            for (var i = 0; i < session.Rooms.Count; i++)
            {
                var candidate = session.Rooms[i];
                if (candidate == null || string.IsNullOrEmpty(candidate.RoomName))
                    continue;

                // THE SAME KEY THE SCATTER WALK USES, DERIVED THE SAME WAY: the centre of the room's ACTUAL
                // cells in the ownership grid. Not the volume's own centre — for a room whose cells are not a
                // rectangle the volume is only its largest part, and not the RoomRegion's rectangle either,
                // which is the planner's unreconciled intent. All three disagree; only the grid is the truth
                // both paths can see.
                var key = DressedRoomKey(context, candidate);

                if (dressedRooms.Contains(key))
                    continue;

                if (TryPlaceCommercialRoom(context, session, candidate, key, out var commercial))
                {
                    made += commercial.Placed;
                    dressedRooms.Add(key);
                    if (!commercial.Ok)
                        Debug.LogWarning($"[RoomProps] {candidate.Label} left EMPTY: {commercial.Reason}.");
                    continue;
                }

                if (UsesWarehouseProgram(context.ActiveTemplate) &&
                    WarehouseRoomLeftEmpty(candidate.RoomName)) // warehouse dispatch
                {
                    dressedRooms.Add(key);
                    continue;
                }

                if (context.BuildingCategory == CityDistrictType.Residential &&
                    string.Equals(candidate.RoomName, nameof(RoomType.Stairwell), System.StringComparison.OrdinalIgnoreCase))
                {
                    dressedRooms.Add(key);
                    continue;
                }

                var furnishingType = ResidentialFurnishingType(context, candidate.RoomName);
                if (!TryGetPalette(furnishingType, out var palette))
                    continue;
                if (context.BuildingCategory != CityDistrictType.Residential &&
                    IsNewResidentialPalette(palette.roomTypeName))
                    continue;

                var result = PlacePaletteRoom(context, session, candidate, palette, key);
                made += result.Placed;

                if (!result.Ok)
                    Debug.LogWarning($"[RoomProps] {candidate.Label} left EMPTY: {result.Reason}.");

                // MARKED DRESSED EVEN WHEN NOTHING STOOD UP, so the scatter does not then fill a room the
                // palette was asked to furnish and could not — the two systems would otherwise disagree about
                // which one owns the room, which is the defect dressedRooms exists to prevent.
                dressedRooms.Add(key);
            }

            if (made > 0)
                Debug.Log($"[RoomProps] Palette placer dressed {made} prop(s) across the building.");

            return made;
        }

        private static RoomPropPlacementTool.PlacementResult PlacePaletteRoom(
            GenerationContext context, RoomPropPlacementTool.Session session, RoomScan.RoomCandidate room,
            RoomPropPalette palette, string key)
        {
            var isFireStation = UsesFireStationProgram(context.ActiveTemplate);
            if (TryPlaceResidentialFloorClutter(context, session, room, palette, key, out var result))
                return result;

            if (RoomPropPlacementTool.UsesFurnitureAccess(room.RoomName) &&
                !(isFireStation && string.Equals(room.RoomName, nameof(RoomType.Workshop),
                    System.StringComparison.OrdinalIgnoreCase)))
            {
                // Dining and Workshop already consumed a palette draw before access checks were added.
                var existingPalette = string.Equals(room.RoomName, nameof(RoomType.Dining),
                                          System.StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(room.RoomName, nameof(RoomType.Workshop),
                                          System.StringComparison.OrdinalIgnoreCase);
                var seed = existingPalette
                    ? context.Random.RangeExclusive(0, PaletteSeedRange)
                    : HouseRegenerationPolicy.SeedFor(key) ^ context.RandomSeed;
                return RoomPropPlacementTool.PlaceFurniture(session, room, palette, seed,
                    reserveAllDoorWalls: SchoolReservesDoorWalls(context.ActiveTemplate, room.RoomName));
            }

            var legacySeed = context.Random.RangeExclusive(0, PaletteSeedRange);
            return RoomPropPlacementTool.PlaceWithResidentialClutter(session, room, palette, false, legacySeed,
                isFireStation: isFireStation,
                reserveAllDoorWalls: SchoolReservesDoorWalls(context.ActiveTemplate, room.RoomName));
        }

        private static bool IsNewResidentialPalette(string roomType) =>
            roomType == nameof(RoomType.Entry) ||
            roomType is nameof(RoomType.Garage) or nameof(RoomType.Storage);

        private static string ResidentialFurnishingType(GenerationContext context, string roomType)
        {
            if (context.BuildingCategory != CityDistrictType.Residential)
                return roomType;

            // The residential shell already supplies utility and storage volumes. Select a use
            // without changing the room's identity, dimensions, or adjacency.
            return roomType switch
            {
                nameof(RoomType.Utility) when RoomPropPlacer.PickIndex(context.RandomSeed, 2317, 2) == 0 =>
                    RoomPropPlacer.LaundryRoom,
                nameof(RoomType.Storage) when RoomPropPlacer.PickIndex(context.RandomSeed, 2318, 2) == 0 =>
                    RoomPropPlacer.PantryRoom,
                _ => roomType,
            };
        }

        private static bool TryPlaceResidentialFloorClutter(
            GenerationContext context, RoomPropPlacementTool.Session session, RoomScan.RoomCandidate room,
            RoomPropPalette palette, string key, out RoomPropPlacementTool.PlacementResult result)
        {
            result = default;
            if (context.BuildingCategory != CityDistrictType.Residential)
                return false;

            var tidiness = RoomPropPlacer.TidinessFor(context.RandomSeed);
            var furnishingType = palette.roomTypeName is RoomPropPlacer.LaundryRoom or RoomPropPlacer.PantryRoom
                ? palette.roomTypeName : room.RoomName;
            if (!RoomPropPlacer.AddsResidentialFloorClutter(furnishingType, tidiness))
                return false;

            var seed = IsNewResidentialPalette(room.RoomName) || furnishingType == RoomPropPlacer.LaundryRoom
                ? HouseRegenerationPolicy.SeedFor(key) ^ context.RandomSeed
                : context.Random.RangeExclusive(0, PaletteSeedRange);
            result = RoomPropPlacementTool.PlaceWithFloorClutter(session, room, palette, false, seed,
                tidiness, SchoolReservesDoorWalls(context.ActiveTemplate, room.RoomName));
            return true;
        }

        /// <summary>
        ///     The key a dressed room is registered under, taken from the room's cells in the ownership grid.
        /// </summary>
        /// <remarks>
        ///     THE PALETTE PASS FILES A VOLUME; THE SCATTER WALKS A REGION; NEITHER IS THE ROOM. The volume is
        ///     the largest rectangle of the room's cells, and the region is the rectangle the planner intended
        ///     before contested cells were handed to their first claimant. MEASURED on one bathroom: the region
        ///     claimed x[4..5] z[1..2] while the volume covers x[4..4] z[0..1], whole cells apart on both axes.
        ///     This finds the room INDEX behind the volume by reading the grid at the volume's own centre —
        ///     which is inside a cell that room owns — and then keys on the cell bounds, exactly as
        ///     <c>IsAlreadyDressed</c> does.
        /// </remarks>
        /// <returns>The cell-derived key, or the volume-centre key when the grid cannot answer.</returns>
        private static string DressedRoomKey(GenerationContext context, RoomScan.RoomCandidate candidate)
        {
            var volume = candidate.Volume;
            var level = volume?.floorIndex ?? 0;
            var plans = context.Plan?.FloorRoomPlans;

            if (volume != null && plans != null && level >= 0 && level < plans.Count)
            {
                var plan = plans[level];
                var origin = GetFloorOriginOffset(context, level);
                var centreOfVolume = (volume.boundsMin + volume.boundsMax) * 0.5f;

                var index = RoomIndexAtCell(plan.RoomAt, plan.FloorPlanWidth, plan.FloorPlanDepth,
                    centreOfVolume - origin);

                if (index >= 0 && index < plan.Rooms.Count)
                {
                    var name = CommercialTypeName(context, plan.Rooms[index].RoomType) ?? candidate.RoomName;
                    return RoomKey(name, level,
                        RoomCentreOfCells(plan.RoomAt, plan.FloorPlanWidth, plan.FloorPlanDepth, index) + origin);
                }
            }

            return RoomKey(candidate.RoomName, level, RoomCentreOf(volume));
        }

        /// <summary>Resolves a room's palette, borrowing its fallback type's palette when it has none.</summary>
        private static bool TryGetPalette(string roomName, out RoomPropPalette palette)
        {
            palette = null;

            // A lift shaft takes no palette at all, even by the fallback route.
            if (string.Equals(roomName, nameof(RoomType.LiftShaft), System.StringComparison.OrdinalIgnoreCase))
                return false;

            if (_paletteByRoomType.TryGetValue(roomName, out palette))
                return true;

            if (!s_RoomTypeByName.TryGetValue(roomName, out var type))
                return false;

            var fallback = HospitalPropFallback(type).ToString();
            return (!RoomPropPlacementTool.UsesFurnitureAccess(fallback) ||
                    fallback == nameof(RoomType.Dining) || fallback == nameof(RoomType.Workshop))
                   && _paletteByRoomType.TryGetValue(fallback, out palette);
        }

        private static bool HasCheckedResidentialPalette(RoomType roomType)
        {
            if (_paletteByRoomType.Count == 0)
                LoadPalettes();
            return TryGetPalette(roomType.ToString(), out _);
        }

        /// <summary>Loads every palette once and indexes it by the room type it names.</summary>
        private static void LoadPalettes()
        {
            _paletteByRoomType.Clear();

            var guids = AssetDatabase.FindAssets("t:RoomPropPalette");
            System.Array.Sort(guids, System.StringComparer.Ordinal);
            foreach (var guid in guids)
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
    }
}
#endif

