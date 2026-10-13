using UnityEngine;

namespace Zombera.Data
{
    /// <summary>
    /// Which wall of a room a hand-authored layout was drawn against.
    /// </summary>
    /// <remarks>
    /// Named by the AXIS the wall lies on rather than by compass direction, because the
    /// generator's grid has no global orientation — a wall is only ever "the one at min Z".
    /// <see cref="Zombera.Editor.RoomLayoutFitter"/> uses this to rotate a layout onto the
    /// wall the room's doorway actually sits in.
    /// </remarks>
    public enum DoorWall
    {
        /// <summary>Wall at minimum X.</summary>
        MinX = 0,

        /// <summary>Wall at maximum X.</summary>
        MaxX = 1,

        /// <summary>Wall at minimum Z.</summary>
        MinZ = 2,

        /// <summary>Wall at maximum Z.</summary>
        MaxZ = 3,
    }

    /// <summary>
    /// Describes a hand-authored room arrangement placed as a single prefab — a "layout set".
    /// Lives on the layout prefab's root, alongside the furniture the layout arranges.
    /// </summary>
    /// <remarks>
    /// <para>
    /// WHY THIS IS A RUNTIME TYPE, like <see cref="RoomVolume"/> and not an editor utility: it is
    /// attached to a prefab that ships inside a generated building, so it has to exist in the
    /// player build. An editor-only assembly cannot declare it.
    /// </para>
    /// <para>
    /// ANCHOR CONVENTION, which the placer relies on and which every layout must follow:
    /// the prefab origin is the CENTROID of the room's interior rectangle with <c>y = 0</c> at
    /// floor level. Centroid rather than a corner because the placer rotates the whole stamp
    /// onto the doorway's wall, and a corner anchor would swing the layout out of the room.
    /// A centroid anchor is rotation-invariant for a square room, so one prefab serves all four
    /// door walls.
    /// </para>
    /// <para>
    /// Fixtures inside the layout are positioned using their own MEASURED local bounds, not their
    /// pivots. The furniture pack places each pivot at a different point inside its fixture's
    /// geometry — a shower's back edge is 0.48 m behind its pivot while a toilet's bowl reaches
    /// 0.25 m in front of it — so pivot-relative placement sinks fixtures into walls. Measured
    /// per-family offsets are recorded in <c>artifacts/bathroom-props.txt</c>.
    /// </para>
    /// </remarks>
    public sealed class RoomLayoutSet : MonoBehaviour
    {
        [Tooltip("Cells this layout covers in X. The room's interior must be square for rotation to fit.")]
        [Min(1)] public int cellsX = 1;

        [Tooltip("Cells this layout covers in Z.")]
        [Min(1)] public int cellsZ = 1;

        [Tooltip("Wall this layout was drawn against. The placer rotates the stamp so this wall " +
                 "lands on the wall the room's doorway is in.")]
        public DoorWall authoredDoorWall = DoorWall.MinZ;

        [Tooltip("Radius (m) kept clear around the room's interior doorway. Must contain no fixture.")]
        [Min(0f)] public float doorClearanceRadius = 1f;

        [Tooltip("Margin (m) kept between fixture geometry and the room's walls. Matches the " +
                 "generator's roomMargin so authored and runtime bounds agree.")]
        [Min(0f)] public float footprintMargin = 0.4f;

        [Tooltip("Human-readable tier name, used in generation logs.")]
        public string variantLabel = "standard";

        [Tooltip("Seat the layout against the wall OPPOSITE the room's doorway instead of on it. " +
                 "A kitchen counter run belongs there; a bathroom's fixtures belong on the door wall, " +
                 "which is why this is off by default.")]
        public bool seatOppositeDoorWall;

        /// <summary>
        /// True when this layout's authored cell footprint is square, which is what lets the
        /// placer satisfy it by rotation alone. A non-square layout would need its X and Z
        /// swapped by a 90-degree stamp, which the generator does not attempt.
        /// </summary>
        public bool IsSquare => cellsX == cellsZ;

        // Cell size is deliberately NOT baked in here. The generator owns that constant
        // (ModularSingleLevelHouseGeneratorTool.CellSize) and a second copy in a data type that
        // editor and runtime both read is exactly how the two silently drift apart.
    }
}
