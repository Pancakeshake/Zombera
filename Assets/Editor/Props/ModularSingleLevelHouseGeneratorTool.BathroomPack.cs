// Legacy measured bathroom fixture fallback.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     Upper bound for a per-room placement seed. Any positive range works; this one keeps the value
        ///     readable in a log line and well inside the arithmetic a range-exclusive draw expects.
        /// </summary>
        private const int RoomSeedRange = 1 << 16;

        /// <summary>
        ///     Dresses rooms no authored layout covers by packing measured fixture modules along a wall run.
        /// </summary>
        /// <remarks>
        ///     This is the path that makes room SIZE stop being a hand-authoring problem: modules are placed
        ///     from their measured extents onto whichever wall the door does not use, so a 3x6 m and a 6x6 m
        ///     bathroom both come out furnished from the same small catalog.
        /// </remarks>
        private static int PackRoomFixtures(GenerationContext context, Transform root, RoomType roomType)
        {
            var volumes = context.RoomVolumes;
            if (volumes == null || volumes.Count == 0)
                return 0;

            var typeName = Zombera.Data.RoomFloorSkinConfig.RoomTypeNameFromIndex((int)roomType);
            if (string.IsNullOrEmpty(typeName))
                return 0;

            // Reuse the scatter path's own clearance so the packer and the config cannot disagree about
            // how much room a doorway needs.
            var doorBand = context.Settings?.RoomSettings?.PropConfig?.interiorDoorClearanceRadius ?? 2f;

            var placements = new List<RoomPropPlacement>(8);
            var doorways = new List<RoomDoorway>(8);
            var windows = new List<RoomWindow>(8);
            var rooms = new List<PackTarget>(4);

            // The cache is static so a bulk generation loads each fixture once, and cleared here so a later
            // run cannot hold a reference to a prefab that has since been reimported or deleted.
            _fixtureCache.Clear();

            // Wall clutter has to stay off a window even though floor fixtures may sit under one. This is the
            // half-width of that keep-clear zone.
            const float windowBand = 0.7f;

            for (var i = 0; i < volumes.Count; i++)
            {
                var volume = volumes[i];
                if (volume == null ||
                    !string.Equals(volume.roomName, typeName, System.StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!RoomLayoutFitter.TryResolveRoomRect(volume, out var interior, out var floorY))
                    continue;

                // The floor the props will stand on. The volume's plane is not it — see RoomFloorProbe.
                floorY = RoomFloorProbe.ResolveFloorY(root, interior, floorY, out _);

                // SCOPED TO THIS ROOM. Taking every doorway on the floor gave each room its neighbours'
                // openings as obstacles, so a bathroom was avoiding a bedroom's door two cells away — and,
                // worse, sometimes choosing its packing wall from that phantom constraint.
                doorways.Clear();
                foreach (var d in OpeningsNear(
                             CollectInteriorDoorwaysFor(context, volume.floorIndex), interior))
                    doorways.Add(new RoomDoorway(new Vector2(d.x, d.z)));

                windows.Clear();
                foreach (var w in OpeningsNear(
                             CollectWindowsFor(context, volume.floorIndex), interior))
                    windows.Add(new RoomWindow(new Vector2(w.x, w.z)));

                // A SEED PER ROOM, drawn from the building's own random stream so one building seed still
                // reproduces one building. THIS IS THE WHOLE OF THE VARIETY between two rooms of the same
                // size: the placer's randomisation was implemented and verified, but nothing in this path
                // ever set the seed, so it never ran and two same-size bathrooms came out byte-identical.
                var seed = context.Random.RangeExclusive(0, RoomSeedRange);

                if (!BathroomPacker.TryPack(interior, doorways, doorBand, windows, windowBand,
                        BathroomModuleCatalog.All, placements, out var reason, seed))
                {
                    Debug.LogWarning($"[RoomLayouts] Room '{volume.roomName}' L{volume.floorIndex} " +
                                     $"({interior.width:F1}x{interior.height:F1} m) left EMPTY: {reason}.");
                    continue;
                }

                rooms.Add(new PackTarget(
                    volume.floorIndex, floorY, RoomCentreOf(volume),
                    new List<RoomPropPlacement>(placements)));
            }

            if (rooms.Count == 0)
                return 0;

            var placed = 0;
            foreach (var room in rooms)
                placed += InstantiatePackedRoom(context, root, room, typeName);

            if (placed > 0)
                Debug.Log($"[RoomLayouts] Packed {placed} fixture(s) into {rooms.Count} {roomType} room(s).");

            return placed;
        }

        /// <summary>
        ///     The centre of a room's floor, in the building's local space.
        /// </summary>
        /// <remarks>
        ///     Shared with <see cref="RoomObjectHierarchy.EnsureRoomFolder"/>, which places the room's
        ///     furniture folder here so every fixture's local position reads as room-centred. Deriving this
        ///     twice — once for the name and once for the position — is what would let a folder and its
        ///     contents disagree about which room they describe.
        /// </remarks>
        private static Vector3 RoomCentreOf(RoomVolume volume) =>
            volume == null ? Vector3.zero : (volume.boundsMin + volume.boundsMax) * 0.5f;

        /// <summary>
        ///     Instantiates one packed room's fixtures under its own room folder, returning how many were
        ///     created.
        /// </summary>
        /// <remarks>
        ///     The furniture is parented to <c>RoomLayouts/&lt;RoomType&gt;/&lt;RoomInstance&gt;</c> rather
        ///     than hanging off one flat container — see <see cref="RoomObjectHierarchy"/>. The folder is
        ///     resolved per room so a building with two bathrooms keeps their fixtures apart.
        /// </remarks>
        private static int InstantiatePackedRoom(
            GenerationContext context, Transform root, in PackTarget room, string typeName)
        {
            var origin = GetFloorOriginOffset(context, room.FloorIndex);
            var container = RoomObjectHierarchy.EnsureRoomFolder(
                root, typeName, room.FloorIndex, room.RoomCentre);

            if (container == null)
                return 0;

            var made = 0;

            foreach (var p in room.Placements)
            {
                var prefab = LoadBathroomFixture(p.Prefab);
                if (prefab == null)
                {
                    Debug.LogWarning($"[RoomLayouts] Missing fixture prefab '{p.Prefab}'.");
                    continue;
                }

                var local = new Vector3(p.Pivot.x, room.FloorY + p.Pivot.y, p.Pivot.z) + origin;
                var world = container.TransformPoint(local);
                var rotation = container.rotation * Quaternion.Euler(0f, p.Yaw, 0f);

                var instance = UnityEngine.Object.Instantiate(prefab, world, rotation, container);
                instance.name = $"{p.Prefab}_{typeName}_L{room.FloorIndex}";
                made++;

                // A vanity takes its basin ON TOP at the basin's own authored height, which is what makes
                // that height correct rather than floating.
                if (BathroomModuleCatalog.TryGetBasinFor(p.Prefab, out var basin, out var basinHeight))
                {
                    var basinPrefab = LoadBathroomFixture(basin);
                    if (basinPrefab != null)
                    {
                        var basinLocal = new Vector3(p.Pivot.x, room.FloorY + basinHeight, p.Pivot.z) + origin;
                        var basinInstance = UnityEngine.Object.Instantiate(
                            basinPrefab, container.TransformPoint(basinLocal), rotation, container);
                        basinInstance.name = $"{basin}_{typeName}_L{room.FloorIndex}";
                        made++;
                    }
                }
            }

            return made;
        }

        /// <summary>Cached bathroom fixture prefabs, keyed by file name, so packing loads each one once.</summary>
        private static readonly Dictionary<string, GameObject> _fixtureCache = new();

        private static GameObject LoadBathroomFixture(string prefabName)
        {
            if (_fixtureCache.TryGetValue(prefabName, out var cached))
                return cached;

            var path = $"Assets/02_Shared/Prefabs/Props Library/Bathroom/{prefabName}.prefab";
            var loaded = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
            _fixtureCache[prefabName] = loaded;
            return loaded;
        }

        /// <summary>
        ///     The window positions for one floor, in building-local space.
        /// </summary>
        /// <remarks>
        ///     Read from the same <c>PerimeterWallPlans</c> the windows are actually built from, so the zone
        ///     reserved for a window and the window itself cannot disagree.
        /// </remarks>
        private static List<Vector3> CollectWindowsFor(GenerationContext context, int floorIndex)
        {
            var windows = new List<Vector3>(8);
            var originOffset = GetFloorOriginOffset(context, floorIndex);

            foreach (var wallPlan in context.Plan.PerimeterWallPlans)
            {
                if (wallPlan.Level != floorIndex)
                    continue;

                foreach (var seg in wallPlan.Segments)
                    if (seg.IsWindow)
                        windows.Add(seg.Segment.Position + originOffset);
            }

            return windows;
        }

        /// <summary>One room's packed fixtures, held until the whole building's rooms are planned.</summary>
        private readonly struct PackTarget
        {
            internal readonly int FloorIndex;
            internal readonly float FloorY;

            /// <summary>
            ///     The room volume's own min corner, used to name its folder in the hierarchy. Carried rather
            ///     than re-derived so the folder name and the room cannot disagree.
            /// </summary>
            internal readonly Vector3 RoomCentre;

            internal readonly List<RoomPropPlacement> Placements;

            internal PackTarget(int floorIndex, float floorY, Vector3 roomCentre,
                List<RoomPropPlacement> placements)
            {
                FloorIndex = floorIndex;
                FloorY = floorY;
                RoomCentre = roomCentre;
                Placements = placements;
            }
        }

        /// <summary>One room rectangle waiting for a layout, with the layout already chosen for it.</summary>
        private readonly struct LayoutPlacement
        {
            internal readonly Rect Interior;
            internal readonly float FloorY;
            internal readonly int FloorIndex;

            /// <summary>The room volume's own min corner, used to name its folder in the hierarchy.</summary>
            internal readonly Vector3 RoomCentre;

            internal readonly RoomLayoutSet Layout;

            internal LayoutPlacement(
                Rect interior, float floorY, int floorIndex, Vector3 roomCentre, RoomLayoutSet layout)
            {
                Interior = interior;
                FloorY = floorY;
                FloorIndex = floorIndex;
                RoomCentre = roomCentre;
                Layout = layout;
            }
        }
    }
}
#endif
