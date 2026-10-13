#if UNITY_EDITOR
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Finds the surface a room's props actually stand on, by probing the floor geometry beneath it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. A <c>RoomVolume</c> carries a floor PLANE, and that plane is not the visible
    ///     floor. Measured in the 5x5 residential: the bathroom volume's plane is y = 0.100 while the mesh
    ///     named <c>SM_Floor</c> tops out at y = 0.200, so every fixture seated on the volume's plane stood
    ///     0.100 m inside the floor. Nothing in the placer could reveal that, because the placer was behaving
    ///     correctly against the value it was handed — the user's own hand-corrected props sit at
    ///     0.190-0.250, on the mesh, which is what identified the PLANE as the wrong number.
    ///     </para>
    ///     <para>
    ///     THE ANSWER IS THE MIDDLE COLUMN, NOT THE HIGHEST HIT ANYWHERE. A floor-standing fixture's own
    ///     collider is a legitimate surface inside the window — a bath rim sits at 0.57 m — so reading the
    ///     highest hit would let one unlucky column report a bath as the room's floor. Nine columns are cast
    ///     and the median is taken, which keeps a prop's footprint (a few percent of a room's area) from
    ///     deciding the room's floor height.
    ///     </para>
    ///     <para>
    ///     FALLING BACK IS REPORTED, NOT SILENT. With no collider under the room there is nothing to measure,
    ///     so the authored plane is returned unchanged and <paramref name="columnsHit"/> comes back as 0 —
    ///     letting the caller say so once per scan rather than once per room.
    ///     </para>
    ///     <para>
    ///     The Y axis is assumed to be world-up for the room, which holds for a building rotated about Y
    ///     only. That is the same assumption <c>RoomCandidate.ToWorld</c> makes.
    ///     </para>
    /// </remarks>
    public static class RoomFloorProbe
    {
        /// <summary>
        ///     How far above or below the volume's plane a surface may sit and still be that room's floor.
        ///     Past this the volume is describing a different storey rather than a thicker floor.
        /// </summary>
        public const float MaxLift = 0.5f;

        /// <summary>Columns cast per room. Odd, so the median is a sample rather than an average.</summary>
        private const int GridSize = 3;

        /// <summary>How far above the room's plane the probe starts, so it is clear of the floor mesh.</summary>
        private const float ProbeAbove = 2f;

        /// <summary>How far down the probe reaches, so a floor BELOW the plane is found as well as one above.</summary>
        private const float ProbeDepth = 4f;

        /// <summary>Fewer columns than this landing on a surface means the room is not measurable.</summary>
        private const int MinColumns = 3;

        /// <summary>
        ///     Shared hit buffer, so a bulk generation does not allocate once per column. The editor calls
        ///     this on one thread only.
        /// </summary>
        private static readonly RaycastHit[] Buffer = new RaycastHit[16];

        /// <summary>
        ///     The Y a prop should stand on in this room, in the same frame as
        ///     <paramref name="authoredFloorY"/>.
        /// </summary>
        /// <param name="root">The staged building root, mapping the room's local frame to world.</param>
        /// <param name="interior">Room interior in the building's local XZ, as <c>x = X</c> and <c>y = Z</c>.</param>
        /// <param name="authoredFloorY">The volume's own floor plane, returned unchanged when nothing is found.</param>
        /// <param name="columnsHit">How many probe columns landed on a surface. 0 means unmeasurable.</param>
        public static float ResolveFloorY(
            Transform root, in Rect interior, float authoredFloorY, out int columnsHit)
        {
            // A RAYCAST DOES NOT SEE A TRANSFORM THAT MOVED THIS FRAME. Unity leaves
            // Physics.autoSyncTransforms off, so a building that was just moved or instantiated still answers
            // to its OLD position until the physics scene syncs. Measured: a staged building slid 30 m along
            // +X returned every column as a miss, the probe fell back to the volume's plane, and every prop
            // was placed 0.10 m inside the floor — a silent wrong answer rather than a visible failure.
            Physics.SyncTransforms();

            var samples = new float[GridSize * GridSize];
            var found = 0;

            for (var u = 0; u < GridSize; u++)
            for (var v = 0; v < GridSize; v++)
            {
                // Inset from the walls, so a column lands on floor rather than on wall or skirting.
                var x = Mathf.Lerp(interior.xMin, interior.xMax, (u + 1f) / (GridSize + 1f));
                var z = Mathf.Lerp(interior.yMin, interior.yMax, (v + 1f) / (GridSize + 1f));

                if (TrySampleColumn(root, x, z, authoredFloorY, out var surface))
                    samples[found++] = surface;
            }

            columnsHit = found;
            if (found < MinColumns)
                return authoredFloorY;

            System.Array.Sort(samples, 0, found);
            return samples[found / 2];
        }

        /// <summary>The highest surface in the column that could be this room's floor.</summary>
        private static bool TrySampleColumn(
            Transform root, float x, float z, float authoredFloorY, out float surface)
        {
            surface = 0f;

            var probe = root == null ? new Vector3(x, authoredFloorY, z) : root.TransformPoint(new Vector3(x, authoredFloorY, z));

            var count = Physics.RaycastNonAlloc(
                new Vector3(probe.x, probe.y + ProbeAbove, probe.z), Vector3.down, Buffer, ProbeDepth,
                ~0, QueryTriggerInteraction.Ignore);

            var best = float.MinValue;
            for (var i = 0; i < count; i++)
            {
                var delta = Buffer[i].point.y - probe.y;
                if (delta > MaxLift || delta < -MaxLift)
                    continue;

                best = Mathf.Max(best, Buffer[i].point.y);
            }

            if (best == float.MinValue)
                return false;

            surface = best;
            return true;
        }
    }
}
#endif
