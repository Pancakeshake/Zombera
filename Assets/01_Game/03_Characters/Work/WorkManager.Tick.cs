// The one scheduler tick: reset the travel budget, refresh the policy context, let the board decide at
// most two members, then age manual orders and reconcile restored owners after the poster's first pass.
namespace Zombera.Characters.Work
{
    public sealed partial class WorkManager
    {
        private void RunSchedulerTick()
        {
            if (_board == null)
            {
                return;
            }

            _travelCost.BeginSchedulerTick();
            UpdatePolicyContext();
            _board.RunScheduler(_rosterWorkers, in _policyContext, 2);
            _guardWatchHost?.Attach();
            _guardWatchHost?.Tick();
            UpdateOrderTimers();
            TryReconcileRestoredOwners();
        }
    }
}
