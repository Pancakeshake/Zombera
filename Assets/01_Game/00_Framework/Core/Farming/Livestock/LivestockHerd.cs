// Pure livestock herd: lazy buffers over absolute game hours, products collected per pen, save/restore.
// No per-frame work and no allocation in AdvanceTo; a backward clock rebases like FarmField.
using System;
using System.Collections.Generic;

namespace Zombera.Farming
{
    public sealed partial class LivestockHerd
    {
        public const double BufferDays = 2d;
        public const double StarvationHours = 24d;
        public const double MaxCatchUpHours = FarmRules.HoursPerDay * 30d;

        private const double WholeUnitEpsilon = 1e-9d;
        private const double MaxFraction = 0.9999999d;

        private readonly LivestockCatalog _catalog;
        private readonly Dictionary<long, LivestockAnimal> _animals = new Dictionary<long, LivestockAnimal>();
        private readonly Dictionary<long, Dictionary<string, int>> _penProducts =
            new Dictionary<long, Dictionary<string, int>>();

        public LivestockHerd(LivestockCatalog catalog = null)
        {
            _catalog = catalog;
        }

        public int Count
        {
            get { return _animals.Count; }
        }

        public bool Add(long animalId, string speciesId, long penId, double nowHours)
        {
            if (_animals.ContainsKey(animalId))
            {
                return false;
            }

            LivestockSpecies species;
            if (_catalog == null || !_catalog.TryGet(speciesId, out species))
            {
                return false;
            }

            _animals.Add(animalId, new LivestockAnimal(animalId, species, penId, nowHours));
            return true;
        }

        public bool Remove(long animalId)
        {
            return _animals.Remove(animalId);
        }

        public bool Feed(long animalId, float kg, double nowHours)
        {
            if (kg <= 0f)
            {
                return false;
            }

            LivestockAnimal animal;
            if (!_animals.TryGetValue(animalId, out animal))
            {
                return false;
            }

            AdvanceAnimal(animal, nowHours);
            if (animal.Species.FeedKgPerDay <= 0f)
            {
                return true;
            }

            animal.FedKg = Clamp(animal.FedKg + kg, animal.MaxFedKg);
            animal.EmptySinceHours = -1d;
            return true;
        }

        public bool Water(long animalId, float litres, double nowHours)
        {
            if (litres <= 0f)
            {
                return false;
            }

            LivestockAnimal animal;
            if (!_animals.TryGetValue(animalId, out animal))
            {
                return false;
            }

            AdvanceAnimal(animal, nowHours);
            if (animal.Species.WaterLPerDay <= 0f)
            {
                return true;
            }

            animal.WaterL = Clamp(animal.WaterL + litres, animal.MaxWaterL);
            return true;
        }

        public void AdvanceTo(double nowHours)
        {
            foreach (var animal in _animals.Values)
            {
                AdvanceAnimal(animal, nowHours);
            }
        }

        public int TakeProducts(long penId, List<LivestockProduct> into)
        {
            if (into == null)
            {
                return 0;
            }

            Dictionary<string, int> counts;
            if (!_penProducts.TryGetValue(penId, out counts))
            {
                return 0;
            }

            var total = 0;
            foreach (var pair in counts)
            {
                if (pair.Value <= 0)
                {
                    continue;
                }

                into.Add(new LivestockProduct(pair.Key, pair.Value));
                total += pair.Value;
            }

            _penProducts.Remove(penId);
            return total;
        }

        public double DaysUnfed(long animalId, double nowHours)
        {
            LivestockAnimal animal;
            if (!_animals.TryGetValue(animalId, out animal) || animal.FedKg > 0f || animal.EmptySinceHours < 0d)
            {
                return 0d;
            }

            var days = (nowHours - animal.EmptySinceHours) / FarmRules.HoursPerDay;
            return days < 0d ? 0d : days;
        }

        public float FedKgOf(long animalId)
        {
            LivestockAnimal animal;
            return _animals.TryGetValue(animalId, out animal) ? animal.FedKg : 0f;
        }

        public float WaterLOf(long animalId)
        {
            LivestockAnimal animal;
            return _animals.TryGetValue(animalId, out animal) ? animal.WaterL : 0f;
        }

        public double ProductFractionOf(long animalId)
        {
            LivestockAnimal animal;
            return _animals.TryGetValue(animalId, out animal) ? animal.ProductFraction : 0d;
        }

