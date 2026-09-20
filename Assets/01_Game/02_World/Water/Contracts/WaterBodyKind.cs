namespace Zombera.World.Ocean
{
    /// <summary>
    /// Which kind of generated water body a query hit.
    /// </summary>
    /// <remarks>
    ///     Distinct from <c>WorldWaterClass</c>, which classifies a CELL of the hydrology planning raster
    ///     (including <c>None</c>). This enum names a rendered BODY, and every rendered body is one of exactly
    ///     three kinds - there is no "none" because a miss is reported by
    ///     <see cref="IWorldWaterVolumeQuery.TrySample"/> returning false, not by a sentinel member.
    ///     <para>
    ///     The numeric values are the query PRIORITY order, lowest first, and that ordering is deliberate:
    ///     where generated footprints overlap, the body with the higher value wins. A river mouth that runs into
    ///     a lake is river water (it has flow and a direction); a lake that meets the sea is lake water (it has a
    ///     level the ocean does not share); everything else is ocean. See
    ///     <c>WaterVolumeRegistry</c>, which relies on this ordering to resolve overlaps.
    ///     </para>
    /// </remarks>
    public enum WaterBodyKind : byte
    {
        /// <summary>The global sea surface. Lowest query priority: any inland body overrides it.</summary>
        Ocean = 0,

        /// <summary>A closed inland basin. Overrides the ocean, yields to a river.</summary>
        Lake = 1,

        /// <summary>A flowing reach. Highest query priority: it overrides both a lake and the ocean.</summary>
        River = 2
    }
}
