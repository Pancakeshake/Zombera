// Lab-only simulation host: the larder, the people, the plot plan and the hourly/day loop.
// Every rule that exists in Core comes from the linked classes; the lab owns only the things those
// classes do not model — instant labour, no walking, instant cooking, and one seed spent per plant.
using System;
using System.Collections.Generic;
using Zombera.Farming;
using Zombera.Needs;

namespace Zombera.OfflineFarming.Lab
{
    internal sealed class Simulation
    {
        private const double HoursPerDay = 24.0;
        private const float StartingFedKcal = 2000f;

        private readonly ScenarioSpec _spec;
        private readonly LabData _data;
        private readonly FarmField _field = new FarmField();
        private readonly List<PlotSlot> _plots = new List<PlotSlot>();
        private readonly List<Person> _people = new List<Person>();
        private readonly Dictionary<string, double> _store = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly HashSet<string> _unlimited = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _seeds = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _minSeeds = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<DaySnapshot> _daysSnapshots = new List<DaySnapshot>();
        private double _nowHours;
        private double _cookedKcal;
        private double _harvestedRawKcal;

        public Simulation(ScenarioSpec spec, LabData data)
        {
            _spec = spec;
            _data = data;
            CreatePeople();
            CreateStore();
        }

        public SimulationResult Run()
        {
            SetupPlots();
            var totalHours = _spec.Days * 24;
            for (var hour = 1; hour <= totalHours; hour++)
            {
                _nowHours = hour;
                _field.AdvanceTo(_nowHours, 0f);
                HarvestMature();
                Cook();
                AdvancePeople();
                if (hour % 24 == 0)
                {
                    WaterPlots();
                    CaptureDay(hour / 24);
                }
            }

            return BuildResult();
        }

        private void CreatePeople()
        {
            for (var i = 0; i < _spec.People; i++)
            {
                _people.Add(new Person
                {
                    Body = new BodyState(
                        _spec.HealthyKg,
                        _spec.HealthyKg,
                        StartingFedKcal,
                        BodyModel.HydrationMax,
                        _data.Tuning.MaxIntakeKcalPerDay)
                });
            }
        }

