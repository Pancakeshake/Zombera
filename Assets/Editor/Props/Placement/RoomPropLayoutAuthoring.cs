#if UNITY_EDITOR
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Marks a saved prop-placement prefab and records how it was made, so the placement tool can
    ///     reopen a layout for hand adjustment and know which room and which props it came from.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     EDITOR-ONLY, unlike <c>RoomLayoutSet</c>. That type is read at GENERATION time and has to exist
    ///     in a player build; nothing at runtime ever asks which palette dressed a room, so this carries no
    ///     runtime cost and must not pretend to be data the game reads.
    ///     </para>
    ///     <para>
    ///     ITS PRESENCE IS ALSO THE SEARCH KEY. A folder of saved layouts is listed by asking for this
    ///     component, which is what makes "props the user hand-adjusted and saved" separable from "props
    ///     that happen to be in a prefab".
    ///     </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class RoomPropLayoutAuthoring : MonoBehaviour
    {
        [Tooltip("RoomType name this layout dresses, e.g. Bathroom.")]
        public string roomTypeName;

        [Tooltip("Room footprint this layout was authored for, in whole cells.")]
        public int cellsX = 1;

        public int cellsZ = 1;

        [Tooltip("Path of the palette used, so a later run can report when it has moved on.")]
        public string sourcePalettePath;

        [Tooltip("Wall the layout was authored against. The generator rotates the stamp onto the " +
                 "room's real doorway wall.")]
        public DoorWall authoredDoorWall = DoorWall.MinZ;

        [Tooltip("True when these positions came from the user's hand rather than the placer.")]
        public bool handAdjusted;

        [Tooltip("Human-readable tier name, used in generation logs.")]
        public string variantLabel = "packed";

        [Tooltip("Clearance (m) the placer kept around a doorway when this was generated.")]
        public float doorBand = 0.7f;

        [Tooltip("Clearance (m) the placer kept around a window when this was generated.")]
        public float windowBand = 0.7f;

        /// <summary>A label for menus, e.g. "Bathroom 1x2 (packed)".</summary>
        public string DisplayLabel =>
            $"{roomTypeName} {cellsX}x{cellsZ} ({(handAdjusted ? "hand" : "packed")})";
    }
}
#endif
