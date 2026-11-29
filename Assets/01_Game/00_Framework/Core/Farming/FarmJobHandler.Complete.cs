// FarmJobHandler completion half: what each type changes in the field, stores or water network.
using System;
using System.Globalization;
using Zombera.Jobs;
using Zombera.Needs;

namespace Zombera.Farming
{
    public sealed partial class FarmJobHandler
    {
        private WorkResult Complete(in IJobWorker worker, in JobView job, WorkState state)
        {
            switch (_typeId)
            {
                case FarmJobTypes.Plant:
                    return CompletePlant(in job, state);
                case FarmJobTypes.Water:
                    return CompleteWater(in job, state);
                case FarmJobTypes.Harvest:
                    return CompleteHarvest(in worker, in job, state);
                case FarmJobTypes.Butcher:
                    return CompleteButcher(in worker, in job, state);
                case FarmJobTypes.FetchWater:
                    return CompleteFetchWater(in job, state);
                default:
                    return WorkResult.Blocked;
            }
        }

        private WorkResult CompletePlant(in JobView job, WorkState state)
        {
            CropDef def;
            if (!TryCropFor(job.OwnerId, state.CropId, out def))
            {
                return WorkResult.Blocked;
            }

            if (!_field.Plant(job.OwnerId, def, _nowHours()))
            {
                return WorkResult.Blocked;
            }

            state.EffectApplied = true;
            return WorkResult.Done;
        }

        private WorkResult CompleteWater(in JobView job, WorkState state)
        {
            if (!_field.Water(job.OwnerId, _nowHours()))
            {
                return WorkResult.Blocked;
            }

            state.EffectApplied = true;
            return WorkResult.Done;
        }

        // The crop is added before the plot is emptied, so a full store leaves the plot Mature and loses nothing.
        private WorkResult CompleteHarvest(in IJobWorker worker, in JobView job, WorkState state)
        {
            FarmPlotView view;
            if (!_field.TryGetPlot(job.OwnerId, out view) || view.Stage != CropStage.Mature)
            {
                return WorkResult.Blocked;
            }

            CropDef def;
            if (_catalog == null || !_catalog.TryGet(view.CropId, out def))
            {
                return WorkResult.Blocked;
            }

            var level = LevelOf(in worker, FarmingSkillKey);
            var quantity = FarmRules.YieldFor(def, level);
            if (quantity > 0 && !_stores.TryAdd(def.CropItemId, quantity))
            {
                return WorkResult.Blocked;
            }

            HarvestResult result;
            if (!_field.TryHarvest(job.OwnerId, level, out result))
            {
                return WorkResult.Blocked;
            }

            AddBestEffort(result.SeedItemId, result.Seeds);
            state.EffectApplied = true;
            return WorkResult.Done;
        }

        private WorkResult CompleteButcher(in IJobWorker worker, in JobView job, WorkState state)
        {
            string carcass;
            ButcheryRow row;
            if (_butchery == null || !TryCarcass(in job, out carcass) || !_butchery.TryGet(carcass, out row))
            {
                return WorkResult.Blocked;
            }

            var level = LevelOf(in worker, CookingSkillKey);
            var result = ButcheryRules.For(row, level);
            for (var i = 0; i < result.Count; i++)
            {
                var output = result.Outputs[i];
                if (!_stores.IsKnownItem(output.ItemId))
                {
                    LogUnknownOutputOnce(output.ItemId);
                    continue;
                }

                if (_stores.TryAdd(output.ItemId, output.Qty))
                {
                    continue;
                }

                // A refused output takes the earlier ones back, so the carcass is left whole and no loot duplicates.
                RollBackOutputs(result, i);
                return WorkResult.Blocked;
            }

            state.EffectApplied = true;
            return WorkResult.Done;
        }

        private void RollBackOutputs(ButcheryResult result, int deposited)
        {
            for (var i = deposited - 1; i >= 0; i--)
            {
                var output = result.Outputs[i];
                if (_stores.IsKnownItem(output.ItemId))
                {
                    _stores.TryTake(output.ItemId, output.Qty);
                }
            }
        }

        private WorkResult CompleteFetchWater(in JobView job, WorkState state)
        {
            WaterRequest request;
            if (_water == null || !TryReadWaterRequest(in job, out request))
            {
                return WorkResult.Blocked;
            }

            var itemId = request.IsBarrel ? FarmItems.DirtyWater : FarmItems.CleanWater;
            var quantity = (int)Math.Round(request.Litres, MidpointRounding.AwayFromZero);
            if (quantity < 1)
            {
                quantity = 1;
            }

            // One item is one litre, so draw exactly what is credited or rounding mints water.
            request.Litres = quantity;

            // Add the items first so a refused source can be refunded; then spend the source.
            if (!_stores.TryAdd(itemId, quantity))
            {
                return WorkResult.Blocked;
            }

            if (!DrawWater(in request))
            {
                _stores.TryTake(itemId, quantity);
                return WorkResult.Blocked;
            }

            state.EffectApplied = true;
            return WorkResult.Done;
        }

        private bool DrawWater(in WaterRequest request)
        {
            if (request.IsBarrel)
            {
                return _water.TryDrawBucket(request.Id, request.Litres);
            }

            return _water.TryDrawTap(
                       request.HouseKey,
                       request.Litres,
                       request.Day,
                       request.ShutoffDay) == TapResult.Flowed;
        }

        // fetch_water RequiredItems: {"barrel", id, litres} or {"tap", houseKey, litres, day, shutoffDay}.
        private static bool TryReadWaterRequest(in JobView job, out WaterRequest request)
        {
            request = default;
            var items = job.RequiredItems;
            if (items == null || items.Length < 2 || string.IsNullOrEmpty(items[0]) || string.IsNullOrEmpty(items[1]))
            {
                return false;
            }

            var litres = items.Length > 2 ? ParseFloat(items[2]) : 1f;
            if (litres <= 0f)
            {
                return false;
            }

            if (items[0] == BarrelSource)
            {
                long id;
                if (!long.TryParse(items[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                {
                    return false;
                }

                request.IsBarrel = true;
                request.Id = id;
                request.Litres = litres;
                return true;
            }

            if (items[0] != TapSource || items.Length < 5)
            {
                return false;
            }

            int day;
            int shutoffDay;
            if (!int.TryParse(items[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out day) ||
                !int.TryParse(items[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out shutoffDay))
            {
                return false;
            }

            request.HouseKey = items[1];
            request.Litres = litres;
            request.Day = day;
            request.ShutoffDay = shutoffDay;
            return true;
        }

        private static float ParseFloat(string text)
        {
            float value;
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : 0f;
        }

        private struct WaterRequest
        {
            public bool IsBarrel;
            public long Id;
            public string HouseKey;
            public float Litres;
            public int Day;
            public int ShutoffDay;
        }
    }
}