        private void CreateStore()
        {
            for (var i = 0; i < _spec.StartingFood.Count; i++)
            {
                var stock = _spec.StartingFood[i];
                if (stock.Unlimited)
                {
                    _unlimited.Add(stock.ItemId);
                    continue;
                }

                AddItem(stock.ItemId, stock.Quantity);
            }

            if (_spec.UnlimitedWater)
            {
                _unlimited.Add("food_water");
            }
            else if (_spec.WaterItems > 0)
            {
                AddItem("food_water", _spec.WaterItems);
            }

            if (_spec.TrackSeeds)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < _spec.CropPlan.Length; i++)
                {
                    CropDef def;
                    if (!_data.Crops.TryGet(_spec.CropPlan[i], out def) || !seen.Add(def.SeedItemId))
                    {
                        continue;
                    }

                    _seeds[def.SeedItemId] = _spec.StartingSeeds;
                    _minSeeds[def.SeedItemId] = _spec.StartingSeeds;
                }
            }
        }

        private void SetupPlots()
        {
            for (var i = 0; i < _spec.CropPlan.Length; i++)
            {
                var slot = new PlotSlot { Id = i + 1L, CropId = _spec.CropPlan[i] };
                _plots.Add(slot);
                _field.AddPlot(slot.Id, 0d);
                Plant(slot, 0d);
            }

            if (_spec.Watered)
            {
                for (var i = 0; i < _plots.Count; i++)
                {
                    _field.Water(_plots[i].Id, 0d);
                }
            }
        }

        private void AdvancePeople()
        {
            for (var i = 0; i < _people.Count; i++)
            {
                var person = _people[i];
                if (!person.Alive)
                {
                    continue;
                }

                var step = BodyModel.Advance(person.Body, 1.0, _spec.Activity, _spec.Ration, _data.Tuning);
                EatAndDrink(person);
                person.Health -= step.HealthDrainFraction;
                if (person.Health <= 0f)
                {
                    person.Health = 0f;
                    person.DeathDay = _nowHours / HoursPerDay;
                }
            }
        }

        private void EatAndDrink(Person person)
        {
            var foodGuard = 0;
            while (AutoEatRules.WantsFood(person.Body, _spec.Ration, _data.Tuning) && foodGuard++ < 512)
            {
                var candidates = Candidates();
                var index = AutoEatRules.PickFood(candidates);
                if (index < 0)
                {
                    break;
                }

                var itemId = candidates[index].ItemId;
                FoodValue food;
                if (!_data.Foods.TryGet(itemId, out food))
                {
                    break;
                }

                var before = person.Body.FedKcal;
                TakeItem(itemId);
                BodyModel.Eat(person.Body, in food, _data.Tuning);
                if (person.Body.FedKcal <= before)
                {
                    break;
                }
            }

            var waterGuard = 0;
            while (AutoEatRules.WantsWater(person.Body, _data.Tuning) && waterGuard++ < 512)
            {
                var candidates = Candidates();
                var index = AutoEatRules.PickWater(candidates, person.Body.Hydration);
                if (index < 0)
                {
                    break;
                }

                var itemId = candidates[index].ItemId;
                FoodValue water;
                if (!_data.Foods.TryGet(itemId, out water))
                {
                    break;
                }

                var before = person.Body.Hydration;
                TakeItem(itemId);
                BodyModel.Eat(person.Body, in water, _data.Tuning);
                if (person.Body.Hydration <= before)
                {
                    break;
                }
            }
        }

        /// <summary>
        /// The real game posts a harvest job as soon as a plot is mature, so every game hour is checked
        /// and a harvested plot is replanted in the same hour. Labour is still instant.
        /// </summary>
        private void HarvestMature()
        {
            for (var i = 0; i < _plots.Count; i++)
            {
                Harvest(_plots[i]);
                Replant(_plots[i]);
            }
        }

        private void WaterPlots()
        {
            if (!_spec.Watered)
            {
                return;
            }

            for (var i = 0; i < _plots.Count; i++)
            {
                _field.Water(_plots[i].Id, _nowHours);
            }
        }

        private void Harvest(PlotSlot slot)
        {
            HarvestResult result;
            if (!_field.TryHarvest(slot.Id, _spec.FarmingLevel, out result))
            {
                return;
            }

            var quantity = _spec.HalfYield ? result.Quantity / 2 : result.Quantity;
            if (quantity > 0)
            {
                AddItem(result.CropItemId, quantity);
                TrackRawKcal(result.CropItemId, quantity);
            }

            if (_spec.TrackSeeds && result.Seeds > 0)
            {
                AddSeeds(result.SeedItemId, result.Seeds);
            }
        }

        private void TrackRawKcal(string cropItemId, double quantity)
        {
            FoodValue raw;
            if (_data.Foods.TryGet(cropItemId, out raw))
            {
                _harvestedRawKcal += quantity * (double)raw.Kcal;
            }
        }

        private void Replant(PlotSlot slot)
        {
            FarmPlotView view;
            if (!_field.TryGetPlot(slot.Id, out view) || !view.IsEmpty)
            {
                return;
            }

            Plant(slot, _nowHours);
        }

        private bool Plant(PlotSlot slot, double nowHours)
        {
            CropDef def;
            if (!_data.Crops.TryGet(slot.CropId, out def))
            {
                return false;
            }

            if (_spec.TrackSeeds && !SpendSeed(def))
            {
                return false;
            }

            return _field.Plant(slot.Id, def, nowHours);
        }

        /// <summary>Instant cooking with the game's recipe ratios; fuel and water inputs are free.</summary>
        private void Cook()
        {
            if (!_spec.Cook)
            {
                return;
            }

            _cookedKcal += Kitchen.CookAll(_store, _data.Foods);
        }

        private bool SpendSeed(CropDef def)
        {
            int count;
            _seeds.TryGetValue(def.SeedItemId, out count);
            if (count <= 0)
            {
                NoteSeedMinimum(def.SeedItemId, 0);
                return false;
            }

            count--;
            _seeds[def.SeedItemId] = count;
            NoteSeedMinimum(def.SeedItemId, count);
            return true;
        }

        private void AddSeeds(string seedItemId, int quantity)
        {
            int count;
            _seeds.TryGetValue(seedItemId, out count);
            count += quantity;
            _seeds[seedItemId] = count;
        }

        private void NoteSeedMinimum(string seedItemId, int count)
        {
            int current;
            if (!_minSeeds.TryGetValue(seedItemId, out current) || count < current)
            {
                _minSeeds[seedItemId] = count;
            }
        }

        private List<FoodCandidate> Candidates()
        {
            var candidates = new List<FoodCandidate>(_store.Count + _unlimited.Count);
            foreach (var pair in _store)
            {
                AddCandidate(candidates, pair.Key);
            }

            foreach (var itemId in _unlimited)
            {
                if (!_store.ContainsKey(itemId))
                {
                    AddCandidate(candidates, itemId);
                }
            }

            return candidates;
        }

        private void AddCandidate(List<FoodCandidate> candidates, string itemId)
        {
            FoodValue value;
            if (!_data.Foods.TryGet(itemId, out value) || QuantityOf(itemId) <= 0.0)
            {
                return;
            }

            candidates.Add(new FoodCandidate
            {
                ItemId = itemId,
                Kcal = value.Kcal,
                WaterL = value.WaterL,
                Dirty = value.Dirty,
                InBag = false
            });
        }

        private double QuantityOf(string itemId)
        {
            if (_unlimited.Contains(itemId))
            {
                return double.PositiveInfinity;
            }

            double quantity;
            return _store.TryGetValue(itemId, out quantity) ? quantity : 0.0;
        }

        private void AddItem(string itemId, double quantity)
        {
            if (quantity <= 0.0 || _unlimited.Contains(itemId))
            {
                return;
            }

            double current;
            _store.TryGetValue(itemId, out current);
            _store[itemId] = current + quantity;
        }

        private void TakeItem(string itemId)
        {
            if (_unlimited.Contains(itemId))
            {
                return;
            }

            double current;
            if (!_store.TryGetValue(itemId, out current) || current <= 0.0)
            {
                return;
            }

            _store[itemId] = current - 1.0;
        }

        private void CaptureDay(int day)
        {
            var snapshot = new DaySnapshot { Day = day };
            if (_people.Count > 0)
            {
                var sum = 0f;
                var minimum = float.MaxValue;
                for (var i = 0; i < _people.Count; i++)
                {
                    var person = _people[i];
                    var percent = person.Alive ? BodyModel.PercentOfHealthy(person.Body) : 0f;
                    sum += percent;
                    if (percent < minimum)
                    {
                        minimum = percent;
                    }

                    if (person.Alive)
                    {
                        snapshot.Alive++;
                    }
                }

                snapshot.MeanHealthyPercent = sum / _people.Count;
                snapshot.MinHealthyPercent = minimum;
            }

            if (!string.IsNullOrEmpty(_spec.WatchItem))
            {
                var quantity = QuantityOf(_spec.WatchItem);
                snapshot.WatchQuantity = double.IsPositiveInfinity(quantity) ? -1.0 : quantity;
            }

            _daysSnapshots.Add(snapshot);
        }

        private SimulationResult BuildResult()
        {
            var result = new SimulationResult
            {
                Spec = _spec,
                People = new List<Person>(_people),
                Days = _daysSnapshots,
                Seeds = new Dictionary<string, int>(_seeds, StringComparer.Ordinal),
                MinSeeds = new Dictionary<string, int>(_minSeeds, StringComparer.Ordinal),
                CookedKcal = _cookedKcal,
                HarvestedRawKcal = _harvestedRawKcal
            };

            foreach (var pair in _store)
            {
                result.Store[pair.Key] = pair.Value;
            }

            return result;
        }
    }
}
