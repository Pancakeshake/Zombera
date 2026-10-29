namespace Zombera.World.Population
{
    /// <summary>
    ///     The pedestrian body set the planner may name. It mirrors the three members the crowd catalog
    ///     exposes (<c>Count</c>, <c>BodyIdAt</c>, <c>IndexOfBodyId</c>) so the pure planner never links the
    ///     Unity crowd assembly, and the offline tests can use a fixed sixteen-body list.
    /// </summary>
    public interface IPopulationBodyCatalog
    {
        /// <summary>Number of bodies a person may be assigned; 0 disables crowd/zombie materialisation.</summary>
        int Count { get; }

        /// <summary>Stable body id at <paramref name="index" />, or null when the index is invalid.</summary>
        string BodyIdAt(int index);

        /// <summary>Index of a body id, or -1 when it is not in this catalog.</summary>
        int IndexOfBodyId(string bodyId);
    }
}
