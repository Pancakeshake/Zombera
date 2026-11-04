// LivestockHerd save/restore half: JsonUtility rows for animal buffers, fractions and pen products.
using System;
using System.Collections.Generic;

namespace Zombera.Farming
{
    public sealed partial class LivestockHerd
    {
        public LivestockSaveData ToSave()
        {
            var animalRows = new List<LivestockAnimalSaveData>(_animals.Count);
            foreach (var animal in _animals.Values)
            {
                animalRows.Add(new LivestockAnimalSaveData
                {
                    animalId = animal.AnimalId,
                    species = animal.Species.Id,
                    penId = animal.PenId,
                    fedKg = animal.FedKg,
                    waterL = animal.WaterL,
                    productFraction = animal.ProductFraction,
                    emptySinceHours = animal.EmptySinceHours,
                    lastUpdatedHours = animal.LastUpdatedHours
                });
            }

            var penRows = new List<LivestockPenSaveData>(_penProducts.Count);
            foreach (var pen in _penProducts)
            {
                penRows.Add(CreatePenSave(pen.Key, pen.Value));
            }

            return new LivestockSaveData { animals = animalRows, pens = penRows };
        }

        public int Restore(LivestockSaveData data, LivestockCatalog catalog, List<string> warnings)
        {
            _animals.Clear();
            _penProducts.Clear();
            if (data == null)
            {
                return 0;
            }

            var warningList = warnings ?? new List<string>();
            var restored = 0;
            if (data.animals != null)
            {
                for (var i = 0; i < data.animals.Count; i++)
                {
                    if (RestoreAnimal(data.animals[i], catalog, warningList, i))
                    {
                        restored++;
                    }
                }
            }

            RestorePens(data.pens, warningList);
            return restored;
        }

        private static LivestockPenSaveData CreatePenSave(long penId, Dictionary<string, int> counts)
        {
            var rows = new List<LivestockProductSaveData>(counts.Count);
            foreach (var pair in counts)
            {
                rows.Add(new LivestockProductSaveData { itemId = pair.Key, count = pair.Value });
            }

            return new LivestockPenSaveData { penId = penId, products = rows };
        }

        private bool RestoreAnimal(
            LivestockAnimalSaveData row,
            LivestockCatalog catalog,
            List<string> warnings,
            int index)
        {
            var prefix = "livestock.animals[" + index + "]: ";
            if (row == null)
            {
                warnings.Add(prefix + "row is null");
                return false;
            }

            if (_animals.ContainsKey(row.animalId))
            {
                warnings.Add(prefix + "duplicate animalId " + row.animalId);
                return false;
            }

            LivestockSpecies species = null;
            var known = catalog != null && catalog.TryGet(row.species, out species);
            if (!known)
            {
                // Keep the row alive as an inert species: no drain, no products, and ToSave writes the id back.
                warnings.Add(prefix + "unknown species '" + row.species + "' kept inert");
                species = new LivestockSpecies(row.species, 0f, 0f, string.Empty, 0f);
            }

            var animal = new LivestockAnimal(row.animalId, species, row.penId, row.lastUpdatedHours)
            {
                FedKg = known ? Clamp(row.fedKg, (float)(BufferDays * species.FeedKgPerDay)) : NonNegative(row.fedKg),
                WaterL = known ? Clamp(row.waterL, (float)(BufferDays * species.WaterLPerDay)) : NonNegative(row.waterL),
                ProductFraction = ClampFraction(row.productFraction),
                EmptySinceHours = known ? ResolveEmptySince(row, species) : row.emptySinceHours
            };

            _animals.Add(animal.AnimalId, animal);
            return true;
        }

        private static float NonNegative(float value)
        {
            return value > 0f ? value : 0f;
        }

        private static double ResolveEmptySince(LivestockAnimalSaveData row, LivestockSpecies species)
        {
            if (row.fedKg > 0f || species.FeedKgPerDay <= 0f)
            {
                return -1d;
            }

            return row.emptySinceHours >= 0d ? row.emptySinceHours : row.lastUpdatedHours;
        }

        private void RestorePens(List<LivestockPenSaveData> rows, List<string> warnings)
        {
            if (rows == null)
            {
                return;
            }

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row == null)
                {
                    warnings.Add("livestock.pens[" + i + "]: row is null");
                    continue;
                }

                if (row.products == null)
                {
                    continue;
                }

                var counts = GetPenCounts(row.penId);
                for (var p = 0; p < row.products.Count; p++)
                {
                    RestoreProduct(counts, row.products[p], i, p, warnings);
                }
            }
        }

        private static void RestoreProduct(
            Dictionary<string, int> counts,
            LivestockProductSaveData row,
            int penIndex,
            int productIndex,
            List<string> warnings)
        {
            if (row == null || string.IsNullOrEmpty(row.itemId))
            {
                warnings.Add("livestock.pens[" + penIndex + "].products[" + productIndex + "]: itemId is required");
                return;
            }

            if (row.count <= 0)
            {
                warnings.Add("livestock.pens[" + penIndex + "].products[" + productIndex + "]: count must be positive");
                return;
            }

            int existing;
            counts.TryGetValue(row.itemId, out existing);
            counts[row.itemId] = existing + row.count;
        }
    }
}
