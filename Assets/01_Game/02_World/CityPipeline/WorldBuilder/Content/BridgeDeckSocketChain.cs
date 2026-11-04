using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Where a stretched deck module's two travel sockets end up, in world space.</summary>
    public readonly struct DeckSocketPlacement
    {
        public readonly float ForwardX, ForwardY, ForwardZ;
        public readonly float LengthMeters;
        public readonly float ScaleZ;
        public readonly float StartX, StartY, StartZ;
        public readonly float EndX, EndY, EndZ;
        public readonly float ResidualMeters;

        public DeckSocketPlacement(
            float forwardX, float forwardY, float forwardZ,
            float lengthMeters, float scaleZ,
            float startX, float startY, float startZ,
            float endX, float endY, float endZ,
            float residualMeters)
        {
            ForwardX = forwardX;
            ForwardY = forwardY;
            ForwardZ = forwardZ;
            LengthMeters = lengthMeters;
            ScaleZ = scaleZ;
            StartX = startX;
            StartY = startY;
            StartZ = startZ;
            EndX = endX;
            EndY = endY;
            EndZ = endZ;
            ResidualMeters = residualMeters;
        }
    }

    /// <summary>
    ///     Pure, Unity-free model of the deck half of the bridge socket chain: spawn, rotate, stretch, then
    ///     translate so the Start socket lands on the entry abutment.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE ROTATION MUST COME FROM THE TWO DECK SOCKETS, NOT FROM THE CROSSING. The abutments stand
    ///     <c>bridgeBankExtensionMeters</c> outside the scanned waterline and their deck sockets sit inboard
    ///     again, so the deck socket span is longer than the waterline span. A pitch derived from the waterline
    ///     span is therefore the wrong angle for the deck; on a level deck the pitch is zero either way and the
    ///     error hides, which is why the old level rule never showed it. On a sloped deck the End socket misses
    ///     by metres and <see cref="BridgeMeshPlacer" />'s 0.02 m assertion trips.
    ///     </para>
    ///     <para>
    ///     THE STRETCH IS <c>length / 10</c>, exactly what <see cref="RoadInfrastructureSpanUtility" /> does, so
    ///     this model and the live transform agree. The authored socket Z span is not assumed to be 10 m; if a
    ///     kit's Start/End are closer together the residual reports it instead of hiding it.
    ///     </para>
    /// </remarks>
    public static class BridgeDeckSocketChain
    {
        /// <summary>The PlaceDeck assertion tolerance, unchanged from the shipping socket contract.</summary>
        public const float SocketToleranceMeters = 0.02f;

        public static DeckSocketPlacement Place(
            float entryX, float entryY, float entryZ,
            float exitX, float exitY, float exitZ,
            float startLocalX, float startLocalY, float startLocalZ,
            float endLocalX, float endLocalY, float endLocalZ,
            float authoredLengthMeters)
        {
            var dx = exitX - entryX;
            var dy = exitY - entryY;
            var dz = exitZ - entryZ;
            var length = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (length < 0.5f)
                return Invalid(entryX, entryY, entryZ, length);

            return PlaceWithRotation(
                entryX, entryY, entryZ, exitX, exitY, exitZ,
                dx / length, dy / length, dz / length,
                startLocalX, startLocalY, startLocalZ,
                endLocalX, endLocalY, endLocalZ,
                authoredLengthMeters);
        }

        /// <summary>
        ///     The same chain with the rotation supplied by the caller. The shipping call passes the two deck
        ///     sockets' own direction; the negative control passes the old waterline-span direction, which is how
        ///     the live build lost the exit socket.
        /// </summary>
        public static DeckSocketPlacement PlaceWithRotation(
            float entryX, float entryY, float entryZ,
            float exitX, float exitY, float exitZ,
            float forwardX, float forwardY, float forwardZ,
            float startLocalX, float startLocalY, float startLocalZ,
            float endLocalX, float endLocalY, float endLocalZ,
            float authoredLengthMeters)
        {
            var dx = exitX - entryX;
            var dy = exitY - entryY;
            var dz = exitZ - entryZ;
            var length = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (length < 0.5f || authoredLengthMeters <= 0.01f)
                return Invalid(entryX, entryY, entryZ, length);

            var fx = forwardX;
            var fy = forwardY;
            var fz = forwardZ;

            // right = normalize(up x forward); trueUp = forward x right. This is Quaternion.LookRotation's basis.
            var horizontal = (float)Math.Sqrt(fx * fx + fz * fz);
            float rx, rz;
            if (horizontal > 0.0001f)
            {
                rx = fz / horizontal;
                rz = -fx / horizontal;
            }
            else
            {
                rx = 1f;
                rz = 0f;
            }

            var ux = fy * rz - fz * 0f;
            var uy = fz * rx - fx * rz;
            var uz = fx * 0f - fy * rx;

            var scaleZ = length / authoredLengthMeters;
            var startX = rx * startLocalX + ux * startLocalY + fx * (startLocalZ * scaleZ);
            var startY = 0f * startLocalX + uy * startLocalY + fy * (startLocalZ * scaleZ);
            var startZ = rz * startLocalX + uz * startLocalY + fz * (startLocalZ * scaleZ);
            var endX = rx * endLocalX + ux * endLocalY + fx * (endLocalZ * scaleZ);
            var endY = 0f * endLocalX + uy * endLocalY + fy * (endLocalZ * scaleZ);
            var endZ = rz * endLocalX + uz * endLocalY + fz * (endLocalZ * scaleZ);

            // MoveSocketToWorld translates the whole deck so Start lands on the entry socket.
            var rootX = entryX - startX;
            var rootY = entryY - startY;
            var rootZ = entryZ - startZ;
            var finalEndX = rootX + endX;
            var finalEndY = rootY + endY;
            var finalEndZ = rootZ + endZ;

            var ex = finalEndX - exitX;
            var ey = finalEndY - exitY;
            var ez = finalEndZ - exitZ;
            var residual = (float)Math.Sqrt(ex * ex + ey * ey + ez * ez);

            return new DeckSocketPlacement(
                fx, fy, fz, length, scaleZ,
                entryX, entryY, entryZ,
                finalEndX, finalEndY, finalEndZ,
                residual);
        }

        private static DeckSocketPlacement Invalid(float x, float y, float z, float length) =>
            new(0f, 1f, 0f, length, 1f, x, y, z, x, y, z, float.PositiveInfinity);
    }
}
