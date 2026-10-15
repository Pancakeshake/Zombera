#if UNITY_EDITOR
namespace Zombera.Editor
{
    /// <summary>
    ///     The room rules that apply to a LIVING ROOM and to nothing else: its seating is arranged as a spread
    ///     that faces the television.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A ROOM-NAME GATE, exactly like <c>ApplyBedroomArchetype</c> next door, and for the same reason: what
    ///     makes a lounge a lounge is not a property of any one prop. Every seat in this pack is a
    ///     <see cref="RoomPropRole.Seating" /> and every low table is a <see cref="RoomPropRole.Table" />; a
    ///     dining room has the same two roles and must not be arranged around a screen, because it has no screen.
    ///     The fact that decides it is that the room IS a living room.
    ///     </para>
    ///     <para>
    ///     IT SETS ROLES AND NOT POSITIONS. The placer is handed "arrange the Seating around the Table", and it is
    ///     <c>RoomPropPlacer.Lounge</c> that decides which spread, where each seat goes, and whether it fits — so
    ///     the whole arrangement stays testable without a scene, the way the seating rule and the randomisation
    ///     suite already are.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacementTool
    {
        private static void ApplyLivingRoomArchetype(RoomScan.RoomCandidate room, ref RoomPlacementRequest request)
        {
            if (room == null)
                return;

            ApplyLivingRoomArchetype(room.RoomName, ref request);
        }

        /// <summary>
        ///     The same rule, keyed on the room's NAME rather than on a scanned candidate, so the building
        ///     generator can apply it too.
        /// </summary>
        /// <remarks>
        ///     THE GENERATOR PATH WAS MISSING THIS ENTIRELY, and it is the difference between a furnished living
        ///     room and a bare one. <c>ArrangeLounge</c> returns immediately unless LoungeRole differs from
        ///     LoungeFocusRole, so a request built without these two roles carries NO LOUNGE GROUP and never
        ///     draws a spread or an assembled shape at all — the room got its tables and its accessories and
        ///     nothing to sit on. It is a room-name gate and needs nothing but the name, which is why it can be
        ///     shared rather than duplicated.
        /// </remarks>
        internal static void ApplyLivingRoomArchetype(string roomName, ref RoomPlacementRequest request)
        {
            if (!IsLivingRoom(roomName))
                return;

            request.LoungeRole = RoomPropRole.Seating;
            request.LoungeFocusRole = RoomPropRole.Table;
        }

        /// <summary>
        ///     True for a room the generator calls a living room.
        /// </summary>
        /// <remarks>
        ///     BOTH NAMES THE GENERATOR USES. <c>RoomType.LivingRoom</c> is reached from the name "Lounge" as well
        ///     as from "LivingRoom" — <c>RoomTypeFromName</c> maps them together — so a gate that only looked for
        ///     "LivingRoom" would silently skip every lounge-named room, which is the failure mode this project
        ///     has already had once with a room's type being discarded in favour of its label.
        /// </remarks>
        private static bool IsLivingRoom(string roomName)
        {
            if (string.IsNullOrEmpty(roomName))
                return false;

            return roomName.IndexOf("LivingRoom", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                   roomName.IndexOf("Lounge", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
#endif
