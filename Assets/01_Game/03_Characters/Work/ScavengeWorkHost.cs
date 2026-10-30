// Scavenge owner wiring: every container Inventory's ContainerRegistry serves is a "search" job.
// Registered posts exactly one search per container id (deduped here); Unregistered/Destroyed cancels
// its open search. Attach sweeps the registry once so containers registered before the board existed
// are posted too. There is no legacy hand-off any more.
using System;
using System.Collections.Generic;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.Characters.Work
{
    public sealed class ScavengeWorkHost
    {
        private const float ContainerRadius = 1.5f;

        private readonly WorkManager _host;
        private readonly ScavengeJobHandler _handler;
        private readonly ContainerRegistry _registry;
        private readonly Dictionary<string, JobId> _posted = new(StringComparer.Ordinal);

        private bool _attached;

        public ScavengeWorkHost(WorkManager host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _registry = InventoryRuntime.Registry;
            _handler = new ScavengeJobHandler(new ScavengeSearchSource(host));
        }

        public void RegisterHandlers()
        {
            if (_host.Board == null)
            {
                return;
            }

            // Haul has no poster yet (HaulDemand is proved by tests); registering it here means a
            // future Inventory/Base Building poster never has to touch WorkManager.
            _host.RegisterOwnerHandler(HaulJobArgs.TypeId, new HaulJobHandler(new HaulStoreResolver(_host)));
            _host.RegisterOwnerHandler(ScavengeJobArgs.SearchTypeId, _handler);

            // Old saves still carry "loot" jobs. The same scavenge handler serves that type id so a
            // restored job never waits on the retired bridge; its container id lives in StationId, and
            // a job without a registered container is cancelled by the board's restored-owner reconcile.
            _host.RegisterOwnerHandler(ScavengeJobArgs.LootTypeId, _handler);

            Attach();
        }

        // Subscribes once when the board exists; a re-enable after Detach resumes the same registry.
        public void Attach()
        {
            if (_attached || _host.Board == null)
            {
                return;
            }

            _registry.Changed += OnRegistryChanged;
            _attached = true;
            SweepRegistered(_host.Board);
        }

        public void Detach()
        {
            if (!_attached)
            {
                return;
            }

            _registry.Changed -= OnRegistryChanged;
            _attached = false;
        }

        private void OnRegistryChanged(ContainerRegistryChange change)
        {
            switch (LootRouting.ActionFor(change.Kind))
            {
                case LootRouteAction.PostSearch:
                    PostSearch(_host.Board, change.ContainerId);
                    break;
                case LootRouteAction.CancelSearch:
                    CancelSearch(_host.Board, change.ContainerId);
                    break;
            }
        }

        // Posts every container that was already registered when the board came up.
        private void SweepRegistered(JobBoard board)
        {
            foreach (var record in _registry.All)
            {
                PostSearch(board, record.ContainerId);
            }
        }

        private void PostSearch(JobBoard board, string containerId)
        {
            if (board == null ||
                string.IsNullOrEmpty(containerId) ||
                !_registry.TryGet(containerId, out var record))
            {
                return;
            }

            if (_posted.TryGetValue(containerId, out var existing))
            {
                if (board.TryGetJob(existing, out _))
                {
                    return; // dedupe: one open search per container id
                }

                _posted.Remove(containerId);
            }

            _posted[containerId] = board.Post(SearchSpec(record));
        }

        private void CancelSearch(JobBoard board, string containerId)
        {
            if (board == null || string.IsNullOrEmpty(containerId) || !_posted.TryGetValue(containerId, out var jobId))
            {
                return;
            }

            _posted.Remove(containerId);
            board.Cancel(jobId, "container no longer registered");
        }

        private static JobSpec SearchSpec(in ContainerRecord record)
        {
            return ScavengeJobArgs.CreateJob(
                ScavengeJobArgs.SearchTypeId,
                record.ContainerId,
                new JobVec2(record.Position.X, record.Position.Z),
                ContainerRadius,
                ScavengeJobArgs.OwnerIdOf(record.ContainerId),
                0);
        }
    }
}
