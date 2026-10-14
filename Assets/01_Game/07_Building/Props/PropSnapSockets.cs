using System.Collections.Generic;
using UnityEngine;

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     The socket convention for modular props, and the transform math that mates one socket onto another.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A prop carries three child marker transforms: <c>SnapSocket_Left</c> and <c>SnapSocket_Right</c> at
    ///     the ends of its run axis, and <c>SnapSocket_Back</c> on its wall face. Left and Right sit on the
    ///     SAME datums — the floor plane and the back plane — so mating one prop's Left onto its neighbour's
    ///     Right lines the two up on the floor and against the same wall automatically. Only the run axis
    ///     differs between the pair, which is what makes a straight run come out straight.
    ///     </para>
    ///     <para>
    ///     THE SOCKETS ARE NOT AT <c>±halfWidth</c>. That is the fence and wall-rail convention, and it is
    ///     correct there because those pieces are authored with a centred pivot. The kitchen cabinets are not:
    ///     their origin sits ON the right-hand side face at floor level, so <c>±half</c> would put the right
    ///     socket 210 mm out in mid-air and every joint in the run would overlap by half a cabinet. Socket
    ///     positions must come from the measured geometry, which is what <c>SnapSocketAuthoringTool</c> does.
    ///     </para>
    ///     <para>
    ///     THE BACK PLANE IS NOT ALWAYS MIN Z, AND WHICH END IT IS CANNOT BE DERIVED FROM THE BOUNDS. These
    ///     cabinets face local <b>-Z</b> — their door mesh is the slab at the min-Z end and the carcass runs
    ///     back to max Z — which is the opposite of the "+Z is forward" the placement docs assume. Every
    ///     socket here therefore sits on the <b>max-Z</b> plane. Reach for <c>FrontIsNegativeZ</c> on the room
    ///     palette rather than re-deriving it; a wrong front is invisible to every clearance check, so it is
    ///     measured from a part that only exists on the front face (see the authoring tool).
    ///     </para>
    ///     <para>
    ///     A socket's <c>forward</c> points OUT of its prop: along the run axis for Left and Right, and out
    ///     through the wall face for Back. Mated sockets therefore face each other. That is what lets the mate
    ///     handle a prop turned to any yaw — a corner or a return — rather than only a run along one world
    ///     axis.
    ///     </para>
    ///     <para>
    ///     Sockets are AUTHORED as direct children of the prefab root, which is the convention the rest of the
    ///     project's placers rely on (<c>prefab.transform.Find</c>). Lookup here is recursive anyway, so a
    ///     socket that ends up nested is still found — but pitch and position are computed in ROOT-LOCAL space,
    ///     so nesting under a scaled child (the cabinet models are import-scaled by 100) cannot silently
    ///     collapse a pitch to zero the way a raw <c>localPosition</c> read would.
    ///     </para>
    /// </remarks>
    public static class PropSnapSockets
    {
        public const string SocketLeft = "SnapSocket_Left";
        public const string SocketRight = "SnapSocket_Right";

        /// <summary>
        ///     Marker on the prop's WALL face — the side that goes against the wall. Its <c>forward</c> points
        ///     out of the back, so it faces the wall it is pushed against.
        /// </summary>
        /// <remarks>
        ///     This is the socket that answers "which way round does it go", which the Left/Right pair cannot:
        ///     both run-axis datums sit on the back plane, so a run anchored by them lands correctly, but a
        ///     SINGLE piece has nothing to tell the placer which of its two long faces is the wall face.
        /// </remarks>
        public const string SocketBack = "SnapSocket_Back";

        /// <summary>
        ///     Sockets on the FRONT face of a CORNER unit, one at each end of it. Their <c>forward</c> points out
        ///     of the front.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A corner unit turns a run through 90 degrees, so the neighbour is attached on a face PERPENDICULAR
        ///     to the one a straight cabinet uses — and a straight cabinet's Left/Right pair cannot express that,
        ///     because both of those sit on the same back plane and point along one axis.
        ///     </para>
        ///     <para>
        ///     THERE ARE TWO OF THEM BECAUSE A CORNER TURNS EITHER WAY. The one that applies is the one on the
        ///     unit's WALL side: the perpendicular run's back plane has to land flush on the same wall the corner
        ///     is against, and that plane is the corner's wall-side edge, not its middle. An L that turns the
        ///     other way is the mirror image and uses the other socket.
        ///     </para>
        ///     <para>
        ///     They are named for where they sit on the front face — LEFT and RIGHT as seen facing the unit —
        ///     not for which way the L turns, because which side is the wall side is decided by the placement,
        ///     not by the prefab.
        ///     </para>
        /// </remarks>
        public const string SocketFrontLeft = "SnapSocket_FrontLeft";

        /// <summary>Mirror of <see cref="SocketFrontLeft" />, at the other end of the same front face.</summary>
        public const string SocketFrontRight = "SnapSocket_FrontRight";

        /// <summary>
        ///     Sockets on the WALL faces of a corner unit — the two sides that go against the two walls meeting
        ///     in the corner. Forward points out through each face, so it points at the wall it rests on.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A CORNER UNIT TOUCHES TWO WALLS, WHICH IS THE ONE THING ITS BACK SOCKET CANNOT SAY. Every other
        ///     cabinet has a single wall face, so <c>SnapSocket_Back</c> places it. A corner has two, and they
        ///     are perpendicular, so one socket leaves a degree of freedom: the piece can slide along the first
        ///     wall and nothing declares where it should stop.
        ///     </para>
        ///     <para>
        ///     WITH BOTH, THE PIECE IS FULLY DETERMINED BY THE ROOM. Seat the back on one wall and the wall-side
        ///     socket on the other and the corner is placed, with no arithmetic on measured bounds — which is
        ///     exactly the arithmetic that seated a corner 0.7805 m outside the room, because its pivot sits on
        ///     its local X-min face rather than the X-max face the straight cabinets use.
        ///     </para>
        ///     <para>
        ///     There is one per side because which of the two X faces is the wall side depends on which way the
        ///     L turns; the placement picks the one that applies.
        ///     </para>
        /// </remarks>
        public const string SocketWallLeft = "SnapSocket_WallLeft";

        /// <summary>Mirror of <see cref="SocketWallLeft" />, on the other X face.</summary>
        public const string SocketWallRight = "SnapSocket_WallRight";

        /// <summary>
        ///     REGISTRATION socket for a drop-in item: one on a cabinet at the centre of its cutout, one on the
        ///     basin that drops into it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THIS IS NOT A RUN MATE AND SHOULD NOT BE USED AS ONE. Every other socket in this class joins two
        ///     pieces EDGE TO EDGE along a horizontal axis, and its <c>forward</c> points at the neighbour. This
        ///     one joins a piece that drops in FROM ABOVE: the cabinet's socket faces up out of the cutout and
        ///     the basin's faces back down, so the two are seated by making them coincide rather than by mating
        ///     their forwards. Use <see cref="TryPlaceSocketAt" />, not <see cref="TryMateTo" />.
        ///     </para>
        ///     <para>
        ///     It is a separate name for that reason — a placer that treated it as a run socket would try to
        ///     butt a sink against the cabinet's side.
        ///     </para>
        /// </remarks>
        public const string SocketSink = "SnapSocket_Sink";

        /// <summary>
        ///     REGISTRATION socket on the surface a prop is STOOD ON: the middle of a table's top face. Faces UP,
        ///     out of the surface.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A SECOND REGISTRATION PAIR, and separate from <see cref="SocketSink" /> because the two answer
        ///     different questions. The sink pair seats a basin into a CABINET CUTOUT — its host socket is at the
        ///     bottom of a recess and the placement has to find that recess. This pair seats a piece onto a FLAT
        ///     SURFACE: a television on a low table. The host side is the top face's own centre, which needs no
        ///     cutout search at all.
        ///     </para>
        ///     <para>
        ///     Like the sink pair it is seated by making the two sockets COINCIDE rather than by mating their
        ///     forwards, so it wants <see cref="TryPlaceSocketAt" />. The forwards are still authored — up on the
        ///     host, down on the piece that stands on it — because they make the prefab readable and because
        ///     <see cref="TryMateTo" /> is then also correct if a caller prefers it.
        ///     </para>
        /// </remarks>
        public const string SocketTop = "SnapSocket_Top";

        /// <summary>
        ///     REGISTRATION socket on the UNDERSIDE of a prop that stands on another. Faces DOWN.
        /// </summary>
        /// <remarks>
        ///     THE PAIR TO <see cref="SocketTop" />. It sits at the centre of the piece's own FOOTPRINT rather
        ///     than at its pivot, because a prop's pivot is wherever its author left it — the television's is on
        ///     its screen plane, 33 mm off the centre of its foot — and coinciding pivots would stand it off the
        ///     table by that much.
        /// </remarks>
        public const string SocketBase = "SnapSocket_Base";

        /// <summary>
        ///     A place on a seat where a CUSHION goes. Numbered from 1: <c>SnapSocket_Seat_01</c>.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THERE IS ONE PER SEAT, WHICH IS WHY THIS ONE IS NUMBERED AND THE OTHERS ARE NOT. Every other
        ///     socket in this class is a single point on a single piece; a three-seat sofa offers three places,
        ///     and a placer that wants to dress it needs all of them rather than the first. Use
        ///     <see cref="FindSocketsByPrefix" /> to collect them in order.
        ///     </para>
        ///     <para>
        ///     IT SITS WHERE A CUSHION'S BACK MEETS THE SEAT — at the seat surface, on the plane the backrest
        ///     starts from — and its <c>forward</c> points OUT of the seat, into the room. That single choice of
        ///     direction is what makes the mate work at any yaw: a cushion's
        ///     <see cref="SocketBack" /> points out of ITS back, so mating the two turns the cushion to face the
        ///     room whichever way the sofa itself is turned.
        ///     </para>
        /// </remarks>
        public const string SocketSeat = "SnapSocket_Seat";

        /// <summary>
        ///     Finds every socket whose name STARTS WITH <paramref name="prefix" />, in name order.
        /// </summary>
        /// <remarks>
        ///     THE ORDER IS THE POINT. <c>SnapSocket_Seat_01</c> .. <c>_04</c> are numbered so that seat 1 is the
        ///     same end of the sofa every time; collecting them by walking the hierarchy would return them in
        ///     child order, which is whatever order the authoring tool happened to create them in and is not a
        ///     promise the prefab keeps.
        /// </remarks>
        public static void FindSocketsByPrefix(Transform root, string prefix, List<Transform> into)
        {
            if (into == null) return;
            into.Clear();
            if (root == null || string.IsNullOrEmpty(prefix)) return;

            Collect(root, prefix, into);
            into.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        }

        private static void Collect(Transform node, string prefix, List<Transform> into)
        {
            if (node.name.StartsWith(prefix, System.StringComparison.Ordinal)) into.Add(node);

            for (var i = 0; i < node.childCount; i++)
                Collect(node.GetChild(i), prefix, into);
        }

        /// <summary>
        ///     The pose that mates a socket onto another, as pure arithmetic on the two sockets' ROOT-LOCAL
        ///     offsets and rotations.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THIS IS <see cref="TryMateTo(Transform, Transform, Transform)" /> WITHOUT THE TRANSFORMS, and it
        ///     exists because the placement code needs the answer BEFORE anything is instantiated: children are
        ///     added to a placement list that is written as room-local poses, and a placer that has to spawn a
        ///     child to find out where it goes cannot decide whether it fits. Same maths, same convention, no
        ///     scene object required.
        ///     </para>
        ///     <para>
        ///     The arguments are the mover's socket as an offset from its own root — which is what
        ///     <c>moverRoot.InverseTransformPoint(socket.position)</c> returns — its rotation inside that root,
        ///     and the target socket's pose in whatever space the answer is wanted in. Passing room-local poses
        ///     gives a room-local answer.
        ///     </para>
        /// </remarks>
        public static bool TryMate(Vector3 moverSocketOffset, Quaternion moverSocketLocalRotation,
            Vector3 targetSocketPosition, Quaternion targetSocketRotation,
            out Vector3 rootPosition, out Quaternion rootRotation)
        {
            rootPosition = Vector3.zero;
            rootRotation = Quaternion.identity;

            // The two sockets face each other, so the mover's socket ends up looking back along the target's
            // forward.
            var forward = -(targetSocketRotation * Vector3.forward);
            var up = targetSocketRotation * Vector3.up;

            // LookRotation is undefined when forward and up are collinear, which is exactly the case for the
            // registration pairs above: a table's socket points straight up, so the mover's ends up pointing
            // straight down and the target's own up is no use as a reference.
            if (Mathf.Abs(Vector3.Dot(forward, up)) > 0.999f)
                up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.999f ? Vector3.right : Vector3.up;

            var socketRotation = Quaternion.LookRotation(forward, up);
            rootRotation = socketRotation * Quaternion.Inverse(moverSocketLocalRotation);
            rootPosition = targetSocketPosition - rootRotation * moverSocketOffset;
            return true;
        }

        /// <summary>
        ///     Finds a socket by name beneath <paramref name="root" />, including <paramref name="root" />
        ///     itself. Recursive, so a nested socket is still resolved.
        /// </summary>
        public static Transform FindSocket(Transform root, string socketName)
        {
            if (root == null || string.IsNullOrEmpty(socketName)) return null;
            if (root.name == socketName) return root;

            for (var i = 0; i < root.childCount; i++)
            {
                var found = FindSocket(root.GetChild(i), socketName);
                if (found != null) return found;
            }

            return null;
        }

        /// <summary>
        ///     The prop's PITCH: how far the run advances per copy. Measured between the two sockets in
        ///     ROOT-LOCAL space, so it is the true footprint along the run axis regardless of where the
        ///     sockets sit in the hierarchy or what scale the model child carries.
        /// </summary>
        public static bool TryGetRunPitch(Transform root, out float pitch)
        {
            pitch = 0f;

            var left = FindSocket(root, SocketLeft);
            var right = FindSocket(root, SocketRight);
            if (left == null || right == null) return false;

            var l = root.InverseTransformPoint(left.position);
            var r = root.InverseTransformPoint(right.position);
            pitch = Mathf.Abs(r.x - l.x);
            return pitch > 0.0001f;
        }

        /// <summary>
        ///     Mates <paramref name="moverRoot" /> onto <paramref name="targetSocket" /> by aligning the
        ///     mover's named socket with it, facing each other. Returns false and moves nothing when either
        ///     socket is missing.
        /// </summary>
        /// <remarks>
        ///     Assumes the props are authored at unit scale, which is the project's convention — the
        ///     import-scale lives on the model child, not on the prefab root.
        /// </remarks>
        public static bool TryMateTo(Transform moverRoot, string moverSocketName, Transform targetSocket)
        {
            if (moverRoot == null || targetSocket == null) return false;

            var moverSocket = FindSocket(moverRoot, moverSocketName);
            return moverSocket != null && TryMateTo(moverRoot, moverSocket, targetSocket);
        }

        /// <summary>Mates an already-resolved mover socket onto a target socket.</summary>
        public static bool TryMateTo(Transform moverRoot, Transform moverSocket, Transform targetSocket)
        {
            if (moverRoot == null || moverSocket == null || targetSocket == null) return false;

            // The two sockets face each other, so the mover's socket must end up looking back along the
            // target's forward.
            var forward = -targetSocket.forward;
            var up = targetSocket.up;

            // LookRotation is undefined when forward and up are collinear, which happens for a socket whose
            // own axis lies along the prop's up. Fall back to world up, then to world right.
            if (Mathf.Abs(Vector3.Dot(forward, up)) > 0.999f)
                up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.999f ? Vector3.right : Vector3.up;

            var socketRotation = Quaternion.LookRotation(forward, up);
            var rootRotation = socketRotation * Quaternion.Inverse(moverSocket.localRotation);

            // Measured through the transform rather than read as localPosition, so a socket nested under a
            // scaled child still resolves to the right offset.
            var socketOffsetInRoot = moverRoot.InverseTransformPoint(moverSocket.position);
            var rootPosition = targetSocket.position - rootRotation * socketOffsetInRoot;

            moverRoot.SetPositionAndRotation(rootPosition, rootRotation);
            return true;
        }

        /// <summary>
        ///     Places a prop so that its named socket lands exactly on a world point and orientation. The
        ///     counterpart to <see cref="TryMateTo" /> for the FIRST piece of a run, whose position has to come
        ///     from the wall rather than from a neighbour.
        /// </summary>
        /// <remarks>
        ///     Because the sockets sit on the floor and back datums, this places the prop's floor and back plane
        ///     as well as its run end — one call anchors the piece against the wall and on the ground.
        /// </remarks>
        public static bool TryPlaceSocketAt(Transform root, string socketName, Vector3 worldPosition,
            Quaternion worldRotation)
        {
            if (root == null) return false;

            var socket = FindSocket(root, socketName);
            if (socket == null) return false;

            // Read the offset BEFORE the root moves; it is root-local, so it survives the move unchanged.
            var socketOffsetInRoot = root.InverseTransformPoint(socket.position);
            root.SetPositionAndRotation(worldPosition - worldRotation * socketOffsetInRoot, worldRotation);
            return true;
        }

        /// <summary>
        ///     Slides the prop along <paramref name="planeNormal" /> until the named socket lies ON the plane,
        ///     leaving its position on the other two axes untouched. Returns false if the socket is missing.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ONE CONSTRAINT PER CALL, which is what makes a two-walled piece placeable: a corner unit seated
        ///     against one wall still has a whole axis of freedom, and a second call against the perpendicular
        ///     wall removes it. The two together fix the piece from the ROOM rather than from arithmetic on
        ///     measured bounds.
        ///     </para>
        ///     <para>
        ///     The rotation is applied first and passed in, because the socket's world offset depends on it —
        ///     reading the offset off the prop's current pose would seat it against the wrong wall.
        ///     </para>
        /// </remarks>
        public static bool TrySeatSocketOnPlane(Transform root, string socketName, Vector3 planePoint,
            Vector3 planeNormal, Quaternion rotation)
        {
            if (root == null) return false;

            var normal = planeNormal.normalized;
            if (normal.sqrMagnitude < 0.5f) return false;

            root.rotation = rotation;

            var socket = FindSocket(root, socketName);
            if (socket == null) return false;

            var socketOffsetInRoot = root.InverseTransformPoint(socket.position);
            var socketWorld = root.position + rotation * socketOffsetInRoot;

            var signedDistance = Vector3.Dot(socketWorld - planePoint, normal);
            root.position -= normal * signedDistance;
            return true;
        }

        /// <summary>
        ///     Raises or lowers the prop so the named socket sits at <paramref name="worldY" />, leaving its
        ///     horizontal position alone.
        /// </summary>
        /// <remarks>
        ///     THIS IS WHAT MOUNTS A WALL CABINET. A wall cabinet's sockets sit on its UNDERSIDE, not on a floor
        ///     — its pivot is the hanging rail at its top — so the socket's height IS the mounting height, and
        ///     setting it is the whole of "hang this 600 mm above the counter". Seating it against the wall and
        ///     setting its height are independent, so they are two calls rather than one that does both.
        /// </remarks>
        public static bool TrySetSocketHeight(Transform root, string socketName, float worldY)
        {
            if (root == null) return false;

            var socket = FindSocket(root, socketName);
            if (socket == null) return false;

            root.position += Vector3.up * (worldY - socket.position.y);
            return true;
        }

        /// <summary>
        ///     How many copies of <paramref name="pitch" /> fit in <paramref name="runLength" />, allowing for
        ///     the run closing with a little slack rather than needing to divide exactly.
        /// </summary>
        public static int FitCount(float runLength, float pitch, float slack = 0.001f)
        {
            if (pitch <= 0.0001f || runLength <= 0f) return 0;
            return Mathf.FloorToInt((runLength + slack) / pitch);
        }
    }
}
