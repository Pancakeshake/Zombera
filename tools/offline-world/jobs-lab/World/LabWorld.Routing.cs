// LabWorld.Routing.cs — a miniature ScavengeWorkHost: the same pure LootRouting decision applied to the
// real ContainerRegistry.Changed event, with scenario steps able to register/destroy a container mid-run.
// Registered cancels any open route job and posts one "search"; unregister/destroy cancels the search
// and never reposts. Job name -> container id stays the scenario's stable handle.
using System;
using System.Collections.Generic;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.JobsLab.World
{
    internal sealed partial class LabWorld
    {
        private readonly Dictionary<string, ContainerRoute> _routes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _routeByContainer = new(StringComparer.Ordinal);
        private bool _routingAttached;

        private sealed class ContainerRoute
        {
            public string Name;
            public string ContainerId;
            public JobSpecModel Spec;
            public bool HasSearch;
            public JobId JobId;
        }

        private void TrackRoutes()
        {
            if (Inventory == null)
            {
                return;
            }

            for (var i = 0; i < Scenario.Jobs.Count; i++)
            {
                var spec = Scenario.Jobs[i];
                if (!IsContainerJob(spec.TypeId) || string.IsNullOrEmpty(spec.StationId))
                {
                    continue;
                }

                _routes[spec.Name] = new ContainerRoute
                {
                    Name = spec.Name,
                    ContainerId = spec.StationId,
                    Spec = spec,
                    HasSearch = string.Equals(spec.TypeId, ScavengeJobArgs.SearchTypeId, StringComparison.Ordinal),
                    JobId = JobIds[spec.Name]
                };
                _routeByContainer[spec.StationId] = spec.Name;
            }
        }

        private void AttachRouting()
        {
            if (Inventory == null || _routingAttached)
            {
                return;
            }

            Inventory.Registry.Changed += OnRegistryChanged;
            _routingAttached = true;
        }

        public void RegisterContainerOfJob(string jobName)
        {
            if (_routes.TryGetValue(jobName ?? string.Empty, out var route))
            {
                Inventory.RegisterContainer(route.ContainerId);
            }
        }

        public void DestroyContainerOfJob(string jobName)
        {
            if (_routes.TryGetValue(jobName ?? string.Empty, out var route))
            {
                Inventory.DestroyContainer(route.ContainerId);
            }
        }

        private void OnRegistryChanged(ContainerRegistryChange change)
        {
            switch (LootRouting.ActionFor(change.Kind))
            {
                case LootRouteAction.PostSearch:
                    RouteToSearch(change.ContainerId);
                    break;
                case LootRouteAction.CancelSearch:
                    CancelSearchRoute(change.ContainerId);
                    break;
            }
        }

        private void RouteToSearch(string containerId)
        {
            if (!TryRoute(containerId, out var route) || route.HasSearch)
            {
                return;
            }

            CancelQuietly(route.JobId, "container registered for search");
            route.JobId = PostRouteJob(route, ScavengeJobArgs.SearchTypeId);
            route.HasSearch = true;
            Run.Count("route.searchPosted");
        }

        private void CancelSearchRoute(string containerId)
        {
            if (!TryRoute(containerId, out var route) || !route.HasSearch)
            {
                return;
            }

            CancelQuietly(route.JobId, "container no longer registered");
            route.HasSearch = false;
            Run.Count("route.searchCancelled");
        }

        private bool TryRoute(string containerId, out ContainerRoute route)
        {
            route = null;
            return !string.IsNullOrEmpty(containerId) &&
                   _routeByContainer.TryGetValue(containerId, out var name) &&
                   _routes.TryGetValue(name, out route);
        }

        private JobId PostRouteJob(ContainerRoute route, string typeId)
        {
            var id = Board.Post(BuildSpec(route.Spec, typeId));
            JobIds[route.Name] = id;
            JobNames[id.Value] = route.Name;
            return id;
        }

        private void CancelQuietly(JobId id, string reason)
        {
            if (Board.TryGetJob(id, out _))
            {
                Board.Cancel(id, reason);
            }
        }

        private static bool IsContainerJob(string typeId) =>
            string.Equals(typeId, ScavengeJobArgs.LootTypeId, StringComparison.Ordinal) ||
            string.Equals(typeId, ScavengeJobArgs.SearchTypeId, StringComparison.Ordinal);
    }
}
