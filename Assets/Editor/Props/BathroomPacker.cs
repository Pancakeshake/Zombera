#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The bathroom-shaped entry point to <see cref="RoomPropPlacer"/>, kept because the building
    ///     generator and its test suite are pinned to this exact signature.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THIS CLASS NO LONGER CONTAINS ANY PACKING LOGIC. It was the original bathroom packer; it now
    ///     forwards to the room-agnostic placer with the bathroom's own role order, clearances and measured
    ///     catalog, so the interactive placement tool and the generator cannot drift apart by solving the
    ///     same problem twice.
    ///     </para>
    ///     <para>
    ///     New work should call <see cref="RoomPropPlacer"/> with a <see cref="RoomPlacementRequest"/> and a
    ///     <see cref="RoomPropPalette"/>. This exists for the call sites that were written before palettes
    ///     did, and for the geometry tests that pin the placer's behaviour.
    ///     </para>
    /// </remarks>
    public static class BathroomPacker
    {
        /// <summary>Clear space left between two adjacent modules along a run.</summary>
        internal const float ModuleGap = RoomPropPlacer.DefaultModuleGap;

        /// <summary>Space kept between a module and a room corner.</summary>
        internal const float EndInset = RoomPropPlacer.DefaultEndInset;

        /// <summary>Half-width of the zone kept clear around a window, for wall clutter only.</summary>
        internal const float WindowBand = RoomPropPlacer.DefaultWindowBand;

        /// <summary>Builds every wall of the room as a run, in the order -Z, +X, +Z, -X.</summary>
        internal static List<WallRun> BuildWallRuns(in Rect interior) =>
            RoomPropPlacer.BuildWallRuns(interior);

        /// <summary>The stretch of a wall's run a doorway occupies.</summary>
        internal static bool TryGetDoorInterval(
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float band, out float from, out float to) =>
            RoomPropPlacer.TryGetDoorInterval(run, doorways, band, out from, out to);

        /// <summary>True when a doorway leaves no usable run on this wall at all.</summary>
        internal static bool IsWallBlocked(
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float band) =>
            RoomPropPlacer.IsWallBlocked(run, doorways, band);

        /// <summary>The longest clear stretch of this wall's run, and its bounds.</summary>
        /// <remarks>
        ///     The front-strip clearance is passed as 0: this is the LEGACY entry point, kept so the callers that
        ///     already use it keep the behaviour they were written against. The placer's own path reaches the same
        ///     function through <c>RoomPlacementRequest</c>, where the strip is set.
        /// </remarks>
        internal static bool TryGetFreeInterval(
            in WallRun run, IReadOnlyList<RoomDoorway> doorways, float band,
            out float freeFrom, out float freeTo) =>
            RoomPropPlacer.TryGetFreeInterval(run, doorways, band, 0f, out freeFrom, out freeTo);

        /// <summary>True when a span of a wall's run overlaps any window's keep-clear zone.</summary>
        internal static bool OverlapsWindow(
            in WallRun run, float from, float to, IReadOnlyList<RoomWindow> windows, float band) =>
            RoomPropPlacer.OverlapsWindow(run, from, to, windows, band);

        /// <summary>
        ///     Packs the bathroom fixture catalog onto the longest wall no doorway touches.
        /// </summary>
        /// <returns>
        ///     False when the room cannot hold all three required roles, in which case NOTHING is placed —
        ///     a bathroom with a bath and no toilet reads as broken, so a partial set is worse than an
        ///     empty room, and the caller leaves the room bare on failure.
        /// </returns>
        internal static bool TryPack(
            in Rect interior,
            IReadOnlyList<RoomDoorway> doorways,
            float doorBand,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into,
            out string reason,
            int seed = 0)
        {
            return TryPack(interior, doorways, doorBand, null, WindowBand, catalog, into, out reason, seed);
        }

        /// <summary>
        ///     Packs the bathroom fixture catalog, keeping WALL CLUTTER clear of windows.
        /// </summary>
        /// <param name="windows">
        ///     Wall openings that wall clutter must avoid. Fixtures standing on the floor ignore them — a
        ///     vanity under a window is normal, a towel rail across one is not.
        /// </param>
        /// <param name="windowBand">Half-width of the zone that must stay clear around each window.</param>
        /// <param name="seed">
        ///     Chooses among equally good walls and modules so two rooms of the same footprint can differ.
        ///     Left at 0 the pack is deterministic, which is what the geometry tests rely on. Defaulted and
        ///     placed after <c>reason</c> so every existing call site — the generator and the test suite —
        ///     keeps compiling unchanged.
        /// </param>
        internal static bool TryPack(
            in Rect interior,
            IReadOnlyList<RoomDoorway> doorways,
            float doorBand,
            IReadOnlyList<RoomWindow> windows,
            float windowBand,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into,
            out string reason,
            int seed = 0)
        {
            var request = new RoomPlacementRequest
            {
                Interior = interior,
                DoorBand = doorBand,
                WindowBand = windowBand,
                ModuleGap = ModuleGap,
                EndInset = EndInset,
                FreestandingGap = BathroomModuleCatalog.FreestandingGap,
                WallBackGap = BathroomModuleCatalog.WallBackGap,
                MaxAccessories = 2,
                Label = "bathroom",
                Seed = seed,
            };

            if (doorways != null)
                for (var i = 0; i < doorways.Count; i++)
                    request.Doorways.Add(doorways[i]);

            if (windows != null)
                for (var i = 0; i < windows.Count; i++)
                    request.Windows.Add(windows[i]);

            return RoomPropPlacer.TryPack(
                request, catalog, BathroomModuleCatalog.RequiredOrder, BathroomModuleCatalog.OptionalOrder,
                into, out reason);
        }
    }
}
#endif
