#if UNITY_EDITOR
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The CENTRED-ROLE rule: a role the room is arranged around goes in the middle of its wall run rather
    ///     than against the end of it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THIS IS A LAYOUT RULE, NOT A CLEARANCE, which is why it lives apart from the constraint checks that
    ///     only ever say yes or no. Every clearance in the pack can pass while a room is still arranged wrongly:
    ///     a table in a corner is inside the room, clear of the doorway and not touching anything — and it is
    ///     still the wrong place for the one piece the seating is aimed at.
    ///     </para>
    ///     <para>
    ///     IT MOVES THE FIRST MODULE ON A WALL AND NOTHING ELSE. The rest of the run is laid out from wherever
    ///     that lands, so a table with something beside it stays one arrangement. Moving each centred piece
    ///     independently would leave gaps in the middle of a run.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>True when the request asks for this role to be centred on its run.</summary>
        /// <remarks>
        ///     Parsed by NAME rather than by index, the way every other role list in this pack is, so a role
        ///     inserted into the middle of the enum cannot silently re-point a palette. An unparseable token is
        ///     skipped: a typo that centred nothing is far better than a typo that centred the wrong role.
        /// </remarks>
        private static bool IsCentredRole(in RoomPlacementRequest request, RoomPropRole role)
        {
            if (string.IsNullOrWhiteSpace(request.CentredRoles))
                return false;

            foreach (var token in request.CentredRoles.Split(','))
            {
                var trimmed = token.Trim();
                if (trimmed.Length > 0 && System.Enum.TryParse(trimmed, true, out RoomPropRole named) &&
                    named == role)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     How far in from the anchored end a centred module's slab starts, so the module ends up in the
        ///     middle of the run without coming within <see cref="RoomPlacementRequest.CornerClearance" /> of
        ///     either end.
        /// </summary>
        /// <remarks>
        ///     A RUN TOO SHORT FOR THE CLEARANCE STILL CENTRES. Clamping to an inverted interval would fail the
        ///     room outright, and a small room is exactly where a screen in the corner does the most damage — so
        ///     the clearance gives way and the piece takes the middle of what there is.
        /// </remarks>
        private static float CentredOffset(
            in RoomPlacementRequest request, in WallRun run, in RoomPropModule module,
            float freeFrom, float freeTo, bool anchorAtStart)
        {
            var footprint = module.FootprintOn(run.RunsAlongX);
            var clearance = Mathf.Max(0f, request.CornerClearance);

            var lo = freeFrom + clearance;
            var hi = freeTo - clearance - footprint;

            var centred = (freeFrom + freeTo - footprint) * 0.5f;
            var low = hi < lo ? freeFrom + Mathf.Max(0f, (freeTo - freeFrom - footprint) * 0.5f)
                              : Mathf.Clamp(centred, lo, hi);

            return anchorAtStart ? low - freeFrom : freeTo - footprint - low;
        }
    }
}
#endif
