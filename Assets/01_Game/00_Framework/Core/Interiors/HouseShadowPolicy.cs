// Pure shadow rules for the interior cutaway: which hidden pieces may stop rendering, and which must keep
// casting so a house still blocks the sun. The host caches each renderer's original mode and applies these
// choices; nothing here touches UnityEngine, so the fallback rule is testable offline.

using System;

namespace Zombera.Interiors
{
    /// <summary>How the cutaway should drive one renderer while a house is focused.</summary>
    public enum HouseRendererMode : byte
    {
        /// <summary>Draws normally and keeps its own shadow mode: visible floors, props and stairs.</summary>
        Visible = 0,

        /// <summary>Draws normally and casts from both faces: the visible focus storey's walls.</summary>
        TwoSided = 1,

        /// <summary>Invisible but still a shadow caster: roof, upper storeys and the focus storey's ceilings.</summary>
        ShadowsOnly = 2,

        /// <summary>Fully off, shadows included: the proxy shell when the baked chunks cover the footprint.</summary>
        RenderersOff = 3,
    }

    public static class HouseShadowPolicy
    {
        private const string ShellPrefix = "ProxyMesh_Shell";
        private const string InteriorPrefix = "ProxyMesh_Interior";
        private const string WallsFolder = "Walls";

        /// <summary>
        ///     True when the loaded roof chunk plus the focus storey's ceilings already close the footprint, so
        ///     the proxy shell may stop casting. Missing either one means the shell is the only cap and must
        ///     stay a shadow caster, otherwise the sun shines straight into the cutaway.
        /// </summary>
        public static bool ShellMayStopCasting(bool hasRoofChunk, bool focusStoreyHasCeiling) =>
            hasRoofChunk && focusStoreyHasCeiling;

        /// <summary>Mode for a proxy renderer. Interior floors/partitions are always off; shell follows coverage.</summary>
        public static HouseRendererMode ProxyMode(string rendererName, bool hasRoofChunk, bool focusStoreyHasCeiling)
        {
            if (IsProxyInterior(rendererName)) return HouseRendererMode.RenderersOff;
            return ShellMayStopCasting(hasRoofChunk, focusStoreyHasCeiling)
                ? HouseRendererMode.RenderersOff
                : HouseRendererMode.ShadowsOnly;
        }

        /// <summary>
        ///     Mode for a whole chunk that is not the focus storey. The roof and every storey above the focus
        ///     must keep casting; storeys below it are not between the sun and the room and can be fully off.
        /// </summary>
        public static HouseRendererMode HiddenChunkMode(int chunkStorey, int focusStorey, bool isRoof)
        {
            if (isRoof) return HouseRendererMode.ShadowsOnly;
            return chunkStorey > focusStorey ? HouseRendererMode.ShadowsOnly : HouseRendererMode.RenderersOff;
        }

        /// <summary>Mode for one piece of the visible focus storey: ceilings cast invisibly, walls draw two-sided.</summary>
        public static HouseRendererMode FocusPieceMode(bool isCeiling, bool isWall)
        {
            if (isCeiling) return HouseRendererMode.ShadowsOnly;
            return isWall ? HouseRendererMode.TwoSided : HouseRendererMode.Visible;
        }

        /// <summary>
        ///     True for geometry under the generator's "Walls" folder. Floors, stairs and props stay in their
        ///     normal shadow mode; only walls need both faces so a wall lit from behind still blocks.
        /// </summary>
        public static bool IsWallPath(string hierarchyPathOrName)
        {
            if (string.IsNullOrEmpty(hierarchyPathOrName)) return false;

            var start = 0;
            while (start < hierarchyPathOrName.Length)
            {
                var end = hierarchyPathOrName.IndexOf('/', start);
                if (end < 0) end = hierarchyPathOrName.Length;
                if (end - start == WallsFolder.Length
                    && string.CompareOrdinal(hierarchyPathOrName, start, WallsFolder, 0, WallsFolder.Length) == 0)
                    return true;
                start = end + 1;
            }

            return false;
        }

        public static bool IsProxyShell(string rendererName) =>
            rendererName != null && rendererName.StartsWith(ShellPrefix, StringComparison.Ordinal);

        public static bool IsProxyInterior(string rendererName) =>
            rendererName != null && rendererName.StartsWith(InteriorPrefix, StringComparison.Ordinal);
    }
}
