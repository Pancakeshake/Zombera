// Hourly farm poster: at most one open job per plot and type, from plot state and store contents.
using System;

namespace Zombera.Farming
{
    public sealed class FarmJobPoster
    {
        private readonly IFarmJobPosting _posting;

        public FarmJobPoster(IFarmJobPosting posting)
        {
            _posting = posting ?? throw new ArgumentNullException(nameof(posting));
        }

        public void Tick(
            double nowHours,
            FarmField field,
            FarmOrders orders,
            IFarmStores stores,
            CropCatalog catalog)
        {
            if (field == null || orders == null || stores == null)
            {
                return;
            }

            var plotIds = orders.PlotIds;
            for (var i = 0; i < plotIds.Count; i++)
            {
                var plotId = plotIds[i];
                FarmPlotView view;
                if (!field.TryGetPlot(plotId, out view))
                {
                    continue;
                }

                // A store provider backs each query with stores near this plot rather than one fixed set.
                if (stores is IFarmStoreScope scoped)
                {
                    scoped.BindPlot(plotId);
                }

                if (view.IsEmpty)
                {
                    PostPlant(plotId, orders, stores, catalog);
                    continue;
                }

                if (view.Stage == CropStage.Mature)
                {
                    Post(plotId, FarmJobTypes.Harvest, FarmJobTuning.HarvestMinutes);
                    continue;
                }

                if (!view.IsWet(nowHours))
                {
                    PostWater(plotId, stores);
                }
            }
        }

        private void PostPlant(long plotId, FarmOrders orders, IFarmStores stores, CropCatalog catalog)
        {
            if (catalog == null)
            {
                return;
            }

            string cropId;
            if (!orders.TryGet(plotId, out cropId) || string.IsNullOrEmpty(cropId))
            {
                return;
            }

            CropDef def;
            if (!catalog.TryGet(cropId, out def) || string.IsNullOrEmpty(def.SeedItemId))
            {
                return;
            }

            if (!stores.CanTake(def.SeedItemId, 1))
            {
                return;
            }

            Post(plotId, FarmJobTypes.Plant, FarmJobTuning.PlantMinutes);
        }

        private void PostWater(long plotId, IFarmStores stores)
        {
            if (!stores.CanTake(FarmItems.DirtyWater, 1))
            {
                return;
            }

            Post(plotId, FarmJobTypes.Water, FarmJobTuning.WaterMinutes);
        }

        private void Post(long plotId, string typeId, float workMinutes)
        {
            if (_posting.HasOpenJob(plotId, typeId))
            {
                return;
            }

            _posting.Post(plotId, typeId, workMinutes);
        }
    }
}
