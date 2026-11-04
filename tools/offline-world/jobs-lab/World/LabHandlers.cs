// LabHandlers.cs — one fake handler per column, plus a 4-cell landscape handler that retargets on cell completion.
using System;
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.JobsLab.World
{
    // Work until the job's own progress reaches the work amount; standing jobs (WorkAmount 0) never finish.
    internal sealed class SimpleJobHandler : IJobWorkHandler
    {
        private readonly ILabTelemetry _telemetry;

        public SimpleJobHandler(ILabTelemetry telemetry)
        {
            _telemetry = telemetry;
        }

        public bool CanStart(in IJobWorker worker, in JobView job) => true;

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            if (job.WorkAmount <= 0.01f)
            {
                return WorkResult.Continue;
            }

            var remaining = job.WorkAmount * (1f - job.Progress01);
            return dtWork >= remaining ? WorkResult.Done : WorkResult.Continue;
        }

        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason) =>
            _telemetry.Interrupt(job.Id, worker.WorkerId, reason);

        public void OnCompleted(in JobView job)
        {
        }

        public bool TryGetWorkPoint(in IJobWorker worker, in JobView job, out JobVec2 point, out float radius)
        {
            point = job.Position;
            radius = job.Radius > 0f ? job.Radius : 1.5f;
            return true;
        }
    }

    // One landscape brush op split into cells: every worker takes the nearest unclaimed cell and re-asks on Retarget.
    internal sealed class LandscapeHandler : IJobWorkHandler
    {
        private readonly ILabTelemetry _telemetry;
        private readonly List<Cell> _cells = new();
        private readonly Dictionary<long, int> _owned = new();
        private readonly float _cellWork;
        private readonly float _radius;

        public LandscapeHandler(ILabTelemetry telemetry, IReadOnlyList<CellSpec> cells, float workAmount)
        {
            _telemetry = telemetry;
            for (var i = 0; i < cells.Count; i++)
            {
                _cells.Add(new Cell { X = cells[i].X, Z = cells[i].Z });
            }

            _cellWork = workAmount / Math.Max(1, _cells.Count);
            _radius = 4f;
        }

        public int CellCount => _cells.Count;

        public int DoneCells
        {
            get
            {
                var done = 0;
                for (var i = 0; i < _cells.Count; i++)
                {
                    if (_cells[i].Done)
                    {
                        done++;
                    }
                }

                return done;
            }
        }

        public bool CanStart(in IJobWorker worker, in JobView job) => true;

        public bool TryGetWorkPoint(in IJobWorker worker, in JobView job, out JobVec2 point, out float radius)
        {
            radius = _radius;
            if (_owned.TryGetValue(worker.WorkerId, out var owned) && !_cells[owned].Done)
            {
                point = new JobVec2(_cells[owned].X, _cells[owned].Z);
                return true;
            }

            var index = NearestFreeCell(worker.Position);
            if (index < 0)
            {
                point = job.Position;
                return false;
            }

            _owned[worker.WorkerId] = index;
            _telemetry?.Count("landscape.assign");
            point = new JobVec2(_cells[index].X, _cells[index].Z);
            return true;
        }

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            if (!_owned.TryGetValue(worker.WorkerId, out var index))
            {
                if (!TryGetWorkPoint(worker, in job, out _, out _))
                {
                    return WorkResult.Blocked;
                }

                index = _owned[worker.WorkerId];
            }

            var cell = _cells[index];
            cell.Work += dtWork;
            if (cell.Work < _cellWork)
            {
                return WorkResult.Continue;
            }

            cell.Done = true;
            _owned.Remove(worker.WorkerId);
            _telemetry?.Count("landscape.cellDone");
            if (DoneCells >= _cells.Count)
            {
                _telemetry?.Count("landscape.allDone");
                return WorkResult.Done;
            }

            _telemetry?.Count("landscape.retarget");
            return WorkResult.Retarget;
        }

        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
        {
            // Progress kept: the worker's cell work stays where it was; the claim is simply given up.
            _telemetry?.Interrupt(job.Id, worker.WorkerId, reason);
        }

        public void OnCompleted(in JobView job)
        {
        }

        private int NearestFreeCell(JobVec2 from)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < _cells.Count; i++)
            {
                var cell = _cells[i];
                if (cell.Done || IsOwnedByOther(i))
                {
                    continue;
                }

                var dx = cell.X - from.X;
                var dz = cell.Z - from.Z;
                var distance = (dx * dx) + (dz * dz);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            return best;
        }

        private bool IsOwnedByOther(int index)
        {
            foreach (var pair in _owned)
            {
                if (pair.Value == index)
                {
                    return true;
                }
            }

            return false;
        }

        private sealed class Cell
        {
            public float X;
            public float Z;
            public float Work;
            public bool Done;
        }
    }
}
