// PersonOccupation.cs
// Scope: a record's occupation. Append-only: a later value must never renumber an earlier one, because the
// column is part of the generated city and nothing in the save encodes it. Unity-free on purpose.

namespace Zombera.World.Population
{
    /// <summary>
    ///     What a record does for a living. <see cref="Police" /> officers are also residents and keep the same
    ///     <see cref="PopulationStore.PersonId" />; their station is derived at generation, never saved.
    /// </summary>
    public enum PersonOccupation : byte
    {
        None = 0,
        Police = 1
    }
}
