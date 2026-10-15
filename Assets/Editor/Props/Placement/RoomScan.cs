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

            /// <summary>
            ///     Per wall id, the stretch of the run that is really wall, as (from, to) in ROOM-LOCAL
            ///     along-wall coordinates — or null when the room is a plain rectangle and every side is solid.
            /// </summary>
            /// <remarks>
            ///     Set for a room whose cells are not a rectangle. See
            ///     <see cref="RoomPlacementRequest.WallSolid"/> for the measurement and the reasoning.
            /// </remarks>
            public Vector2[] WallSolid;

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
        /// <remarks>
        ///     THE BUILDING'S RENDERERS ARE GATHERED ONCE, not once per room. The wall probe reads every
        ///     renderer twelve times — four walls times three samples — so probing per room pays a full
        ///     <c>GetComponentsInChildren</c> per room for an answer that cannot change while the scan runs:
        ///     this method only reads, and nothing is parented into the building until a caller dresses a room
        ///     afterwards. The result is identical either way.
        /// </remarks>
        public static List<RoomCandidate> FindRooms(GameObject root, float cellSize)
        {
            var rooms = new List<RoomCandidate>(8);
            if (root == null)
                return rooms;

            var walls = RoomWallProbe.Begin(root.transform);
            var volumes = root.GetComponentsInChildren<RoomVolume>(true);
            var unprobed = 0;
            var unwalled = 0;

            // ONE ROOM, ONE CANDIDATE. PlaceRoomLabel writes ONE GAMEOBJECT PER ROOM carrying ONE RoomVolume
            // PER RECTANGLE, because a room whose cell run is not a plain rectangle is decomposed so that two
            // rooms never claim the same floor cells — an L arrives as several volumes on the same object.
            // Scanning every volume therefore reported ONE ROOM AS TWO, which is what the room list was showing.
            //
            // THE ROOM'S OWN GAMEOBJECT IS THE IDENTITY, and that is the only key that gets both cases right.
            // This used to key on "{roomName}#{floorIndex}", which the generator's label name also carries —
            // but the label name is `{room.Name}_L{floor}`, so it is the SAME for every room of a type on a
            // floor. MEASURED over ten buildings: 1407 rooms collapsed into 257 keys, 75 of those keys merging
            // two or more genuinely different rooms, and only the largest of each was ever furnished. An
            // L-shaped room's own rectangles share the object, so grouping on it merges exactly those and
            // nothing else.
            //
            // THE LARGEST RECTANGLE IS THE ROOM. The placer's whole model is one rectangle plus its openings,
            // so handing it the L's bounding box would invent a wall across the missing corner and seat props
            // against a wall that is not there. Dressing the larger arm and leaving the smaller one bare is
            // the lesser error, and it is a visible one rather than a silent one. The seam with the arm that
            // was left out is still emitted as wall — closing that needs the room's other rectangles, which
            // are now reachable through this key.
            var byRoom = new Dictionary<GameObject, RoomVolume>(8);
            var bestArea = new Dictionary<GameObject, float>(8);

            for (var i = 0; i < volumes.Length; i++)
            {
                var volume = volumes[i];
                if (volume == null || !RoomLayoutFitter.TryResolveRoomRect(volume, out var rect, out _))
                    continue;

                var key = volume.gameObject;
                var area = rect.width * rect.height;
                if (bestArea.TryGetValue(key, out var best) && best >= area)
                    continue;

                bestArea[key] = area;
                byRoom[key] = volume;
            }

            foreach (var pair in byRoom)
            {
                var volume = pair.Value;
                if (!RoomLayoutFitter.TryResolveRoomRect(volume, out var interior, out var floorY))
                    continue;

                // WHICH SIDES OF THIS RECTANGLE ARE REALLY WALL, from the room's own other rectangles.
                var authoredChosen = interior;

                // THE BOUNDS ARE A FLOOR PLAN, NOT THE FINISHED SURFACES. Two of the four walls in the 5x5
                // stand 0.1 m inside their bound (measured), so a prop seated off the bound is buried in the
                // plaster on those two walls and correct on the other two. Measuring first makes the rect the
                // placer receives mean what it says. See RoomWallProbe.
                var insets = new float[RoomWallProbe.WallCount];
                var authored = interior;
                interior = walls.ResolveInterior(interior, floorY, insets,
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

                    // FROM THE RECTANGLES, against the AUTHORED one for the edges and the MEASURED one for the
                    // intervals: the seam is a property of the room's cells, which the measured rect has
                    // already been pulled in from.
                    WallSolid = SolidSpansFor(authoredChosen, interior, pair.Key, volumes),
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
        /// <summary>Two rectangles count as the same one below this separation, in metres.</summary>
        private const float SameRectSlack = 0.01f;

        /// <summary>How close two rectangles' edges must be to count as a shared side, in metres.</summary>
        private const float EdgeSlack = 0.01f;

        /// <summary>
        ///     Per wall id, the stretch of a room's chosen rectangle that is really WALL — its run minus any
        ///     stretch shared with another rectangle of the SAME room.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE SEAM WITH THE ARM THAT WAS LEFT OUT IS NOT A WALL. A room whose cells are not a rectangle
        ///     is decomposed into several rectangles, all of them <c>RoomVolume</c>s on ONE GameObject, and
        ///     only the largest is dressed. Where the chosen rectangle meets a sibling the edge is interior to
        ///     the room, so the generator builds nothing along it — seat a run there and it stands in the
        ///     opening, which is the reported "placing against a wall that is not there".
        ///     </para>
        ///     <para>
        ///     MEASURED on a three-tile L — a 2x2 with one tile missing. The chosen 1x2 arm's <c>+X</c> side
        ///     is 6.00 m long and the sibling arm abuts its first 3.00 m, so half that side is opening. The
        ///     placer was offered the whole 6.00 m.
        ///     </para>
        ///     <para>
        ///     ARITHMETIC ON THE ROOM'S OWN RECTANGLES, not a measurement of geometry. An earlier attempt
        ///     inferred coverage by reading renderer bounds, and it was wrong often enough to refuse three of
        ///     six rooms; a seam between two rectangles of one room cannot be anything but open, because two
        ///     rooms never claim the same cell and no wall is ever built inside one room.
        ///     </para>
        /// </remarks>
        /// <returns>
        ///     Null when the room is a single rectangle, which is the common case and leaves every side solid.
        /// </returns>
        private static Vector2[] SolidSpansFor(Rect chosen, Rect measured, GameObject room, RoomVolume[] volumes)
        {
            var open = new List<Vector2>[RoomWallProbe.WallCount];
            var shared = false;

            for (var i = 0; i < volumes.Length; i++)
            {
                var other = volumes[i];
                if (other == null || other.gameObject != room)
                    continue;

                if (!RoomLayoutFitter.TryResolveRoomRect(other, out var sib, out _))
                    continue;

                if (SameRect(sib, chosen))
                    continue;

                // A SHARED X EDGE OPENS A ±X WALL; a shared Z edge opens a ±Z one.
                //
                // THE EDGES ARE TESTED AGAINST THE AUTHORED RECT AND THE INTERVAL IS MEASURED FROM THE
                // MEASURED ONE. The sibling rectangles share the volumes' own frame, so only they can say
                // whether two edges coincide; the runs the placer clips are built from the MEASURED rectangle,
                // which the wall probe has pulled in by up to 0.1 m a side. Measuring the interval from the
                // authored corner would slide every seam by that inset — small, but it would move the opening
                // off the geometry it exists to describe.
                shared |= Open(open, 3, sib.xMax, chosen.xMin, sib.yMin - measured.yMin, sib.yMax - measured.yMin);
                shared |= Open(open, 1, sib.xMin, chosen.xMax, sib.yMin - measured.yMin, sib.yMax - measured.yMin);
                shared |= Open(open, 0, sib.yMax, chosen.yMin, sib.xMin - measured.xMin, sib.xMax - measured.xMin);
                shared |= Open(open, 2, sib.yMin, chosen.yMax, sib.xMin - measured.xMin, sib.xMax - measured.xMin);
            }

            if (!shared)
                return null;

            var spans = new Vector2[RoomWallProbe.WallCount];
            for (var id = 0; id < spans.Length; id++)
            {
                var runEnd = id == 0 || id == 2 ? measured.width : measured.height;
                spans[id] = LongestSolid(open[id], runEnd);
            }

            return spans;
        }

        /// <summary>Records an opening on one wall when two edges coincide. False when they do not.</summary>
        private static bool Open(
            List<Vector2>[] open, int wallId, float edgeA, float edgeB, float from, float to)
        {
            if (Mathf.Abs(edgeA - edgeB) > EdgeSlack)
                return false;

            open[wallId] ??= new List<Vector2>(2);
            open[wallId].Add(new Vector2(from, to));
            return true;
        }

        /// <summary>The longest stretch of <c>0..runEnd</c> that no opening covers.</summary>
        /// <remarks>
        ///     THE LONGEST STRETCH, NOT THE TOTAL. A side broken by an opening in its middle has as much wall
        ///     as one broken at its end, but only the second can carry an unbroken run — and a run is what the
        ///     placer seats. A fully open run comes back zero length, which every phase downstream already
        ///     reads as "not a candidate".
        /// </remarks>
        private static Vector2 LongestSolid(List<Vector2> open, float runEnd)
        {
            if (open == null || open.Count == 0)
                return new Vector2(0f, runEnd);

            open.Sort((a, b) => a.x.CompareTo(b.x));

            var bestFrom = 0f;
            var bestTo = 0f;
            var cursor = 0f;

            for (var i = 0; i < open.Count; i++)
            {
                var from = Mathf.Clamp(open[i].x, 0f, runEnd);
                var to = Mathf.Clamp(open[i].y, 0f, runEnd);

                if (from - cursor > bestTo - bestFrom)
                {
                    bestFrom = cursor;
                    bestTo = from;
                }

                cursor = Mathf.Max(cursor, to);
            }

            if (runEnd - cursor > bestTo - bestFrom)
            {
                bestFrom = cursor;
                bestTo = runEnd;
            }

            return new Vector2(bestFrom, bestTo);
        }

        /// <summary>True when two rectangles describe the same span.</summary>
        private static bool SameRect(in Rect a, in Rect b) =>
            Mathf.Abs(a.xMin - b.xMin) <= SameRectSlack &&
            Mathf.Abs(a.yMin - b.yMin) <= SameRectSlack &&
            Mathf.Abs(a.width - b.width) <= SameRectSlack &&
            Mathf.Abs(a.height - b.height) <= SameRectSlack;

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
                    AddOnce(room.Doorways, roomLocal, d => d.Position);
                }
                else
                {
                    AddOnce(room.Windows, roomLocal, w => w.Position);
                }
            }
        }

        /// <summary>How close two opening parts must be to be treated as the same opening, in metres.</summary>
        /// <remarks>
        ///     AN ARCHWAY IS NOT A DOOR AND THIS FILE DOES NOT YET MODEL THE DIFFERENCE. A door is a POINT with
        ///     a band either side, which is what <see cref="AddOnce" /> and DoorBand give. An archway is a SPAN:
        ///     it has to be reserved across its whole width, and no arrangement of points expresses that —
        ///     points spaced to overlap are indistinguishable from a wall once a wall is also wide, which is
        ///     exactly the trap a width test fell into here.
        ///     An earlier attempt laid a row of points across anything whose path contained "arch". That both
        ///     over-counted ordinary walls (measured: 166 "doorways" in one 5.9 x 11.8 m room, and a hallway
        ///     that could carry furniture placed none because every wall read as blocked) and, once a width
        ///     guard was added, silently DROPPED any arch span wider than the guard — an opening reserving
        ///     nothing, which is worse than reserving too little because it is invisible.
        ///     THE FIX IS A WIDTH ON THE OPENING, not a denser point cloud: RoomDoorway carries a position and
        ///     nothing else, so the placer cannot distinguish a 0.9 m door from a 4.5 m arch. Until it can, an
        ///     arch is reserved as one point and a run may cross its outer thirds.
        /// </remarks>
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
