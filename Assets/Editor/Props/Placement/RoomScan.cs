#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Finds what a placement run needs to know about a building ALREADY in the scene: its rooms, and
    ///     the openings that furniture has to respect.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THE SCENE AND NOT THE PLANNER. At generation time the toolchain can ask
    ///     <c>ModularSingleLevelHouseGeneratorTool</c> for its doorway and window plans, and it does. This
    ///     tool instead runs against an arbitrary prefab someone dragged in, whose plans are long gone — so
    ///     it reads the shipped geometry, which is also the only description that cannot disagree with what
    ///     is actually visible.
    ///     </para>
    ///     <para>
    ///     ROOMS COME FROM <see cref="RoomVolume"/>, not from the transform hierarchy. A room is emitted as
    ///     ONE volume per cell RECTANGLE and those rectangles are the only record of the floor a room truly
    ///     owns, so a heuristic built on child names would disagree with the generator about every
    ///     L-shaped room.
    ///     </para>
    ///     <para>
    ///     ALL COORDINATES ARE BUILDING-LOCAL, the same frame <c>RoomVolume.boundsMin</c> is authored in.
    ///     <see cref="RoomCandidate.LocalOrigin"/> converts room-local space back to it, and the caller
    ///     applies the staged root's transform — so an instance staged away from the origin resolves
    ///     correctly instead of placing furniture at the world origin.
    ///     </para>
    ///     <para>
    ///     OPENINGS ARE DETECTED BY NAME, which is a deliberate trade. Door and window meshes are separate
    ///     kit pieces with no shared component, so the alternatives are a name rule the user can see and
    ///     adjust, or no avoidance at all. <see cref="Describe"/> reports what was found, so a room with an
    ///     undetected opening is diagnosable rather than mysterious.
    ///     </para>
    /// </remarks>
    public static class RoomScan
    {
        /// <summary>Parts of a GameObject's path that mark it as a doorway opening.</summary>
        private static readonly string[] s_OpeningTokens = { "door", "opening", "arch", "entry" };

        /// <summary>Parts of a GameObject's path that mark it as a window opening.</summary>
        private static readonly string[] s_WindowTokens = { "window", "glazing" };

        /// <summary>How far outside a room's walls an opening may sit and still belong to it.</summary>
        private const float OpeningBand = 0.75f;

        /// <summary>One room found in the scene, ready to place into.</summary>
        public sealed class RoomCandidate
        {
            /// <summary>The volume this room was read from, so the caller can ping it in the editor.</summary>
            public RoomVolume Volume;

            /// <summary>Room type name, e.g. "Bathroom".</summary>
            public string RoomName;

            /// <summary>
            ///     Room interior in BUILDING-LOCAL XZ, as <c>x = X</c> and <c>y = Z</c>, pulled in to the
            ///     MEASURED wall faces — so its edges are plaster, not the volume's bounds.
            /// </summary>
            public Rect Interior;

            /// <summary>
            ///     How far each wall's finished face sits inside the volume's bound, indexed by wall id
            ///     (-Z, +X, +Z, -X). All zero when no wall could be measured.
            /// </summary>
            public float[] WallInsets;

            /// <summary>Building-local Y of the room's floor.</summary>
            public float FloorY;

            /// <summary>Doorways in ROOM-LOCAL space, origin at the interior's (xMin, zMin) corner.</summary>
            public List<RoomDoorway> Doorways = new(4);

            /// <summary>Windows in ROOM-LOCAL space.</summary>
            public List<RoomWindow> Windows = new(4);

            /// <summary>Interior size in whole cells, rounded up — the key a saved layout is filed under.</summary>
            public int CellsX;
            public int CellsZ;

            /// <summary>Building-local position of the room-local origin, at floor height.</summary>
            public Vector3 LocalOrigin => new(Interior.xMin, FloorY, Interior.yMin);

            /// <summary>Display label, e.g. "Bathroom L0 (3.0 x 6.0 m)".</summary>
            public string Label =>
                $"{RoomName} L{Volume?.floorIndex ?? 0} ({Interior.width:F1} x {Interior.height:F1} m)";

            /// <summary>
            ///     Turns a room-local point into a world point, given the staged building root.
            /// </summary>
            public Vector3 ToWorld(Transform root, Vector3 roomLocal)
            {
                var buildingLocal = new Vector3(
                    Interior.xMin + roomLocal.x, FloorY + roomLocal.y, Interior.yMin + roomLocal.z);

                return root == null ? buildingLocal : root.TransformPoint(buildingLocal);
            }
        }

        /// <summary>
        ///     Every room in the given root, with its openings resolved.
        /// </summary>
        /// <param name="root">The staged building instance.</param>
        /// <param name="cellSize">Generator cell size, used to round a footprint up to whole cells.</param>
        public static List<RoomCandidate> FindRooms(GameObject root, float cellSize)
        {
            var rooms = new List<RoomCandidate>(8);
            if (root == null)
                return rooms;

            var volumes = root.GetComponentsInChildren<RoomVolume>(true);
            var unprobed = 0;
            var unwalled = 0;
            for (var i = 0; i < volumes.Length; i++)
            {
                var volume = volumes[i];
                if (volume == null)
                    continue;

                if (!RoomLayoutFitter.TryResolveRoomRect(volume, out var interior, out var floorY))
                    continue;

                // THE BOUNDS ARE A FLOOR PLAN, NOT THE FINISHED SURFACES. Two of the four walls in the 5x5
                // stand 0.1 m inside their bound (measured), so a prop seated off the bound is buried in the
                // plaster on those two walls and correct on the other two. Measuring first makes the rect the
                // placer receives mean what it says. See RoomWallProbe.
                var insets = new float[RoomWallProbe.WallCount];
                var authored = interior;
                interior = RoomWallProbe.ResolveInterior(root.transform, interior, floorY, insets,
                    out var wallsMeasured);
                if (wallsMeasured == 0)
                    unwalled++;

                // THE VISIBLE FLOOR, NOT THE VOLUME'S PLANE. A volume's plane can sit below the floor mesh
                // — measured 0.100 m below in the 5x5 — and props seated against it stand inside the floor.
                floorY = RoomFloorProbe.ResolveFloorY(root.transform, interior, floorY, out var columnsProbed);
                if (columnsProbed == 0)
                    unprobed++;

                var candidate = new RoomCandidate
                {
                    Volume = volume,
                    RoomName = volume.roomName,
                    Interior = interior,
                    WallInsets = wallsMeasured > 0 ? insets : null,
                    FloorY = floorY,

                    // FROM THE AUTHORED RECT, not the measured one. This is the key a saved layout is filed
                    // under, so a tenth of a metre of plaster must not move a room into a different cell count.
                    CellsX = Mathf.Max(1, Mathf.CeilToInt(authored.width / cellSize - 0.001f)),
                    CellsZ = Mathf.Max(1, Mathf.CeilToInt(authored.height / cellSize - 0.001f)),
                };

                CollectOpenings(root, candidate);
                rooms.Add(candidate);
            }

            // Said ONCE per scan rather than once per room: a scan reads every room in the building, and a
            // room with no floor collider under it cannot be measured at all.
            if (unprobed > 0)
                Debug.LogWarning($"[RoomScan] {unprobed} room(s) had no floor geometry under them, so props " +
                                 "will bottom on the volume's own floor plane and may sit inside the floor.");

            if (unwalled > 0)
                Debug.LogWarning($"[RoomScan] {unwalled} room(s) had no measurable wall geometry around them, " +
                                 "so props will seat against the volume's bounds and may sit inside a wall " +
                                 "whose face is inset from them.");

            return rooms;
        }

        /// <summary>
        ///     Finds the room a world point falls inside, preferring the smallest match so a room inside a
        ///     larger overlapping volume is not shadowed by it.
        /// </summary>
        public static RoomCandidate RoomAt(IReadOnlyList<RoomCandidate> rooms, Transform root, Vector3 world)
        {
            if (rooms == null)
                return null;

            RoomCandidate best = null;
            var bestArea = float.MaxValue;

            for (var i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                var corner = r.ToWorld(root, Vector3.zero);
                var rect = new Rect(corner.x, corner.z, r.Interior.width, r.Interior.height);

                if (!rect.Contains(new Vector2(world.x, world.z)))
                    continue;

                var area = rect.width * rect.height;
                if (area >= bestArea)
                    continue;

                best = r;
                bestArea = area;
            }

            return best;
        }

        /// <summary>
        ///     Records the doorway and window kit pieces near a room's walls, in the room's local space.
        /// </summary>
        private static void CollectOpenings(GameObject root, RoomCandidate room)
        {
            var localRect = room.Interior;
            var transforms = root.GetComponentsInChildren<Transform>(true);

            for (var i = 0; i < transforms.Length; i++)
            {
                var t = transforms[i];
                if (t == null || t == root.transform)
                    continue;

                var kind = ClassifyOpening(t);
                if (kind == OpeningKind.None)
                    continue;

                if (!TryGetBounds(t.gameObject, out var bounds))
                    continue;

                // Bounds are world-space; the volume's frame is building-local. The staged root is at the
                // origin in every normal use, so the two agree, and a root that is NOT at the origin still
                // resolves because the room's own transform is used rather than the world position.
                var local = root.transform.InverseTransformPoint(bounds.center);
                var point = new Vector2(local.x, local.z);

                if (!NearRoom(localRect, point, OpeningBand))
                    continue;

                var roomLocal = new Vector2(point.x - localRect.xMin, point.y - localRect.yMin);

                // ONE ENTRY PER OPENING, NOT ONE PER PART OF IT. A door kit is a frame, a leaf, a handle and a
                // threshold, and the path test above matches all of them, so a bedroom with TWO doors reported
                // TWELVE and called two of its four walls unusable on that basis. Everything downstream reads
                // these as openings — the door-wall mask, the keep-clear intervals, the bed's clearance — so the
                // count has to be a count of openings.
                if (kind == OpeningKind.Doorway)
                {
                    // AN ARCH IS AN OPENING METRES WIDE, AND ONE POINT DOES NOT RESERVE IT. AddOnce merges
                    // parts within OpeningMerge — right for a door kit, where a frame, a leaf, a handle and a
                    // threshold are all one hole in the wall — but an arch is built from TILES 1.5 m apart and
                    // the band the placer reserves downstream is only about 0.7 m. So a multi-tile arch left
                    // GAPS between its own points, and a fitted kitchen seated on a correct wall ran straight
                    // through one. An arch gets a ROW of points across its width instead of a single point.
                    if (IsArch(t))
                        AddArchAcross(room.Doorways, t, root.transform, localRect);
                    else
                        AddOnce(room.Doorways, roomLocal, d => d.Position);
                }
                else
                {
                    AddOnce(room.Windows, roomLocal, w => w.Position);
                }
            }
        }

        /// <summary>True when an opening is an arch rather than a door.</summary>
        private static bool IsArch(Transform t) =>
            BuildPath(t).Contains("arch", System.StringComparison.Ordinal);

        /// <summary>How far apart the points laid across one opening are, in metres.</summary>
        /// <remarks>
        ///     SIZED AGAINST THE BAND, NOT THE GEOMETRY. Downstream reserves roughly DoorBand either side of
        ///     each point and the palettes set that to 0.7 m, so points 0.25 m apart leave an unbroken reserved
        ///     span with room to spare. A finer step costs points and nothing else; a coarser one reopens the
        ///     gap this exists to close.
        /// </remarks>
        private const float OpeningPointStep = 0.25f;

        /// <summary>
        ///     Adds a row of opening points across a wide opening's own width.
        /// </summary>
        /// <remarks>
        ///     IT ADDS DIRECTLY rather than through <see cref="AddOnce" />, because the merge radius is 0.40 m
        ///     and the step here is 0.25 m — routed through the merge, the whole row would collapse back into
        ///     the single point it replaces.
        /// </remarks>
        private static void AddArchAcross(
            List<RoomDoorway> into, Transform t, Transform root, in Rect localRect)
        {
            if (!TryGetBounds(t.gameObject, out var bounds))
                return;

            // The opening runs along whichever XZ axis is longer; the other is the wall's thickness.
            var size = root.InverseTransformVector(bounds.size);
            var alongX = Mathf.Abs(size.x) >= Mathf.Abs(size.z);
            var width = Mathf.Abs(alongX ? size.x : size.z);
            if (width <= OpeningPointStep)
                return;

            var centre = root.InverseTransformPoint(bounds.center);
            var steps = Mathf.Max(1, Mathf.CeilToInt(width / OpeningPointStep));

            for (var i = 0; i <= steps; i++)
            {
                var offset = Mathf.Lerp(-width * 0.5f, width * 0.5f, (float)i / steps);
                var point = alongX
                    ? new Vector2(centre.x + offset, centre.z)
                    : new Vector2(centre.x, centre.z + offset);

                if (!NearRoom(localRect, point, OpeningBand))
                    continue;

                into.Add(new RoomDoorway(new Vector2(point.x - localRect.xMin, point.y - localRect.yMin)));
            }
        }

        /// <summary>How close two opening parts must be to be treated as the same opening, in metres.</summary>
        private const float OpeningMerge = 0.40f;

        /// <summary>Adds an opening unless one is already recorded at effectively the same place.</summary>
        private static void AddOnce<T>(List<T> into, Vector2 point, System.Func<T, Vector2> positionOf)
        {
            for (var i = 0; i < into.Count; i++)
                if (Vector2.Distance(positionOf(into[i]), point) <= OpeningMerge)
                    return;

            if (typeof(T) == typeof(RoomDoorway))
                into.Add((T)(object)new RoomDoorway(point));
            else
                into.Add((T)(object)new RoomWindow(point));
        }

        private enum OpeningKind
        {
            None,
            Doorway,
            Window,
        }

        private static OpeningKind ClassifyOpening(Transform t)
        {
            // The full path is searched, not the leaf name, because the kit groups its pieces as
            // "Doorways/Door_Frame_3x2" — the leaf alone does not say what the piece is FOR.
            var path = BuildPath(t);

            for (var i = 0; i < s_WindowTokens.Length; i++)
                if (path.Contains(s_WindowTokens[i]))
                    return OpeningKind.Window;

            for (var i = 0; i < s_OpeningTokens.Length; i++)
                if (path.Contains(s_OpeningTokens[i]))
                    return OpeningKind.Doorway;

            return OpeningKind.None;
        }

        private static string BuildPath(Transform t)
        {
            var sb = new StringBuilder(64);
            var depth = 0;

            while (t != null && depth < 8)
            {
                if (sb.Length > 0)
                    sb.Insert(0, '/');
                sb.Insert(0, t.name);
                t = t.parent;
                depth++;
            }

            return sb.ToString().ToLowerInvariant();
        }

        private static bool TryGetBounds(GameObject go, out Bounds bounds)
        {
            bounds = default;
            var any = false;

            var renderers = go.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                    continue;

                if (!any)
                {
                    bounds = r.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }

            return any;
        }

        private static bool NearRoom(Rect rect, Vector2 point, float band)
        {
            return point.x >= rect.xMin - band && point.x <= rect.xMax + band &&
                   point.y >= rect.yMin - band && point.y <= rect.yMax + band;
        }

        /// <summary>
        ///     A human-readable report of what the scan found, for the tool window and the log.
        /// </summary>
        public static string Describe(IReadOnlyList<RoomCandidate> rooms)
        {
            if (rooms == null || rooms.Count == 0)
                return "No RoomVolume components found under the staged prefab.";

            var sb = new StringBuilder(512);
            sb.AppendLine($"{rooms.Count} room(s) found:");

            for (var i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                sb.AppendLine($"  {r.Label}  cells={r.CellsX}x{r.CellsZ}  " +
                              $"doorways={r.Doorways.Count} windows={r.Windows.Count}" +
                              DescribeInsets(r.WallInsets));

                for (var d = 0; d < r.Doorways.Count; d++)
                    sb.AppendLine($"      door   @ ({r.Doorways[d].Position.x:F2}, {r.Doorways[d].Position.y:F2})");

                for (var w = 0; w < r.Windows.Count; w++)
                    sb.AppendLine($"      window @ ({r.Windows[w].Position.x:F2}, {r.Windows[w].Position.y:F2})");
            }

            return sb.ToString();
        }

        /// <summary>
        ///     The measured wall insets, or nothing at all when every wall sits on its bound.
        /// </summary>
        /// <remarks>
        ///     Printed because it is the number that explains a prop standing off the wall or buried in it, and
        ///     it is invisible in the scene: the volume's rectangle is not drawn anywhere.
        /// </remarks>
        private static string DescribeInsets(float[] insets)
        {
            if (insets == null)
                return string.Empty;

            var any = false;
            for (var i = 0; i < insets.Length; i++)
                if (insets[i] > 0.0005f)
                    any = true;

            if (!any)
                return string.Empty;

            return $"  wallInsets(-Z {insets[0]:F3}, +X {insets[1]:F3}, +Z {insets[2]:F3}, -X {insets[3]:F3})";
        }
    }
}
#endif
