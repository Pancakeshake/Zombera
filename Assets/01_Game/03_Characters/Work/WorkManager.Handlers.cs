// Owner-handler wiring: the workerId -> Unit lookup the store adapters use, one ScavengeWorkHost for
// haul/search/loot, and one GuardWatchHost for the guard/patrol standing jobs and observer policy.
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkManager
    {
        private ScavengeWorkHost _scavengeHost;
        private GuardWatchHost _guardWatchHost;

        public bool TryGetWorkerUnit(long workerId, out Unit unit)
        {
            unit = null;
            return workerId != 0L &&
                   _factsByWorker.TryGetValue(workerId, out var facts) &&
                   (unit = facts.Unit) != null;
        }

        private void EnsureWorkHandlers()
        {
            if (_board == null)
            {
                return;
            }

            _scavengeHost ??= new ScavengeWorkHost(this);
            _scavengeHost.RegisterHandlers();

            _guardWatchHost ??= new GuardWatchHost(this);
            _guardWatchHost.RegisterHandlers();
        }
    }
}
