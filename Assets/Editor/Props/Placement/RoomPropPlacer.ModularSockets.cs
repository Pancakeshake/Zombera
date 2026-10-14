#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     Reads a kit piece's joint poses OFF THE PREFAB, so the placer assembles from the sockets that actually
    ///     exist rather than from a derivation that is only equal to them by coincidence.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE DERIVATION WAS A PROXY AND IT HAS NOW DIVERGED. Joints used to be computed as
    ///     <c>(min or max along run, floor, max depth)</c> from the palette's measurements, and a check confirmed
    ///     that matched the authored sockets to 0.000 mm on all ten pieces. That identity held only while the
    ///     authoring tool and the measurement agreed — and the White range's Left/Right sockets have since been
    ///     SWAPPED by instruction, which moves every White joint by that piece's own run width, 0.65 to 0.82 m.
    ///     The proxy cannot see that. The prefab can.
    ///     </para>
    ///     <para>
    ///     THE MEASUREMENT IS STILL THE FALLBACK, not deleted. A prefab that cannot be loaded — a stale GUID, an
    ///     asset mid-import — should degrade to the old behaviour rather than refuse to build a sofa, and the
    ///     derivation is exactly right for every piece whose sockets still sit on their bounds.
    ///     </para>
    ///     <para>
    ///     CACHED BY GUID, because this runs inside the placement loop where the same handful of prefabs are
    ///     asked for the same five joints hundreds of times. The cache lives for the editor session; a re-author
    ///     of a prefab needs <see cref="Forget" /> before the change is seen.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        private static readonly Dictionary<string, Dictionary<Joint, Pose>> JointCache = new();

        /// <summary>Drops every cached joint, for after a prefab's sockets have been re-authored.</summary>
        public static void ForgetJoints() => JointCache.Clear();

        /// <summary>A joint's pose inside its prefab's root, read from the prefab itself.</summary>
        private static bool TryPrefabJoint(string guid, Joint joint, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;

            if (string.IsNullOrEmpty(guid))
                return false;

            if (!JointCache.TryGetValue(guid, out var poses))
            {
                poses = ReadJoints(guid);
                JointCache[guid] = poses;
            }

            if (poses == null || !poses.TryGetValue(joint, out var pose))
                return false;

            position = pose.position;
            rotation = pose.rotation;
            return true;
        }

        /// <summary>
        ///     Every socket of one prefab, in root-local space, or null when the prefab cannot be read.
        /// </summary>
        /// <remarks>
        ///     READ AS <c>localPosition</c>, NOT through a transform chain, and that is safe here for the reason
        ///     the authoring convention gives: a socket is authored as a DIRECT child of the prefab root, and the
        ///     prefab root is at unit scale. A socket that had been nested under a scaled model child would need
        ///     the chain — which is why the runtime mate uses <c>InverseTransformPoint</c> and this does not.
        /// </remarks>
        private static Dictionary<Joint, Pose> ReadJoints(string guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                return null;

            var poses = new Dictionary<Joint, Pose>(5);
            Add(poses, prefab.transform, Joint.Left, PropSnapSockets.SocketLeft);
            Add(poses, prefab.transform, Joint.Right, PropSnapSockets.SocketRight);
            Add(poses, prefab.transform, Joint.Back, PropSnapSockets.SocketBack);
            Add(poses, prefab.transform, Joint.FrontLeft, PropSnapSockets.SocketFrontLeft);
            Add(poses, prefab.transform, Joint.FrontRight, PropSnapSockets.SocketFrontRight);

            return poses;
        }

        private static void Add(Dictionary<Joint, Pose> into, Transform root, Joint joint, string socketName)
        {
            // A DIRECT CHILD, deliberately: a recursive find would descend into a nested model and return a pose
            // that is not in root space, which is the one way this can silently disagree with the runtime mate.
            var socket = root.Find(socketName);
            if (socket == null)
                return;

            into[joint] = new Pose(socket.localPosition, socket.localRotation);
        }
    }
}
#endif
