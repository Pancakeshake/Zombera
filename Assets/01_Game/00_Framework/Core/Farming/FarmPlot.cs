// Mutable per-plot state; the crop definition is cached here so AdvanceTo never touches the catalog.
namespace Zombera.Farming
{
    internal sealed class FarmPlot
    {
        public FarmPlot(long plotId, double nowHours)
        {
            PlotId = plotId;
            LastUpdatedHours = nowHours;
            WetUntilHours = nowHours;
            Stage = CropStage.Empty;
        }

        public long PlotId { get; }

        public CropDef Crop { get; set; }

        public double GrowthHours { get; set; }

        public double WetUntilHours { get; set; }

        public double LastUpdatedHours { get; set; }

        public CropStage Stage { get; set; }
    }
}
