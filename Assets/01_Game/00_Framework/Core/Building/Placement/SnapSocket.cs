// One authored socket on a piece: a name plus a yaw-only root-local pose (PLAN §5.1).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// A socket marker as pure data. <see cref="LocalPosition"/> and <see cref="LocalYawDegrees"/> are
    /// relative to the piece root; the socket's forward points OUT of the piece, so mated sockets face
    /// each other.
    /// </summary>
    public readonly struct SnapSocket
    {
        public readonly string Name;
        public readonly Vec3 LocalPosition;
        public readonly float LocalYawDegrees;

        public SnapSocket(string name, Vec3 localPosition, float localYawDegrees)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("Socket name is required.", nameof(name));
            }

            Name = name;
            LocalPosition = localPosition;
            LocalYawDegrees = localYawDegrees;
        }

        public bool IsNamed(string name) => string.Equals(Name, name, StringComparison.Ordinal);

        public override string ToString() =>
            string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0} at {1} yaw {2:0.###}",
                Name,
                LocalPosition,
                LocalYawDegrees);
    }
}
