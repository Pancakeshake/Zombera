// Resolves nearby door and window meshes on the room's own storey.
#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    public static partial class RoomScan
    {
        /// <summary>Parts of a GameObject's path that mark it as a doorway opening.</summary>
        private static readonly string[] s_OpeningTokens = { "door", "opening", "arch", "entry" };

        /// <summary>Parts of a GameObject's path that mark it as a window opening.</summary>
        private static readonly string[] s_WindowTokens = { "window", "glazing" };

        /// <summary>How far outside a room's walls an opening may sit and still belong to it.</summary>
        private const float OpeningBand = 0.75f;

        /// <summary>Authored floor planes closer than this are the same storey, in metres.</summary>
        private const float FloorPlaneSlack = 0.05f;

        /// <summary>How far below an authored floor plane an opening may still belong to that storey.</summary>
        private const float OpeningFloorMargin = 0.20f;

        /// <summary>Fallback storey height for the top floor, in metres.</summary>
        private const float DefaultStoreyHeight = 3f;

        /// <summary>
        ///     The next authored floor plane above a room, or <see cref="float.PositiveInfinity" /> on the top
        ///     floor. Computed once per room from the volumes already gathered by <see cref="FindRooms" />.
        /// </summary>
        private static float NextFloorPlane(RoomVolume volume, RoomVolume[] volumes)
        {
            var floorPlane = volume.boundsMin.y;
            var next = float.PositiveInfinity;

            for (var i = 0; i < volumes.Length; i++)
            {
                var other = volumes[i];
                if (other == null || other.floorIndex <= volume.floorIndex)
                    continue;

                var plane = other.boundsMin.y;
                if (plane <= floorPlane + FloorPlaneSlack)
                    continue;

                if (plane < next)
                    next = plane;
            }

            return next;
        }

        /// <summary>
        ///     Records the doorway and window kit pieces near a room's walls, in the room's local space.
        /// </summary>
        private static void CollectOpenings(GameObject root, RoomCandidate room, float nextFloorPlane)
        {
            var localRect = room.Interior;
            var transforms = root.GetComponentsInChildren<Transform>(true);

            // THE STOREY IS THE AUTHORED ONE, NOT THE MEASURED FLOOR. room.FloorY came from the floor mesh
            // and can sit centimetres off the plane the openings were authored against. The band starts at
            // the volume's own plane minus a 0.20 m tolerance and ends at the next distinct authored plane,
            // likewise minus 0.20 m; the top floor has no next plane, so it gets one default storey.
            var floorPlane = room.Volume.boundsMin.y;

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

                // AN OPENING BELONGS TO ONE STOREY. The renderer centre must sit inside this room's authored
                // floor band; otherwise a same-named piece from the floor above or below is recorded as if it
                // were cut into this room's wall.
                if (!IsOpeningOnStorey(local.y, floorPlane, nextFloorPlane))
                    continue;

                var point = new Vector2(local.x, local.z);

                var roomLocal = new Vector2(point.x - localRect.xMin, point.y - localRect.yMin);
                if (!MatchesRoomOpening(room, point, roomLocal))
                    continue;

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

        private static bool MatchesRoomOpening(RoomCandidate room, Vector2 point, Vector2 roomLocal) =>
            room.FloorParts == null
                ? NearRoom(room.Interior, point, OpeningBand)
                : NearFloorPerimeter(room.FloorParts, roomLocal);

        internal static bool IsOpeningOnStorey(float elevation, float floorPlane, float nextFloorPlane)
        {
            // shortcut: the top floor uses the generator's default storey height until scans carry roof/ceiling bounds.
            var ceiling = float.IsPositiveInfinity(nextFloorPlane)
                ? floorPlane + DefaultStoreyHeight
                : nextFloorPlane - OpeningFloorMargin;
            return elevation >= floorPlane - OpeningFloorMargin && elevation < ceiling;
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
    }
}
#endif
