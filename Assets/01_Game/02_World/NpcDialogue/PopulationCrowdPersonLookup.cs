// Scope: the Unity-side adapter from PopulationService's read model to the crowd profile source's facts.
using Zombera.World.Population;

namespace Zombera.Social
{
    /// <summary>
    ///     Reads one population record. Must not throw when the population service is absent or has no such
    ///     person: the source then generates a crowd civilian ("person gone").
    /// </summary>
    public sealed class PopulationCrowdPersonLookup : ICrowdPersonLookup
    {
        public bool TryGetPerson(int personId, out CrowdPersonFacts facts)
        {
            facts = default(CrowdPersonFacts);
            var service = PopulationService.Instance;
            if (service == null || personId < 0) return false;
            if (!service.TryGetPerson(personId, out var view)) return false;

            facts = new CrowdPersonFacts(
                view.PersonId,
                view.CityName,
                view.BodyId,
                view.Occupation == PersonOccupation.Police,
                (int)view.Wealth,
                (int)view.State);
            return true;
        }
    }
}
