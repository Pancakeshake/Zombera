// LabWorld.Restore.cs — restore a captured board into a fresh one and re-post every owner.
using System;
using System.Collections.Generic;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.JobsLab.World
{
    internal sealed partial class LabWorld
    {
        // ---------------------------------------------------------------- restore

        public void Restore(JobBoardSaveData data)
        {
            Unsubscribe();
            Board = new JobBoard { TravelCost = Travel, QuietHours = Scenario.QuietHours };
            if (Inventory != null)
            {
                _haulHandler = new HaulJobHandler(new LabHaulStoreResolver(Inventory));
                _scavengeHandler = new ScavengeJobHandler(new LabScavengeSource(Inventory));
            }

            RegisterScenarioHandlers();

            Board.Restore(data);
            _claim.Clear();
            for (var i = 0; i < Workers.Count; i++)
            {
                Workers[i].AtWorkPoint = false;
            }

            // Owners re-register inside the first tick; the board re-binds instead of duplicating.
            for (var i = 0; i < Scenario.Jobs.Count; i++)
            {
                var spec = Scenario.Jobs[i];
                var kind = ScenarioLoader.ParseOwnerKind(spec.OwnerKind);
                if (kind == OwnerKind.None || kind == OwnerKind.Board)
                {
                    continue;
                }

                var id = Board.Post(BuildSpec(spec));
                JobIds[spec.Name] = id;
                JobNames[id.Value] = spec.Name;
            }

            TrackRoutes();
            BindStandingRoutes();
            Subscribe();
            UpdateAtWorkPoints();
        }

        private static JobSpec BuildSpec(JobSpecModel model, string typeIdOverride = null)
        {
            var position = new JobVec2(model.X, model.Z);
            var typeId = typeIdOverride ?? model.TypeId;
            if (string.Equals(typeId, HaulJobArgs.TypeId, StringComparison.Ordinal))
            {
                return HaulJobArgs.CreateJob(
                    model.DefId,
                    model.Quantity,
                    position,
                    model.Radius,
                    model.SourceStore,
                    model.DestinationStore,
                    model.FilterTag,
                    model.MaxWorkers,
                    model.Bias);
            }

            if (string.Equals(typeId, ScavengeJobArgs.LootTypeId, StringComparison.Ordinal) ||
                string.Equals(typeId, ScavengeJobArgs.SearchTypeId, StringComparison.Ordinal))
            {
                return ScavengeJobArgs.CreateJob(
                    typeId,
                    model.StationId,
                    position,
                    model.Radius,
                    model.OwnerId,
                    model.Bias);
            }

            return new JobSpec
            {
                TypeId = typeId,
                ColumnId = model.ColumnId,
                Position = position,
                RectSize = new JobVec2(model.RectX, model.RectZ),
                Radius = model.Radius,
                WorkAmount = model.WorkAmount,
                MinLevel = model.MinLevel,
                StationId = model.StationId,
                OwnerKind = (byte)ScenarioLoader.ParseOwnerKind(model.OwnerKind),
                OwnerId = model.OwnerId,
                MaxWorkers = model.MaxWorkers,
                Noise = ScenarioLoader.ParseNoise(model.Noise),
                Outdoor = model.Outdoor,
                Repeat = model.Repeat,
                PriorityBias = model.Bias
            };
        }
    }
}
