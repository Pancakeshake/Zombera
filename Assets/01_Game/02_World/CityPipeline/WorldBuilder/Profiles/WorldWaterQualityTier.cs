namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Presentation tier for the owned water system.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Declared in the City assembly beside <see cref="WorldWaterProfile"/> because the profile is a City type and
    ///     the water rendering assembly is downstream of City, not the other way round.
    ///     </para>
    ///     <para>
    ///     The tier changes ONLY how much water rendering costs: how many wave components are drawn, how many normal
    ///     detail octaves are sampled, and whether refraction runs. It deliberately does not change the wave parameters
    ///     gameplay queries read, so a query answer is never a function of a graphics setting - which would make a
    ///     physics bug depend on a player's quality choice.
    ///     </para>
    /// </remarks>
    public enum WorldWaterQualityTier : byte
    {
        Low = 0,
        Medium = 1,
        High = 2
    }
}
