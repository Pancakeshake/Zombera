// Mutable per-animal state; the species definition is cached here so AdvanceTo never touches the catalog.
namespace Zombera.Farming
{
    internal sealed class LivestockAnimal
    {
        public LivestockAnimal(long animalId, LivestockSpecies species, long penId, double nowHours)
        {
            AnimalId = animalId;
            Species = species;
            PenId = penId;
            LastUpdatedHours = nowHours;
            EmptySinceHours = species != null && species.FeedKgPerDay > 0f ? nowHours : -1d;
        }

        public long AnimalId { get; }

        public LivestockSpecies Species { get; }

        public long PenId { get; }

        public float FedKg { get; set; }

        public float WaterL { get; set; }

        public double ProductFraction { get; set; }

        // Absolute hour the fed buffer last reached zero; -1 means the animal is not out of feed.
        public double EmptySinceHours { get; set; }

        public double LastUpdatedHours { get; set; }

        public float MaxFedKg
        {
            get { return (float)(LivestockHerd.BufferDays * Species.FeedKgPerDay); }
        }

        public float MaxWaterL
        {
            get { return (float)(LivestockHerd.BufferDays * Species.WaterLPerDay); }
        }
    }
}
