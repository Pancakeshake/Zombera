// Immutable snapshot of one plot, handed out by FarmField.TryGetPlot without exposing mutable state.
namespace Zombera.Farming
{
    public readonly struct FarmPlotView
    {
        public FarmPlotView(
            long plotId,
            string cropId,
            double growthHours,
            double growthFraction,
            CropStage stage,
            double wetUntilHours,
            double lastUpdatedHours)
        {
            PlotId = plotId;
            CropId = cropId ?? string.Empty;
            GrowthHours = growthHours;
            GrowthFraction = growthFraction;
            Stage = stage;
            WetUntilHours = wetUntilHours;
            LastUpdatedHours = lastUpdatedHours;
        }

        public long PlotId { get; }

        public string CropId { get; }

        public double GrowthHours { get; }

        public double GrowthFraction { get; }

        public CropStage Stage { get; }

        public double WetUntilHours { get; }

        public double LastUpdatedHours { get; }

        public bool IsEmpty
        {
            get { return string.IsNullOrEmpty(CropId); }
        }

        public bool IsWet(double nowHours)
        {
            return nowHours < WetUntilHours;
        }
    }
}
