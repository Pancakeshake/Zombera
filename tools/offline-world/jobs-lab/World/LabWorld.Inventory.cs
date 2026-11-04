// LabWorld.Inventory.cs — registers the real haul/scavenge handlers for scenarios that carry an
// Inventory spec, the real guard/patrol handlers when every job of that type is a standing post,
// and the lab's simple fake handler everywhere else.
using System;
using System.Collections.Generic;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.JobsLab.World
{
    internal sealed partial class LabWorld
    {
        private void BuildHandlers()
        {
            if (Inventory != null)
            {
                _haulHandler = new HaulJobHandler(new LabHaulStoreResolver(Inventory));
                _scavengeHandler = new ScavengeJobHandler(new LabScavengeSource(Inventory));
            }

            RegisterScenarioHandlers();
        }

        private void RegisterScenarioHandlers()
        {
            _guardHandler = AllJobsStanding(JobColumns.Guard) ? new GuardJobHandler() : null;
            _patrolHandler = AllJobsStanding(JobColumns.Patrol) ? new PatrolJobHandler() : null;

            Board.RegisterHandler(
                JobColumns.Guard,
                (IJobWorkHandler)_guardHandler ?? new SimpleJobHandler(Run));
            Board.RegisterHandler(
                JobColumns.Patrol,
                (IJobWorkHandler)_patrolHandler ?? new SimpleJobHandler(Run));
            if (_haulHandler != null)
            {
                Board.RegisterHandler(HaulJobArgs.TypeId, _haulHandler);
            }

            if (_scavengeHandler != null)
            {
                Board.RegisterHandler(ScavengeJobArgs.LootTypeId, _scavengeHandler);
                Board.RegisterHandler(ScavengeJobArgs.SearchTypeId, _scavengeHandler);
            }

            for (var i = 0; i < Scenario.Jobs.Count; i++)
            {
                var spec = Scenario.Jobs[i];
                if (Inventory != null && IsInventoryType(spec.TypeId))
                {
                    continue;
                }

                if (IsStandingWatch(spec))
                {
                    continue;
                }

                if (spec.Cells != null && spec.Cells.Count > 0)
                {
                    var landscape = new LandscapeHandler(Run, spec.Cells, spec.WorkAmount);
                    _landscape[spec.Name] = landscape;
                    Board.RegisterHandler(spec.TypeId, landscape);
                    continue;
                }

                Board.RegisterHandler(spec.TypeId, new SimpleJobHandler(Run));
            }
        }

        // The post/route is attached by JobId after the jobs are posted.
        private void BindStandingRoutes()
        {
            for (var i = 0; i < Scenario.Jobs.Count; i++)
            {
                var spec = Scenario.Jobs[i];
                if (!spec.IsStanding || !JobIds.TryGetValue(spec.Name, out var jobId))
                {
                    continue;
                }

                var id = spec.OwnerId > 0L ? spec.OwnerId : i + 1L;
                if (_guardHandler != null && IsType(spec, JobColumns.Guard) &&
                    GuardPost.TryCreate(
                        id, spec.X, spec.Z, spec.Radius, spec.Facing, spec.MaxWorkers, out var post))
                {
                    _guardHandler.Attach(jobId, post);
                }
                else if (_patrolHandler != null && IsType(spec, JobColumns.Patrol) &&
                         TryBuildRoute(spec, id, out var route))
                {
                    _patrolHandler.Attach(jobId, route);
                }
            }
        }

        private static bool TryBuildRoute(JobSpecModel spec, long id, out PatrolRoute route)
        {
            var waypoints = new List<PatrolWaypoint>();
            if (spec.Cells != null && spec.Cells.Count > 0)
            {
                for (var i = 0; i < spec.Cells.Count; i++)
                {
                    var cell = spec.Cells[i];
                    waypoints.Add(new PatrolWaypoint(cell.X, cell.Z, cell.Dwell));
                }
            }
            else
            {
                waypoints.Add(new PatrolWaypoint(spec.X, spec.Z, PatrolWaypoint.MinDwellMinutes));
            }

            return PatrolRoute.TryCreate(id, waypoints, spec.Closed, spec.MaxWorkers, out route);
        }

        private bool AllJobsStanding(string typeId)
        {
            var found = false;
            for (var i = 0; i < Scenario.Jobs.Count; i++)
            {
                var spec = Scenario.Jobs[i];
                if (!IsType(spec, typeId))
                {
                    continue;
                }

                found = true;
                if (!spec.IsStanding)
                {
                    return false;
                }
            }

            return found;
        }

        private static bool IsStandingWatch(JobSpecModel spec) =>
            spec.IsStanding && (IsType(spec, JobColumns.Guard) || IsType(spec, JobColumns.Patrol));

        private static bool IsType(JobSpecModel spec, string typeId) =>
            string.Equals(spec.TypeId, typeId, StringComparison.Ordinal);

        private static bool IsInventoryType(string typeId) =>
            string.Equals(typeId, HaulJobArgs.TypeId, StringComparison.Ordinal) ||
            string.Equals(typeId, ScavengeJobArgs.LootTypeId, StringComparison.Ordinal) ||
            string.Equals(typeId, ScavengeJobArgs.SearchTypeId, StringComparison.Ordinal);
    }
}
