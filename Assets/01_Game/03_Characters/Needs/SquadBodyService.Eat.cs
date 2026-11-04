// Auto-eat, auto-drink and the UI eat entry point for SquadBodyService.
using System.Collections.Generic;
using Zombera.Inventory;
using Zombera.Inventory.Farming;
using Zombera.Needs;

namespace Zombera.Characters
{
    public sealed partial class SquadBodyService
    {
        // The same radius Crafting's and Squad Jobs' haul resolver searches for a nearby store.
        private const float NearbyStoreRadiusM = 60f;

        // A bound on one hour's eating, so a mis-tuned table cannot spin this loop.
        private const int MaxItemsPerHour = 12;

        // Raw dirty water: a small survivable hit rather than a sickness system.
        private const float DirtyWaterDamageFraction = 0.03f;

        private readonly List<FoodCandidate> _foodCandidates = new(16);
        private readonly List<IItemStore> _candidateStores = new(16);
        private readonly List<ContainerCandidate> _stores = new(16);
        private readonly List<ContainerRecord> _storeScratch = new(16);
        private readonly List<ItemInstance> _taken = new(2);

        /// <summary>
        ///     UI entry point: eats one of <paramref name="itemDefinition" /> from the unit's bag using
        ///     the same apply path as auto-eat. Returns false when the item is not food or not carried.
        /// </summary>
        public bool TryEat(Unit unit, ItemDefinition itemDefinition)
        {
            if (unit == null || itemDefinition == null || !IsSquadUnit(unit)) return false;
            if (!NeedsSwitch.Enabled) return false;
            if (unit.Health == null || unit.Health.IsDead) return false;

            EnsureData();
            if (!_foods.TryGet(itemDefinition.itemId, out var value)) return false;

            var inventory = unit.Inventory;
            if (inventory == null) return false;

            _taken.Clear();
            if (!inventory.Bag.TryRemove(itemDefinition.itemId, 1, _taken)) return false;
            inventory.NotifyInventoryChanged();

            var body = GetOrCreateBody(unit);
            ApplyFood(unit, body, in value, QualityTierOf(_taken));
            ApplyEffects(unit, body);
            return true;
        }

        private void AutoEatAndDrink(Unit unit, BodyState body)
        {
            var consumed = false;
            for (var i = 0; i < MaxItemsPerHour && AutoEatRules.WantsFood(body, Ration, _tuning); i++)
            {
                if (!TryConsumeBest(unit, body)) break;
                consumed = true;
            }

            consumed |= DrinkWater(unit, body);

            // A meal moves the weight / hydration band, so refresh the readers in the same hour.
            if (consumed) ApplyEffects(unit, body);
        }

        /// <summary>
        ///     Clean stored water first, then a found tap, then dirty stored water. A tap gets one
        ///     sitting per advance, and a result other than Flowed is simply no drink.
        /// </summary>
        private bool DrinkWater(Unit unit, BodyState body)
        {
            var consumed = false;
            for (var i = 0; i < MaxItemsPerHour && AutoEatRules.WantsWater(body, _tuning); i++)
            {
                BuildCandidates(unit);
                var index = AutoEatRules.PickWater(_foodCandidates, body.Hydration);
                var hasStored = index >= 0;
                var hasClean = hasStored && !_foodCandidates[index].Dirty;
                FoundTapHost tap = null;
                var tapFound = false;
                if (!hasClean)
                {
                    tapFound = FoundTapHost.TryFindNearest(
                        unit.transform.position,
                        WaterDrinkRules.TapReachMeters,
                        out tap);
                }

                var source = WaterDrinkRules.Choose(hasClean, hasStored, tapFound);
                if (source == WaterDrinkSource.Tap)
                {
                    consumed |= TryDrinkTap(body, tap);
                    break;
                }

                if (source != WaterDrinkSource.StoredClean && source != WaterDrinkSource.StoredDirty) break;
                if (index < 0 || index >= _candidateStores.Count) break;
                if (!Consume(unit, body, _foodCandidates[index], _candidateStores[index])) break;
                consumed = true;
            }

            return consumed;
        }

        private bool TryDrinkTap(BodyState body, FoundTapHost tap)
        {
            if (tap == null) return false;

            var litres = WaterDrinkRules.TapLitres(body.Hydration, _tuning.HydrationPointsPerLitre);
            if (litres <= 0f || tap.TryDraw(litres) != TapResult.Flowed) return false;

            var water = new FoodValue(string.Empty, 0f, litres, false);
            BodyModel.Eat(body, in water, _tuning);
            return true;
        }

        private bool TryConsumeBest(Unit unit, BodyState body)
        {
            BuildCandidates(unit);
            var index = AutoEatRules.PickFood(_foodCandidates);
            if (index < 0 || index >= _candidateStores.Count) return false;

            return Consume(unit, body, _foodCandidates[index], _candidateStores[index]);
        }

        /// <summary>Bag first, then stores in range through the shared container query. Reuses buffers.</summary>
        private void BuildCandidates(Unit unit)
        {
            _foodCandidates.Clear();
            _candidateStores.Clear();

            var inventory = unit.Inventory;
            if (inventory != null) AddStoreCandidates(inventory.Bag, true);

            var position = unit.transform.position;
            ContainerQuery.StoresNear(
                InventoryRuntime.Registry,
                new WorldPoint(position.x, position.y, position.z),
                NearbyStoreRadiusM,
                null,
                _stores,
                _storeScratch);

            for (var i = 0; i < _stores.Count; i++)
            {
                var store = _stores[i].Store;
                if (store != null) AddStoreCandidates(store, false);
            }
        }

        private void AddStoreCandidates(IItemStore store, bool inBag)
        {
            var contents = store.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (!FoodCandidateRules.TryCreate(_foods, contents[i].DefId, inBag, out var candidate)) continue;

                _foodCandidates.Add(candidate);
                _candidateStores.Add(store);
            }
        }

        private bool Consume(Unit unit, BodyState body, in FoodCandidate candidate, IItemStore store)
        {
            if (store == null) return false;

            _taken.Clear();
            if (!store.TryRemove(candidate.ItemId, 1, _taken)) return false;

            var inventory = unit.Inventory;
            if (inventory != null && ReferenceEquals(store, inventory.Bag)) inventory.NotifyInventoryChanged();

            var value = new FoodValue(candidate.ItemId, candidate.Kcal, candidate.WaterL, candidate.Dirty);
            ApplyFood(unit, body, in value, QualityTierOf(_taken));
            return true;
        }

        private void ApplyFood(Unit unit, BodyState body, in FoodValue value, int qualityTier)
        {
            var food = value.WithMealQuality(FoodCandidateRules.MealQualityMultiplier(qualityTier));
            BodyModel.Eat(body, in food, _tuning);

            var health = unit.Health;
            if (value.Dirty && health != null)
            {
                health.ApplyNeedsDrain(DirtyWaterDamageFraction);
            }

            // Only a calorie-bearing item is a meal; water still hydrates and awards no meal XP.
            if (value.Kcal > 0f) RecordMeal(unit, value.Id, qualityTier);
        }

        private static int QualityTierOf(List<ItemInstance> taken)
        {
            return taken.Count > 0 ? (int)taken[0].Quality : 0;
        }

        private static void RecordMeal(Unit unit, string itemId, int qualityTier)
        {
            var stats = unit.Stats;
            if (stats == null) return;

            var mealQuality = InventoryRuntime.TryGetDefinition(itemId, out var definition)
                ? definition.mealQuality
                : 1f;
            stats.RecordMealConsumed(mealQuality * FoodCandidateRules.MealQualityMultiplier(qualityTier));
        }
    }
}