        public int ProductCountOf(long penId, string itemId)
        {
            Dictionary<string, int> counts;
            if (string.IsNullOrEmpty(itemId) || !_penProducts.TryGetValue(penId, out counts))
            {
                return 0;
            }

            int count;
            return counts.TryGetValue(itemId, out count) ? count : 0;
        }

        private void AdvanceAnimal(LivestockAnimal animal, double nowHours)
        {
            if (nowHours < animal.LastUpdatedHours)
            {
                animal.LastUpdatedHours = nowHours;
                return;
            }

            var elapsed = nowHours - animal.LastUpdatedHours;
            animal.LastUpdatedHours = nowHours;
            if (elapsed <= 0d)
            {
                return;
            }

            if (elapsed > MaxCatchUpHours)
            {
                elapsed = MaxCatchUpHours;
            }

            AdvanceAnimal(animal, nowHours, elapsed);
        }

        private void AdvanceAnimal(LivestockAnimal animal, double nowHours, double elapsed)
        {
            var species = animal.Species;
            var startHours = nowHours - elapsed;
            var feedHours = HoursUntilEmpty(animal.FedKg, species.FeedKgPerDay, elapsed);
            var waterHours = HoursUntilEmpty(animal.WaterL, species.WaterLPerDay, elapsed);
            var productiveHours = Math.Min(elapsed, Math.Min(feedHours, waterHours));
            if (productiveHours > 0d)
            {
                Accrue(animal, productiveHours);
            }

            var fedWasEmpty = animal.FedKg <= 0f;
            animal.FedKg = Drain(animal.FedKg, species.FeedKgPerDay, elapsed);
            animal.WaterL = Drain(animal.WaterL, species.WaterLPerDay, elapsed);
            UpdateEmptySince(animal, fedWasEmpty, startHours, feedHours, elapsed);
        }

        private void Accrue(LivestockAnimal animal, double hours)
        {
            var species = animal.Species;
            if (species.ProductsPerDay <= 0f || string.IsNullOrEmpty(species.ProductItemId))
            {
                return;
            }

            animal.ProductFraction += species.ProductsPerDay * (hours / FarmRules.HoursPerDay);
            if (animal.ProductFraction + WholeUnitEpsilon < 1d)
            {
                return;
            }

            var whole = (int)Math.Floor(animal.ProductFraction + WholeUnitEpsilon);
            animal.ProductFraction -= whole;
            if (animal.ProductFraction < 0d)
            {
                animal.ProductFraction = 0d;
            }

            AddPenProducts(animal.PenId, species.ProductItemId, whole);
        }

        private void AddPenProducts(long penId, string itemId, int whole)
        {
            if (whole <= 0)
            {
                return;
            }

            var counts = GetPenCounts(penId);
            int existing;
            counts.TryGetValue(itemId, out existing);
            counts[itemId] = existing + whole;
        }

        private Dictionary<string, int> GetPenCounts(long penId)
        {
            Dictionary<string, int> counts;
            if (_penProducts.TryGetValue(penId, out counts))
            {
                return counts;
            }

            counts = new Dictionary<string, int>(StringComparer.Ordinal);
            _penProducts.Add(penId, counts);
            return counts;
        }

        private static double HoursUntilEmpty(float buffer, float perDay, double elapsed)
        {
            if (perDay <= 0f)
            {
                return elapsed;
            }

            return buffer / (perDay / FarmRules.HoursPerDay);
        }

        private static float Drain(float buffer, float perDay, double hours)
        {
            if (perDay <= 0f || buffer <= 0f)
            {
                return buffer > 0f ? buffer : 0f;
            }

            var next = buffer - (float)(perDay * (hours / FarmRules.HoursPerDay));
            return next > 0f ? next : 0f;
        }

        private static void UpdateEmptySince(
            LivestockAnimal animal,
            bool fedWasEmpty,
            double startHours,
            double feedHours,
            double elapsed)
        {
            if (animal.FedKg > 0f || animal.Species.FeedKgPerDay <= 0f)
            {
                animal.EmptySinceHours = -1d;
                return;
            }

            if (fedWasEmpty)
            {
                if (animal.EmptySinceHours < 0d)
                {
                    animal.EmptySinceHours = animal.LastUpdatedHours;
                }

                return;
            }

            animal.EmptySinceHours = startHours + (feedHours < elapsed ? feedHours : elapsed);
        }

        private static float Clamp(float value, float max)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > max ? max : value;
        }

        private static double ClampFraction(double value)
        {
            if (value < 0d)
            {
                return 0d;
            }

            return value > MaxFraction ? MaxFraction : value;
        }
    }
}
