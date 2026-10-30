// Owner-handler wiring for Inventory-backed types: a workerId -> Unit lookup for the store adapters and
// one ScavengeWorkHost that registers haul/search/loot when the board exists.
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkManager
    {
        private ScavengeWorkHost _scavengeHost;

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
        }
    }
}
