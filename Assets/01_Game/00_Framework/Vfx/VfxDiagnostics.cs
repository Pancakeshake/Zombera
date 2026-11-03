namespace Zombera.Vfx.Runtime
{
    /// <summary>Read-only counters for the play probe. Filled by VfxDirector.TryGetDiagnostics.</summary>
    public readonly struct VfxDiagnostics
    {
        public readonly int LiveOneShots;
        public readonly int LiveLongLived;
        public readonly int VisibleLongLived;
        public readonly int LightsGranted;
        public readonly int PoolsCount;
        public readonly int PooledInstancesTotal;
        public readonly int BudgetRejects;
        public readonly int BudgetEvictions;

        public VfxDiagnostics(
            int liveOneShots,
            int liveLongLived,
            int visibleLongLived,
            int lightsGranted,
            int poolsCount,
            int pooledInstancesTotal,
            int budgetRejects,
            int budgetEvictions)
        {
            LiveOneShots = liveOneShots;
            LiveLongLived = liveLongLived;
            VisibleLongLived = visibleLongLived;
            LightsGranted = lightsGranted;
            PoolsCount = poolsCount;
            PooledInstancesTotal = pooledInstancesTotal;
            BudgetRejects = budgetRejects;
            BudgetEvictions = budgetEvictions;
        }
    }
}
