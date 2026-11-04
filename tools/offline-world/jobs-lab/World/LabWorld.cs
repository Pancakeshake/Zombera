// LabWorld.cs — the lab's board host: roster, movement, clock forwarding, scheduler cadence and telemetry.
using System;
using System.Collections.Generic;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.JobsLab.World
{
    internal sealed partial class LabWorld
    {
        private readonly Dictionary<long, JobId> _claim = new();
        private readonly Dictionary<string, LandscapeHandler> _landscape = new(StringComparer.Ordinal);
        private HaulJobHandler _haulHandler;
        private ScavengeJobHandler _scavengeHandler;
        private GuardJobHandler _guardHandler;
        private PatrolJobHandler _patrolHandler;
        private float _schedulerAccumulator;

        private LabWorld(ScenarioModel scenario, LabRun run)
        {
            Scenario = scenario;
            Run = run;
            Clock = new LabClock(scenario.StartHour, scenario.StartDay);
            Travel = new LabTravelCost();
            Board = new JobBoard { TravelCost = Travel };
            Clock.GameHoursAdvanced += OnHours;
        }

        public ScenarioModel Scenario { get; }

        public LabRun Run { get; }

        public LabClock Clock { get; }

        public LabTravelCost Travel { get; }

        public JobBoard Board { get; private set; }

        public List<LabWorker> Workers { get; } = new();

        public List<IJobWorker> Roster { get; } = new();

        public LabInventory Inventory { get; private set; }

        public Dictionary<string, JobId> JobIds { get; } = new(StringComparer.Ordinal);

        public Dictionary<long, string> JobNames { get; } = new();

        public Dictionary<string, JobSpecModel> Specs { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, LabWorker> WorkersByName { get; } = new(StringComparer.Ordinal);

        public double Now { get; set; }

        public int NonStandingCount { get; private set; }

        public static LabWorld Build(ScenarioModel scenario, LabRun run)
        {
            var world = new LabWorld(scenario, run);
            for (var i = 0; i < scenario.Walls.Count; i++)
            {
                var wall = scenario.Walls[i];
                var blocks = !string.Equals(wall.Mode, "detour", StringComparison.OrdinalIgnoreCase);
                world.Travel.Walls.Add(new WallRect(wall.X0, wall.Z0, wall.X1, wall.Z1, blocks));
            }

            world.BuildWorkers();
            if (scenario.Inventory != null)
            {
                world.Inventory = LabInventory.Build(scenario, world.Workers);
            }

            world.BuildHandlers();
            world.Board.QuietHours = scenario.QuietHours;
            foreach (var spec in scenario.Jobs)
            {
                world.Specs[spec.Name] = spec;
                if (!spec.IsStanding)
                {
                    world.NonStandingCount++;
                }
            }

            foreach (var spec in scenario.Jobs)
            {
                var id = world.Board.Post(BuildSpec(spec));
                world.JobIds[spec.Name] = id;
                world.JobNames[id.Value] = spec.Name;
            }

            world.TrackRoutes();
            world.BindStandingRoutes();
            world.Subscribe();
            world.AttachRouting();
            world.UpdateAtWorkPoints();
            return world;
        }

        // ---------------------------------------------------------------- build

        private void BuildWorkers()
        {
            for (var i = 0; i < Scenario.Workers.Count; i++)
            {
                var spec = Scenario.Workers[i];
                var worker = new LabWorker(spec.Id, spec.Name, spec.SaveKey, new JobVec2(spec.X, spec.Z))
                {
                    IsPlayerLeader = spec.Leader || string.Equals(spec.Name, Scenario.Leader, StringComparison.Ordinal),
                    Sleeping = spec.Sleeping,
                    SleepForced = spec.Sleeping
                };

                if (spec.Columns != null && spec.Columns.Count > 0)
                {
                    worker.AllColumns = false;
                    for (var c = 0; c < spec.Columns.Count; c++)
                    {
                        worker.Columns.Add(spec.Columns[c]);
                    }
                }

                if (spec.Skills != null)
                {
                    foreach (var pair in spec.Skills)
                    {
                        worker.Skills[pair.Key] = pair.Value;
                    }
                }

                var profile = Board.Profiles.GetOrCreate(worker.WorkerId, worker.SaveKey);
                profile.Leash = ScenarioLoader.ParseLeash(spec.Leash);
                profile.Fatigue01 = Math.Clamp(spec.StartFatigue, 0f, 1f);
                profile.FatigueStopped = profile.Fatigue01 >= FatigueModel.StopThreshold;
                profile.Schedule = ScenarioLoader.ParseSchedule(spec.Schedule ?? Scenario.DefaultSchedule, spec.ScheduleSlots);
                if (spec.LegacyPriorities != null)
                {
                    JobSaveMigration.MigrateLegacyProfile(spec.LegacyPriorities, spec.LegacyNames, profile);
                }
                else if (spec.Priorities != null)
                {
                    for (var c = 0; c < spec.Priorities.Length && c < JobColumns.Count; c++)
                    {
                        if (spec.Priorities[c] > 0)
                        {
                            profile.SetByPlayer(c, spec.Priorities[c]);
                        }
                    }
                }

                Run.NoteProfile(worker.Name, profile);

                var mask = new bool[DaySchedule.HourCount];
                for (var hour = 0; hour < DaySchedule.HourCount; hour++)
                {
                    mask[hour] = profile.Schedule[hour] == ScheduleSlot.Sleep;
                }

                Run.SleepMask[worker.Name] = mask;
                Workers.Add(worker);
                WorkersByName[worker.Name] = worker;
                Roster.Add(worker);
            }
        }

        public LandscapeHandler LandscapeOf(string jobName) =>
            jobName != null && _landscape.TryGetValue(jobName, out var handler) ? handler : null;

        private void Subscribe()
        {
            Board.JobStateChanged += OnJobStateChanged;
            Board.ClaimChanged += OnClaimChanged;
            Board.XpAwarded += OnXpAwarded;
        }

        private void Unsubscribe()
        {
            Board.JobStateChanged -= OnJobStateChanged;
            Board.ClaimChanged -= OnClaimChanged;
            Board.XpAwarded -= OnXpAwarded;
        }

        // ---------------------------------------------------------------- events

        private void OnJobStateChanged(JobId id, JobState state)
        {
            if (!JobNames.TryGetValue(id.Value, out var name))
            {
                return;
            }

            Run.FinalState[name] = state;
            if (state == JobState.Done)
            {
                Run.Done.Add(name);
                Run.FinalProgress[name] = 1f;
            }
            else if (state == JobState.Cancelled)
            {
                Run.FinalProgress[name] = Run.LastProgress.TryGetValue(name, out var progress) ? progress : 0f;
            }
        }

        private void OnClaimChanged(long workerId, JobId jobId)
        {
            var workerName = WorkerName(workerId);
            if (jobId.IsNone)
            {
                if (!_claim.TryGetValue(workerId, out var previous))
                {
                    return;
                }

                _claim.Remove(workerId);
                var previousName = JobNames.TryGetValue(previous.Value, out var name) ? name : previous.Value.ToString();
                var progress = 0f;
                if (Board.TryGetJob(previous, out var view))
                {
                    progress = view.Progress01;
                }
                else if (Run.LastProgress.TryGetValue(previousName, out var last))
                {
                    progress = last;
                }

                var reason = Run.LastInterrupt.TryGetValue(previous.Value.ToString(), out var stored)
                    ? stored
                    : InterruptReason.Ordered;
                Run.NoteRelease(workerName, previousName, Now, Clock.Hour, progress, reason);
                return;
            }

            if (_claim.TryGetValue(workerId, out var current) && current.Value == jobId.Value)
            {
                // Retarget on the same job: the work point moved to the worker's next cell.
                if (JobNames.TryGetValue(jobId.Value, out var retargeted))
                {
                    Run.NoteWorkPoint(retargeted, WorkPointOf(workerId));
                }

                return;
            }

            _claim[workerId] = jobId;
            var jobName = JobNames.TryGetValue(jobId.Value, out var claimed) ? claimed : jobId.Value.ToString();
            var progressAtClaim = Board.TryGetJob(jobId, out var claimedView) ? claimedView.Progress01 : 0f;
            Run.NoteClaim(workerName, jobName, Now, Clock.Hour, WorkPointOf(workerId), progressAtClaim);
        }

        private void OnXpAwarded(long workerId, string skill, float amount) =>
            Run.NoteXp(Now, WorkerName(workerId), skill, amount);

        private string WorkerName(long workerId)
        {
            foreach (var worker in Workers)
            {
                if (worker.WorkerId == workerId)
                {
                    return worker.Name;
                }
            }

            return workerId.ToString();
        }

        // ---------------------------------------------------------------- host

        public JobPolicyContext Context()
        {
            var context = new JobPolicyContext
            {
                Hour = Clock.Hour,
                IsNight = JobPolicy.IsNightHour(Clock.Hour),
                Posture = Board.Posture,
                QuietHours = Board.QuietHours
            };

            if (Scenario.Base != null)
            {
                context.HasBase = true;
                context.BaseAnchor = new JobVec2(Scenario.Base.X, Scenario.Base.Z);
                context.BaseRadius = Scenario.Base.Radius > 0f ? Scenario.Base.Radius : JobPolicy.DefaultBaseRadius;
            }

            if (!string.IsNullOrEmpty(Scenario.Leader) && WorkersByName.TryGetValue(Scenario.Leader, out var leader))
            {
                context.HasLeader = true;
                context.LeaderPosition = leader.Position;
            }

            return context;
        }

        public void Step(float dtSeconds)
        {
            UpdateSleep();
            MoveWorkers(dtSeconds);
            UpdateAtWorkPoints();
            Clock.Advance(dtSeconds * LabClock.HoursPerRealSecond);
            _schedulerAccumulator += dtSeconds;
            while (_schedulerAccumulator >= 0.5f)
            {
                _schedulerAccumulator -= 0.5f;
                var context = Context();
                Board.RunScheduler(Roster, in context, 2);
            }
        }

        public void Jump(float hours)
        {
            Board.OnClockJumped(hours, Roster);
            Clock.Jump(hours);
            UpdateAtWorkPoints();
        }

        private void OnHours(float hours)
        {
            Board.AdvanceWork(hours * 60f, Roster);
            Board.TickPosture(Clock.AbsoluteHour);
        }

        // The schedule decides sleep, except when a step pins it (the clock-jump scenario). A fatigue-stopped
        // member rests on the ground in any slot once it is no longer walking, so the default Any schedule
        // recovers instead of standing at 1.0 forever.
        private void UpdateSleep()
        {
            var hour = JobPolicy.HourIndex(Clock.Hour);
            for (var i = 0; i < Workers.Count; i++)
            {
                var worker = Workers[i];
                if (worker.SleepForced)
                {
                    worker.Sleeping = true;
                    worker.RestingOnGround = false;
                    continue;
                }

                if (!Board.Profiles.TryGet(worker.WorkerId, out var profile))
                {
                    continue;
                }

                var sleepSlot = DaySchedule.SlotAt(profile.Schedule, hour) == ScheduleSlot.Sleep;
                worker.RestingOnGround = !sleepSlot && profile.FatigueStopped && !HasMoveTarget(worker);
                worker.Sleeping = sleepSlot || worker.RestingOnGround;
            }
        }

        private bool HasMoveTarget(LabWorker worker)
        {
            if (!_claim.TryGetValue(worker.WorkerId, out var id) || !Board.TryGetJob(id, out _))
            {
                return false;
            }

            var point = WorkPointOf(worker.WorkerId, out var radius);
            var arrival = MathF.Max(radius, 1f) + 0.05f;
            return worker.Position.Distance(point) > arrival;
        }

        private void MoveWorkers(float dtSeconds)
        {            for (var i = 0; i < Workers.Count; i++)
            {
                var worker = Workers[i];
                if (worker.Sleeping || !_claim.ContainsKey(worker.WorkerId))
                {
                    continue;
                }

                worker.MoveToward(WorkPointOf(worker.WorkerId), worker.MoveSpeed * dtSeconds);
            }
        }

        private void UpdateAtWorkPoints()
        {
            for (var i = 0; i < Workers.Count; i++)
            {
                var worker = Workers[i];
                worker.InBed = worker.Sleeping && !worker.RestingOnGround;
                if (!_claim.TryGetValue(worker.WorkerId, out var id) ||
                    !Board.TryGetJob(id, out var view))
                {
                    worker.AtWorkPoint = false;
                    continue;
                }

                var point = WorkPointOf(worker.WorkerId, out var radius);
                var arrival = MathF.Max(radius, 1f) + 0.05f;
                worker.AtWorkPoint = !worker.Sleeping && worker.Position.Distance(point) <= arrival;
            }
        }

        public JobVec2 WorkPointOf(long workerId)
        {
            return WorkPointOf(workerId, out _);
        }

        public JobVec2 WorkPointOf(long workerId, out float radius)
        {
            radius = 1.5f;
            if (!_claim.TryGetValue(workerId, out var id))
            {
                return default;
            }

            if (!Board.TryGetJob(id, out var view))
            {
                return default;
            }

            radius = view.Radius;
            LabWorker worker = null;
            for (var i = 0; i < Workers.Count; i++)
            {
                if (Workers[i].WorkerId == workerId)
                {
                    worker = Workers[i];
                    break;
                }
            }

            if (worker != null &&
                Board.TryGetHandler(view.TypeId, out var handler) &&
                handler.TryGetWorkPoint(worker, in view, out var point, out var workRadius))
            {
                radius = workRadius;
                return point;
            }

            return view.Position;
        }

        // ---------------------------------------------------------------- observe

        public void Observe(double t)
        {
            Run.NotePosture(t, Board.Posture);
            Inventory?.CaptureStoreCounts(Run);
            for (var i = 0; i < Scenario.Jobs.Count; i++)
            {
                var spec = Scenario.Jobs[i];
                var open = Board.TryGetJob(JobIds[spec.Name], out var view);
                Run.JobOpen[spec.Name] = open;
                if (!open)
                {
                    if (!Run.FinalState.ContainsKey(spec.Name))
                    {
                        Run.FinalState[spec.Name] = JobState.Done;
                        Run.FinalProgress[spec.Name] = 1f;
                    }

                    continue;
                }

                Run.FinalState[spec.Name] = view.State;
                Run.FinalProgress[spec.Name] = view.Progress01;
                if (Run.LastProgress.TryGetValue(spec.Name, out var previous) &&
                    MathF.Abs(previous - view.Progress01) < 1e-6f)
                {
                    continue;
                }

                Run.Progress.Add(new ProgressSample(t, spec.Name, view.Progress01));
                Run.LastProgress[spec.Name] = view.Progress01;
            }

            for (var i = 0; i < Workers.Count; i++)
            {
                var worker = Workers[i];
                if (!Board.Profiles.TryGet(worker.WorkerId, out var profile))
                {
                    continue;
                }

                Run.NoteFatigue(worker.Name, t, profile.Fatigue01);
                if (worker.AtWorkPoint && !worker.Sleeping && _claim.ContainsKey(worker.WorkerId))
                {
                    var ratio = FatigueModel.NeedsMultiplier(profile.Fatigue01);
                    Run.NoteNeed(t, Clock.Hour, worker.Name, ratio);
                }
            }

            CountConcurrent();
        }

        public bool AllNonStandingDone() => Run.Done.Count >= NonStandingCount;
    }
}
