using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>One archetype's baked bedroom count, with the plan asset it was read from.</summary>
    public readonly struct HousePlanBedrooms
    {
        public readonly int Bedrooms;
        public readonly string PlanAsset;

        public HousePlanBedrooms(int bedrooms, string planAsset)
        {
            Bedrooms = bedrooms;
            PlanAsset = planAsset;
        }
    }

    /// <summary>
    ///     Archetype -> bedrooms, read from the interior floor plans. The offline table is
    ///     <c>tools/offline/popsim2d/Inputs/house-plan-bedrooms.json</c>; the Unity side builds the same
    ///     table at runtime from each <c>HousePlanAsset</c> (room names containing "Bedroom"). Pure C#, so
    ///     both sides run this one lookup.
    /// </summary>
    public sealed class HouseBedroomTable
    {
        private readonly Dictionary<string, HousePlanBedrooms> _byArchetype =
            new(StringComparer.Ordinal);

        public static HouseBedroomTable Empty => new();

        public int Count => _byArchetype.Count;

        /// <summary>Adds or replaces an entry. A null or blank archetype is ignored.</summary>
        public void Add(string archetype, int bedrooms, string planAsset)
        {
            if (string.IsNullOrEmpty(archetype)) return;
            _byArchetype[archetype] = new HousePlanBedrooms(bedrooms, planAsset);
        }

        public bool TryGet(string archetype, out HousePlanBedrooms record)
        {
            if (!string.IsNullOrEmpty(archetype)) return _byArchetype.TryGetValue(archetype, out record);
            record = default;
            return false;
        }

        /// <summary>True only when the plan reports at least one bedroom; an empty plan is a miss.</summary>
        public bool TryGetBedrooms(string archetype, out int bedrooms)
        {
            if (TryGet(archetype, out var record) && record.Bedrooms > 0)
            {
                bedrooms = record.Bedrooms;
                return true;
            }

            bedrooms = 0;
            return false;
        }

        /// <summary>Archetype keys in ordinal order, for a deterministic report.</summary>
        public List<string> Archetypes()
        {
            var keys = new List<string>(_byArchetype.Keys);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }
    }
}
