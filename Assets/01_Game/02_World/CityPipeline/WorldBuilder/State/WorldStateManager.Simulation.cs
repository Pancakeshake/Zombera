using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Simulation;

namespace Zombera.World.CityPipeline.WorldBuilder.State
{
    public sealed partial class WorldStateManager
    {
        public IReadOnlyList<PoiState> CopyDiscoveredRegionalSites()
        {
            var result = new List<PoiState>();
            if (_state?.tiles == null)
                return result;
            foreach (var tile in _state.tiles)
                foreach (var poi in tile.pois)
                    if (poi is { discovered: true, regionalAccessRoadId: not 0 })
                        result.Add(WorldStateCloner.Clone(poi));
            return result;
        }

        public bool RevealRegionalSites(Vector2 position, float radius)
        {
            if (!RegionalWorldSimulation.HasUndiscoveredSiteNear(_state, position, radius))
                return false;
            return TryApplySimulationTransaction("Discover regional sites.",
                (state, changes) => RegionalWorldSimulation.RevealNear(state, position, radius, changes),
                out _, out _);
        }

        internal bool TryApplySimulationTransaction(
            string reason,
            Action<WorldState, WorldStateChangeSet> mutation,
            out WorldStateChangeSet changes,
            out WorldValidationReport report)
        {
            changes = CreateChangeSet(reason);
            if (!CanMutate(Revision, out report))
                return false;

            if (mutation == null)
            {
                report = ErrorReport("Simulation mutation delegate is null.");
                return false;
            }

            var candidate = WorldStateCloner.Clone(_state, copyRegionalLayout: false);
            candidate.clock ??= new WorldSimulationClockState();
            candidate.pendingEvents ??= new();
            candidate.eventHistory ??= new();
            mutation(candidate, changes);
            return TryCommitCandidate(
                candidate,
                changes,
                WorldStateLifecycleReason.Mutated,
                out report);
        }
    }
}
