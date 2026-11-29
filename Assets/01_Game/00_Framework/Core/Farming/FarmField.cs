// Pure plot container: planting, watering, allocation-free growth catch-up, harvest, and save/restore.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.Farming
{
    public sealed class FarmField
    {
        private readonly Dictionary<long, FarmPlot> _plots = new Dictionary<long, FarmPlot>();

        public event Action<long, CropStage> StageChanged;

        public int Count
        {
            get { return _plots.Count; }
        }

        public bool AddPlot(long plotId, double nowHours)
        {
            if (_plots.ContainsKey(plotId))
            {
                return false;
            }

            _plots.Add(plotId, new FarmPlot(plotId, nowHours));
            return true;
        }

        public bool RemovePlot(long plotId)
        {
            return _plots.Remove(plotId);
        }

        public bool Plant(long plotId, CropDef def, double nowHours)
        {
            FarmPlot plot;
            if (def == null || !_plots.TryGetValue(plotId, out plot) || plot.Crop != null)
            {
                return false;
            }

            plot.Crop = def;
            plot.GrowthHours = 0d;
            plot.LastUpdatedHours = nowHours;
            plot.Stage = FarmRules.StageFor(0d, def);
            return true;
        }

        public bool Water(long plotId, double nowHours)
        {
            FarmPlot plot;
            if (!_plots.TryGetValue(plotId, out plot))
            {
                return false;
            }

            WetAtLeast(plot, nowHours + FarmRules.WetHoursPerWatering);
            return true;
        }

        public bool TryGetPlot(long plotId, out FarmPlotView view)
        {
            FarmPlot plot;
            if (!_plots.TryGetValue(plotId, out plot))
            {
                view = default;
                return false;
            }

            view = CreateView(plot);
            return true;
        }

        public void AdvanceTo(double nowHours, float rain01)
        {
            var raining = rain01 >= FarmRules.RainWetThreshold01;
            foreach (var plot in _plots.Values)
            {
                AdvancePlot(plot, nowHours, raining);
            }
        }

        public bool TryHarvest(long plotId, int farmingLevel, out HarvestResult result)
        {
            result = default;
            FarmPlot plot;
            if (!_plots.TryGetValue(plotId, out plot) || plot.Crop == null)
            {
                return false;
            }

            if (FarmRules.StageFor(plot.GrowthHours, plot.Crop) != CropStage.Mature)
            {
                return false;
            }

            var def = plot.Crop;
            result = new HarvestResult(
                def.CropItemId,
                FarmRules.YieldFor(def, farmingLevel),
                def.SeedItemId,
                def.SeedsBack);

            plot.Crop = null;
            plot.GrowthHours = 0d;
            plot.Stage = CropStage.Empty;
            return true;
        }

        public FarmSaveData ToSave()
        {
            var rows = new List<FarmPlotSaveData>(_plots.Count);
            foreach (var plot in _plots.Values)
            {
                rows.Add(new FarmPlotSaveData
                {
                    plotId = plot.PlotId,
                    cropId = plot.Crop == null ? string.Empty : plot.Crop.Id,
                    growthHours = plot.GrowthHours,
                    wetUntilHours = plot.WetUntilHours,
                    lastUpdatedHours = plot.LastUpdatedHours
                });
            }

            return new FarmSaveData { plots = rows };
        }

        public int Restore(FarmSaveData data, CropCatalog catalog, List<string> warnings)
        {
            _plots.Clear();
            if (data == null || data.plots == null)
            {
                return 0;
            }

            var warningList = warnings ?? new List<string>();
            var restored = 0;
            for (var i = 0; i < data.plots.Count; i++)
            {
                var row = data.plots[i];
                if (row == null)
                {
                    warningList.Add(RowPrefix(i) + "row is null");
                    continue;
                }

                if (_plots.ContainsKey(row.plotId))
                {
                    warningList.Add(RowPrefix(i) + "duplicate plotId " + row.plotId.ToString(CultureInfo.InvariantCulture));
                    continue;
                }

                _plots.Add(row.plotId, CreatePlot(row, catalog, warningList, i));
                restored++;
            }

            return restored;
        }

        private static string RowPrefix(int index)
        {
            return "plots[" + index.ToString(CultureInfo.InvariantCulture) + "]: ";
        }

        private static FarmPlot CreatePlot(FarmPlotSaveData row, CropCatalog catalog, List<string> warnings, int index)
        {
            var plot = new FarmPlot(row.plotId, row.lastUpdatedHours);
            plot.WetUntilHours = row.wetUntilHours;
            if (string.IsNullOrEmpty(row.cropId))
            {
                return plot;
            }

            CropDef def;
            if (catalog == null || !catalog.TryGet(row.cropId, out def))
            {
                warnings.Add(RowPrefix(index) + "unknown crop '" + row.cropId + "'");
                return plot;
            }

            plot.Crop = def;
            plot.GrowthHours = ClampGrowth(row.growthHours, def.GrowthHoursTotal);
            plot.Stage = FarmRules.StageFor(plot.GrowthHours, def);
            return plot;
        }

        private static double ClampGrowth(double growthHours, double total)
        {
            // Negated so a NaN from a corrupt save restores as a fresh crop, not a mature one.
            if (!(growthHours > 0d))
            {
                return 0d;
            }

            return growthHours > total ? total : growthHours;
        }

        private static FarmPlotView CreateView(FarmPlot plot)
        {
            var cropId = plot.Crop == null ? string.Empty : plot.Crop.Id;
            var fraction = FarmRules.GrowthFraction(plot.GrowthHours, plot.Crop);
            return new FarmPlotView(
                plot.PlotId,
                cropId,
                plot.GrowthHours,
                fraction,
                plot.Stage,
                plot.WetUntilHours,
                plot.LastUpdatedHours);
        }

        private void AdvancePlot(FarmPlot plot, double nowHours, bool raining)
        {
            if (nowHours < plot.LastUpdatedHours)
            {
                plot.LastUpdatedHours = nowHours;
                return;
            }

            AddGrowth(plot, plot.LastUpdatedHours, nowHours);
            plot.LastUpdatedHours = nowHours;
            if (raining)
            {
                WetAtLeast(plot, nowHours + FarmRules.WetHoursPerWatering);
            }

            UpdateStage(plot);
        }

        private static void AddGrowth(FarmPlot plot, double fromHours, double nowHours)
        {
            if (plot.Crop == null)
            {
                return;
            }

            var elapsed = nowHours - fromHours;
            if (elapsed <= 0d)
            {
                return;
            }

            var wetHours = plot.WetUntilHours - fromHours;
            if (wetHours < 0d)
            {
                wetHours = 0d;
            }
            else if (wetHours > elapsed)
            {
                wetHours = elapsed;
            }

            var dryHours = elapsed - wetHours;
            var growth = (wetHours * FarmRules.WetGrowthPerHour) + (dryHours * FarmRules.DryGrowthPerHour);
            var total = plot.Crop.GrowthHoursTotal;
            var next = plot.GrowthHours + growth;
            plot.GrowthHours = next > total ? total : next;
        }

        private void UpdateStage(FarmPlot plot)
        {
            var stage = plot.Crop == null ? CropStage.Empty : FarmRules.StageFor(plot.GrowthHours, plot.Crop);
            if (stage == plot.Stage)
            {
                return;
            }

            plot.Stage = stage;
            var handler = StageChanged;
            if (handler != null)
            {
                handler(plot.PlotId, stage);
            }
        }

        private static void WetAtLeast(FarmPlot plot, double wetUntilHours)
        {
            if (wetUntilHours > plot.WetUntilHours)
            {
                plot.WetUntilHours = wetUntilHours;
            }
        }
    }
}
