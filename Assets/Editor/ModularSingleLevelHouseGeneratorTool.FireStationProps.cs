#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    /// <summary>
    ///     Fire-station prop choices. The shared Bedroom palette packs a bed plus six storage pieces into the
    ///     2x1 bunks, and the Workshop palette puts an unfolded ladder across its door; fire keeps one cot and
    ///     one folded ladder instead of changing either shared palette.
    /// </summary>
    internal static class FireStationProps
    {
        /// <summary>
        ///     Applies the fire choice to one room. <paramref name="isFireStation" /> gates the room-name match
        ///     so no other building type can reach it; the generator passes the fire template, the lab passes
        ///     its fire legend.
        /// </summary>
        internal static void Apply(bool isFireStation, string roomKey, RoomPlacementRequest request,
            List<RoomPropModule> modules, ref IReadOnlyList<RoomPropRole> required,
            ref IReadOnlyList<RoomPropRole> optional)
        {
            if (!isFireStation || roomKey == null)
                return;

            if (IsBunk(roomKey))
            {
                Keep(modules, module => module.Role == RoomPropRole.Sleeping &&
                                        module.Prefab.StartsWith("Cot_", StringComparison.Ordinal));
                Centre(modules);
                ResetBedroomRules(request);
                required = new[] { RoomPropRole.Sleeping };
                optional = Array.Empty<RoomPropRole>();
                request.FillRoles.Clear();
                request.PropBudget = 1;
                request.MaxAccessories = 0;
                return;
            }

            if (!string.Equals(roomKey, "Workshop", StringComparison.OrdinalIgnoreCase))
                return;
            Keep(modules, module => module.Role == RoomPropRole.Accessory &&
                                    module.Prefab.IndexOf("Folded", StringComparison.Ordinal) >= 0);
            required = Array.Empty<RoomPropRole>();
            optional = new[] { RoomPropRole.Accessory };
            request.FillRoles.Clear();
            request.PropBudget = 1;
            request.MaxAccessories = 1;
        }

        private static bool IsBunk(string roomKey) =>
            string.Equals(roomKey, "Bedroom", StringComparison.OrdinalIgnoreCase) ||
            roomKey.StartsWith("Bunk room", StringComparison.OrdinalIgnoreCase);

        /// <summary>Clears the bedroom archetype's role filters so they cannot re-filter the fire cot.</summary>
        private static void ResetBedroomRules(RoomPlacementRequest request)
        {
            request.RolePrefixes.Clear();
            request.RoleExcludes.Clear();
            request.PreferredGroups.Clear();
            request.Attachments.Clear();
            request.BedsidePrefix = null;
            request.BedsideAnchorPrefix = null;
        }

        private static void Keep(List<RoomPropModule> modules, Func<RoomPropModule, bool> keep)
        {
            for (var i = modules.Count - 1; i >= 0; i--)
                if (!keep(modules[i]))
                    modules.RemoveAt(i);
        }

        /// <summary>A centred cot keeps the doorway corner free, where a wall-backed one lands in the swing.</summary>
        private static void Centre(List<RoomPropModule> modules)
        {
            for (var i = 0; i < modules.Count; i++)
            {
                var module = modules[i];
                if (module.Freestanding)
                    continue;
                modules[i] = new RoomPropModule(module.Prefab, module.Role, module.Run, module.Protrusion,
                    module.BehindPivot, module.BelowPivot, module.WallBacked, module.MountHeight, module.Guid,
                    module.MinAlongRun, module.MaxAlongRun, module.MinDepth, module.MaxDepth,
                    module.FrontIsNegativeZ, freestanding: true);
            }
        }
    }
}
#endif
