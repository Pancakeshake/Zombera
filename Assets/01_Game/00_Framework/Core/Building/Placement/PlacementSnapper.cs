// Chooses between a socket mate and the grid fallback: exactly one, never both (PLAN §5.1/§5.2).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Resolves a candidate pose for a piece against an already-placed neighbour.
    /// </summary>
    /// <remarks>
    /// SOCKET -> GRID FALLBACK, NEVER BOTH. A piece whose <see cref="SnapKind"/> is
    /// <see cref="SnapKind.Socket"/> is mated when the named socket pair resolves; the mate result is
    /// returned UNSNAPPED, because snapping it to the lattice afterwards would move it off the socket.
    /// Only a missing/failed pair falls through to <see cref="PlacementGrid.Snap(BuildPieceDef, PiecePose)"/>.
    /// </remarks>
    public static class PlacementSnapper
    {
        /// <summary>Grid/free snap only, with no socket attempt.</summary>
        public static PlacementSnap GridOnly(BuildPieceDef def, PiecePose candidate, PlacementGrid grid)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return new PlacementSnap(grid.Snap(def, candidate), SnapSource.Grid);
        }

        /// <summary>True when the candidate and placed pieces share the named socket pair.</summary>
        public static bool TryMateToSocket(
            SocketModel candidateSockets,
            string candidateSocketName,
            SocketModel placedSockets,
            string placedSocketName,
            PiecePose placedRoot,
            out PiecePose candidateRoot)
        {
            candidateRoot = default;
            return candidateSockets != null
                && placedSockets != null
                && candidateSockets.TryMateTo(
                    candidateSocketName,
                    placedSockets,
                    placedSocketName,
                    placedRoot,
                    out candidateRoot);
        }

        /// <summary>
        /// Mates a Socket piece when possible, otherwise falls back to the grid. Free15 pieces never
        /// attempt a socket; their XZ is preserved and only yaw is snapped.
        /// </summary>
        public static PlacementSnap Resolve(
            BuildPieceDef def,
            PiecePose candidate,
            PlacementGrid grid,
            SocketModel candidateSockets,
            string candidateSocketName,
            SocketModel placedSockets,
            string placedSocketName,
            PiecePose placedRoot)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            if (def.SnapKind == SnapKind.Socket
                && TryMateToSocket(
                    candidateSockets,
                    candidateSocketName,
                    placedSockets,
                    placedSocketName,
                    placedRoot,
                    out var socketPose))
            {
                return new PlacementSnap(socketPose, SnapSource.Socket);
            }

            return GridOnly(def, candidate, grid);
        }
    }
}
