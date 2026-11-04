// LabWorld.Frames.cs — frame snapshots and the concurrent-claim counter for the PNG renderer.
using System;
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.JobsLab.World
{
    internal sealed partial class LabWorld
    {
        private void CountConcurrent()
        {
            foreach (var pair in _claim)
            {
                var name = JobNames.TryGetValue(pair.Value.Value, out var found) ? found : null;
                if (name == null)
                {
                    continue;
                }

                var count = 0;
                foreach (var other in _claim)
                {
                    if (other.Value.Value == pair.Value.Value)
                    {
                        count++;
                    }
                }

                Run.ConcurrentMax.TryGetValue(name, out var best);
                if (count > best)
                {
                    Run.ConcurrentMax[name] = count;
                }
            }
        }

        public FrameSnapshot Snapshot(double t)
        {
            var frame = new FrameSnapshot { T = t, Hour = Clock.Hour, Posture = Board.Posture };
            for (var i = 0; i < Workers.Count; i++)
            {
                var worker = Workers[i];
                var state = "idle";
                if (worker.Sleeping)
                {
                    state = "sleep";
                }
                else if (_claim.ContainsKey(worker.WorkerId))
                {
                    state = worker.AtWorkPoint ? "work" : "travel";
                }

                frame.Workers.Add(new WorkerDot
                {
                    Name = worker.Name,
                    X = worker.Position.X,
                    Z = worker.Position.Z,
                    State = state
                });
            }

            for (var i = 0; i < Scenario.Jobs.Count; i++)
            {
                var spec = Scenario.Jobs[i];
                var state = Run.FinalState.TryGetValue(spec.Name, out var known) ? known : JobState.Posted;
                var progress = Run.FinalProgress.TryGetValue(spec.Name, out var p) ? p : 0f;
                if (Board.TryGetJob(JobIds[spec.Name], out var view))
                {
                    state = view.State;
                    progress = view.Progress01;
                }

                frame.Jobs.Add(new JobSquare
                {
                    Name = spec.Name,
                    X = spec.X,
                    Z = spec.Z,
                    Column = spec.ColumnId,
                    State = state,
                    Progress = progress
                });
            }

            foreach (var pair in _claim)
            {
                LabWorker worker = null;
                for (var i = 0; i < Workers.Count; i++)
                {
                    if (Workers[i].WorkerId == pair.Key)
                    {
                        worker = Workers[i];
                        break;
                    }
                }

                if (worker == null || !JobNames.TryGetValue(pair.Value.Value, out var jobName) ||
                    !Specs.TryGetValue(jobName, out var spec))
                {
                    continue;
                }

                frame.Claims.Add(new ClaimLine
                {
                    X0 = worker.Position.X,
                    Z0 = worker.Position.Z,
                    X1 = spec.X,
                    Z1 = spec.Z
                });
            }

            return frame;
        }
    }
}
