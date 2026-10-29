using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     A world save carries only the city ids next to each delta. Rebuilding the ordinal rule from those ids
    ///     must regenerate the same global person ids, with thirteen cities to make an off-by-one visible.
    /// </summary>
    [TestFixture]
    public sealed class PopulationGlobalIdSaveTests
    {
        private static readonly string[] CityIds =
        {
            "site-07", "site-02", "site-12", "site-00", "site-09", "site-04", "site-11",
            "site-01", "site-08", "site-05", "site-13", "site-03", "site-06"
        };

        [Test]
        public void SaveWithThirteenCitiesRestoresTheSameGlobalIds()
        {
            var ordinals = PopulationIds.AssignCityOrdinals(CityIds);
            var originals = new Dictionary<string, PopulationStore>();
            var deltas = new List<PopulationCityDelta>();
            for (var i = 0; i < CityIds.Length; i++)
            {
                var id = CityIds[i];
                var baseline = Generate(id, ordinals[i]);
                var store = Generate(id, ordinals[i]);
                store.State[3] = (int)PersonState.Infected;
                store.X[3] += 1.25f;
                store.Z[3] -= 0.5f;
                originals[id] = store;
                deltas.Add(new PopulationCityDelta
                {
                    CityId = id,
                    DeltaJson = PopulationDeltaCodec.Save(store, baseline, PopulationTestFixture.Seed, id)
                });
            }

            var payload = PopulationSavePayload.Save(PopulationTestFixture.Seed, 1234.5f, deltas);
            Assert.That(PopulationSavePayload.TryLoad(payload, out var loaded), Is.True);
            Assert.That(loaded.Cities.Count, Is.EqualTo(CityIds.Length));

            var loadedIds = new string[loaded.Cities.Count];
            for (var i = 0; i < loadedIds.Length; i++) loadedIds[i] = loaded.Cities[i].CityId;
            var restoredOrdinals = PopulationIds.AssignCityOrdinals(loadedIds);
            Assert.That(restoredOrdinals, Is.EqualTo(ordinals), "the saved ids must reproduce the ordinal rule");

            for (var i = 0; i < loaded.Cities.Count; i++)
            {
                var id = loadedIds[i];
                var original = originals[id];
                Assert.That(restoredOrdinals[i], Is.EqualTo(ordinals[System.Array.IndexOf(CityIds, id)]));
                var restored = Generate(id, restoredOrdinals[i]);
                PopulationDeltaCodec.Load(loaded.Cities[i].DeltaJson, restored);

                var mismatches = PopulationDeltaCodec.Compare(original, restored, out var difference);
                Assert.That(mismatches, Is.Zero, id + ": " + difference);
                Assert.That(restored.PersonCount, Is.EqualTo(original.PersonCount));
                for (var person = 0; person < original.PersonCount; person++)
                {
                    Assert.That(restored.PersonId[person], Is.EqualTo(original.PersonId[person]),
                        id + " person " + person);
                    Assert.That(PopulationIds.CityOrdinalOf(restored.PersonId[person]),
                        Is.EqualTo(restoredOrdinals[i]));
                    Assert.That(PopulationIds.LocalIndexOf(restored.PersonId[person]), Is.EqualTo(person));
                }
            }
        }

        private static PopulationStore Generate(string id, int ordinal)
        {
            var settlement = PopulationTestFixture.Settlement();
            settlement.Id = id;
            settlement.Name = id;
            var field = DensityField.Build(settlement);
            var generation = PopulationGenerator.Generate(PopulationTestFixture.Seed, settlement,
                PopulationTestFixture.Houses(), field, null, ordinal);
            Assert.That(generation.IdOverflow, Is.False);
            return generation.Store;
        }
    }
}
