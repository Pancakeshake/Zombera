// LabSimulation.cs — drives one scenario: timed steps, the clock/scheduler cadence, frames and round-trip.
using System;
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.JobsLab.World
{
    internal static class LabSimulation
    {
        public static LabRun Execute(ScenarioModel scenario, LabRun plain)
        {
            var run = new LabRun(scenario.Name);
            var world = LabWorld.Build(scenario, run);
            var dt = scenario.DtSeconds <= 0f ? 0.5f : scenario.DtSeconds;
            var steps = Math.Max(1, (int)Math.Round(scenario.MaxSeconds / dt));
            var snapshotEvery = Math.Max(1, (int)Math.Round(steps / 600.0));
            var pending = new List<StepSpec>(scenario.Steps);
            pending.Sort((a, b) => a.AtSeconds.CompareTo(b.AtSeconds));

            run.Frames.Add(world.Snapshot(0.0));
            var next = 0;
            var restored = false;
            for (var index = 0; index < steps; index++)
            {
                var t = index * dt;
                world.Now = t;
                var jumped = false;
                while (next < pending.Count && pending[next].AtSeconds <= t + 1e-6f)
                {
                    jumped |= ApplyStep(world, pending[next++], run);
                }

                if (!jumped)
                {
                    world.Step(dt);
                }

                world.Now = t + dt;
                world.Observe(t + dt);
                if (plain != null && scenario.RoundTrip != null && !restored &&
                    t + dt >= scenario.RoundTrip.CaptureAtSeconds)
                {
                    var data = world.Board.Capture();
                    world.Restore(data);
                    restored = true;
                    run.Count("roundtrip.restored");
                }

                if (index % snapshotEvery == 0)
                {
                    run.Frames.Add(world.Snapshot(t + dt));
                }

                run.Steps = index + 1;
                run.DurationSeconds = t + dt;
                if (scenario.StopWhenAllDone && world.AllNonStandingDone())
                {
                    break;
                }
            }

            run.Frames.Add(world.Snapshot(run.DurationSeconds));
            run.Plain = plain;
            return run;
        }

        private static bool ApplyStep(LabWorld world, StepSpec step, LabRun run)
        {
            var kind = step.Kind ?? "";
            switch (kind)
            {
                case "release":
                {
                    var worker = Find(world, step.Worker);
                    if (worker != null)
                    {
                        world.Board.Release(worker.WorkerId, ScenarioLoader.ParseInterrupt(step.Reason));
                    }

                    return false;
                }

                case "moveWorker":
                {
                    var worker = Find(world, step.Worker);
                    worker?.SetPosition(step.X, step.Z);

                    // Another worker arriving can change a claim-time rule (the night buddy), so re-decide.
                    world.Board.MarkAllDirty();
                    return false;
                }

                case "setEligible":
                {
                    var worker = Find(world, step.Worker);
                    if (worker != null)
                    {
                        worker.Eligible = step.Flag;
                        if (step.Flag)
                        {
                            world.Board.MarkDirty(worker.WorkerId);
                        }
                    }

                    return false;
                }

                case "setSleeping":
                {
                    var worker = Find(world, step.Worker);
                    if (worker != null)
                    {
                        worker.SleepForced = step.Flag;
                        worker.Sleeping = step.Flag;
                        if (!step.Flag)
                        {
                            world.Board.MarkDirty(worker.WorkerId);
                        }
                    }

                    return false;
                }

                case "registerContainer":
                    world.RegisterContainerOfJob(step.Job);
                    return false;

                case "destroyContainer":
                    world.DestroyContainerOfJob(step.Job);
                    return false;

                case "setFatigue":
                {
                    var worker = Find(world, step.Worker);
                    if (worker != null && world.Board.Profiles.TryGet(worker.WorkerId, out var profile))
                    {
                        profile.Fatigue01 = Math.Clamp(step.Value, 0f, 1f);
                        profile.FatigueStopped = profile.Fatigue01 >= FatigueModel.StopThreshold;
                    }

                    return false;
                }

                case "raisePosture":
                    world.Board.RaisePosture(ScenarioLoader.ParsePosture(step.Posture), world.Clock.AbsoluteHour,
                        step.Reason ?? "lab");
                    return false;

                case "setQuietHours":
                    world.Board.QuietHours = step.Flag;
                    world.Board.MarkAllDirty();
                    return false;

                case "reportSpotted":
                {
                    var worker = Find(world, step.Worker);
                    var workerId = worker != null ? worker.WorkerId : 0L;
                    world.Board.ReportSpotted(
                        ScenarioLoader.ParseAwareness(step.Awareness),
                        workerId,
                        new JobVec2(step.X, step.Z),
                        world.Clock.AbsoluteHour,
                        step.Reason ?? "spotted");
                    return false;
                }

                case "reportNoise":
                    world.Board.ReportNoise(world.Clock.AbsoluteHour, step.Reason ?? "noise");
                    return false;

                case "clockJump":
                    world.Jump(step.Hours);
                    run.Count("clockJump");
                    return true;

                default:
                    throw new InvalidOperationException("unknown step kind '" + kind + "'");
            }
        }

        private static LabWorker Find(LabWorld world, string name) =>
            name != null && world.WorkersByName.TryGetValue(name, out var worker) ? worker : null;
    }
}
