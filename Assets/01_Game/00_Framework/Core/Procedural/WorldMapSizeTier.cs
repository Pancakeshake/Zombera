namespace Zombera.Core
{
    /// <summary>Finite world size tier chosen at New Game.</summary>
    /// <remarks>
    ///     ONLY <see cref="Large"/> IS USED. Small and Medium are retained purely as enum VALUES, never as choices:
    ///     the tier is serialized as its byte in <c>WorldSaveData</c>, so renumbering these members would silently
    ///     reinterpret every existing save. Every production default, every tier switch that sizes the world, and
    ///     the New Game dropdown all resolve to Large; the two smaller members exist so old saves still load.
    /// </remarks>
    public enum WorldMapSizeTier : byte
    {
        Small = 0,
        Medium = 1,
        Large = 2
    }

    public static class WorldMapSizeTierDefaults
    {
        /// <summary>
        ///     The one tier the game and the dev hub build. Read this rather than writing
        ///     <c>WorldMapSizeTier.Large</c> at a call site, so "which tier do we actually ship" has one answer.
        /// </summary>
        public const WorldMapSizeTier Default = WorldMapSizeTier.Large;

        /// <summary>Dropdown option count for the New Game size selector: Large only.</summary>
        public const int SelectableOptionCount = 1;
    }
}
