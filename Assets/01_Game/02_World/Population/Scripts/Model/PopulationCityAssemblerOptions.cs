namespace Zombera.World.Population
{
    /// <summary>
    ///     The assembler's tunable rule set. The runtime host passes its serialized values through this type and
    ///     the offline tools/tests pass their own, so the model keeps no scene or asset dependency.
    /// </summary>
    public sealed class PopulationCityAssemblerOptions
    {
        /// <summary>
        ///     A house outside every padded settlement rectangle joins the nearest site when the distance from the
        ///     house to that rectangle's edge is at most this many metres. 0 (or less) disables attachment.
        /// </summary>
        public const float DefaultStrayAttachMaxMeters = 100f;

        /// <summary>Stray attachment radius; <see cref="DefaultStrayAttachMaxMeters" /> by default.</summary>
        public float StrayAttachMaxMeters = DefaultStrayAttachMaxMeters;
    }
}
