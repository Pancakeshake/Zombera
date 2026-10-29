// IPopulationBedroomSource.cs
// Scope: an optional capability of a house source, not part of IPopulationHouseSource, because that interface
// lives in the Unity-free model and the plan reader needs the live house layer. A source that can name each
// archetype's bedrooms implements this; the host asks for it once during bootstrap and passes the table to the
// generator, so a live city uses the same plan bedrooms as the offline popsim2d run.

namespace Zombera.World.Population
{
    /// <summary>An <see cref="IPopulationHouseSource" /> that also knows the plan bedrooms per archetype.</summary>
    public interface IPopulationBedroomSource
    {
        /// <summary>Archetype -> bedrooms from the interior plans; empty when the source has no plans.</summary>
        HouseBedroomTable Bedrooms { get; }
    }
}
