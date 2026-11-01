// Shared test doubles for the pure jobs core: FakeWorker, FakeHandler, FakeTravelCost and FakeLight.
using System;
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class FakeWorker : IJobWorker
    {
        private readonly Dictionary<string, int> _levels = new(StringComparer.Ordinal);
        private readonly HashSet<string> _closedColumns = new(StringComparer.Ordinal);

        public FakeWorker(long workerId, string saveKey)
        {
            WorkerId = workerId;
            SaveKey = saveKey;
        }

        public long WorkerId { get; }

        public string SaveKey { get; }

        public JobVec2 Position { get; set; }

        public bool IsPlayerLeader { get; set; }

        public bool EligibleNow { get; set; } = true;

        public bool IsHeldForCombat { get; set; }

        public bool IsAtWorkPoint { get; set; }

        public bool IsSleeping { get; set; }

        public bool IsInBed { get; set; }

        public float BodyWorkMultiplier { get; set; } = 1f;

        public FakeWorker WithLevel(string skillKey, int level)
        {
            _levels[skillKey] = level;
            return this;
        }

        public FakeWorker WithAllSkills(int level)
        {
            _levels["vigilance"] = level;
            _levels["medical"] = level;
            _levels["engineering"] = level;
            _levels["landscaping"] = level;
            _levels["crafting"] = level;
            _levels["strength"] = level;
            _levels["scavenging"] = level;
            return this;
        }

        public FakeWorker CloseColumn(string columnId)
        {
            _closedColumns.Add(columnId);
            return this;
        }

        public int LevelOf(string skillKey) =>
            !string.IsNullOrEmpty(skillKey) && _levels.TryGetValue(skillKey, out var level) ? level : 0;

        public bool CanUseColumn(string columnId) =>
            string.IsNullOrEmpty(columnId) || !_closedColumns.Contains(columnId);
    }

    public sealed class FakeHandler : IJobWorkHandler
    {
        private int _resultIndex;

        public bool CanStartResult = true;

        public WorkResult Result = WorkResult.Continue;

        // Optional scripted results: each tick takes the next entry, then falls back to Result.
        public WorkResult[] Results;

        public int Completed;

        public int Interrupted;

        public InterruptReason LastReason;

        public int WorkPointCalls;

        public bool HasWorkPoint;

        public JobVec2 WorkPoint;

        public bool CanStart(in IJobWorker worker, in JobView job) => CanStartResult;

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            if (Results != null && _resultIndex < Results.Length)
            {
                return Results[_resultIndex++];
            }

            return Result;
        }

        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
        {
            Interrupted++;
            LastReason = reason;
        }

        public void OnCompleted(in JobView job) => Completed++;

        public bool TryGetWorkPoint(
            in IJobWorker worker,
            in JobView job,
            out JobVec2 point,
            out float radius)
        {
            WorkPointCalls++;
            point = HasWorkPoint ? WorkPoint : job.Position;
            radius = job.Radius;
            return true;
        }
    }

    // Maps a destination to a travel estimate so path length can differ from straight-line distance.
    public sealed class FakeTravelCost : IJobTravelCost
    {
        public Func<JobVec2, TravelEstimate> Map;

        public int Calls;

        public TravelEstimate Estimate(long workerId, JobVec2 from, JobVec2 to)
        {
            Calls++;
            if (Map != null)
            {
                return Map(to);
            }

            var meters = from.Distance(to);
            return new TravelEstimate(meters, meters / 1.4f, true);
        }
    }

    public sealed class FakeLight : IJobLightQuery
    {
        public bool Lit;

        public bool IsLit(JobVec2 position) => Lit;
    }
}
