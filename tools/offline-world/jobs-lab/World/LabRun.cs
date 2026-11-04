// LabRun.cs — everything one scenario run observed, plus the frames the renderer needs.
using System;
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.JobsLab.World
{
    internal readonly struct ProgressSample
    {
        public readonly double T;
        public readonly string Job;
        public readonly float Progress;

        public ProgressSample(double t, string job, float progress)
        {
            T = t;
            Job = job;
            Progress = progress;
        }
    }

    internal readonly struct FatigueSample
    {
        public readonly double T;
        public readonly string Worker;
        public readonly float Fatigue;

        public FatigueSample(double t, string worker, float fatigue)
        {
            T = t;
            Worker = worker;
            Fatigue = fatigue;
        }
    }

    internal readonly struct NeedSample
    {
        public readonly double T;
        public readonly float Hour;
        public readonly string Worker;
        public readonly float Ratio;

        public NeedSample(double t, float hour, string worker, float ratio)
        {
            T = t;
            Hour = hour;
            Worker = worker;
            Ratio = ratio;
        }
    }

    internal readonly struct XpSample
    {
        public readonly double T;
        public readonly string Worker;
        public readonly string Skill;
        public readonly float Amount;

        public XpSample(double t, string worker, string skill, float amount)
        {
            T = t;
            Worker = worker;
            Skill = skill;
            Amount = amount;
        }
    }

    internal readonly struct PostureSample
    {
        public readonly double T;
        public readonly ThreatPosture Posture;

        public PostureSample(double t, ThreatPosture posture)
        {
            T = t;
            Posture = posture;
        }
    }

    internal readonly struct ClaimSample
    {
        public readonly double T;
        public readonly float Hour;
        public readonly string Worker;
        public readonly string Job;
        public readonly bool IsClaim;
        public readonly InterruptReason Reason;

        public ClaimSample(double t, float hour, string worker, string job, bool isClaim, InterruptReason reason)
        {
            T = t;
            Hour = hour;
            Worker = worker;
            Job = job;
            IsClaim = isClaim;
            Reason = reason;
        }
    }

    internal interface ILabTelemetry
    {
        void Interrupt(JobId job, long workerId, InterruptReason reason);

        void Count(string key);
    }

    internal sealed class LabRun : ILabTelemetry
    {
        public LabRun(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public double DurationSeconds;
        public int Steps;
        public LabRun Plain;

        public readonly List<AssertResult> Assertions = new();
        public readonly Dictionary<string, string> FirstClaim = new(StringComparer.Ordinal);
        public readonly Dictionary<string, double> FirstClaimTime = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int[]> ProfilePriorities = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> ProfilePlayerSet = new(StringComparer.Ordinal);
        public readonly Dictionary<string, List<string>> ClaimOrder = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> ClaimsOnJob = new(StringComparer.Ordinal);
        public readonly HashSet<string> Done = new(StringComparer.Ordinal);
        public readonly Dictionary<string, JobState> FinalState = new(StringComparer.Ordinal);
        public readonly Dictionary<string, float> FinalProgress = new(StringComparer.Ordinal);
        public readonly Dictionary<string, float> ReleaseProgress = new(StringComparer.Ordinal);
        public readonly Dictionary<string, float> LastProgress = new(StringComparer.Ordinal);
        public readonly Dictionary<string, HashSet<long>> WorkPoints = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> ConcurrentMax = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Counters = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> StoreQuantity = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> BagTotal = new(StringComparer.Ordinal);
        public readonly Dictionary<string, bool[]> SleepMask = new(StringComparer.Ordinal);
        public readonly Dictionary<string, float> MinFatigue = new(StringComparer.Ordinal);
        public readonly Dictionary<string, float> MaxFatigue = new(StringComparer.Ordinal);

        public readonly List<ProgressSample> Progress = new();
        public readonly List<FatigueSample> Fatigue = new();
        public readonly List<NeedSample> Needs = new();
        public readonly List<XpSample> Xp = new();
        public readonly List<PostureSample> Posture = new();
        public readonly List<ClaimSample> ClaimLog = new();
        public readonly List<FrameSnapshot> Frames = new();
        public readonly Dictionary<string, InterruptReason> LastInterrupt = new(StringComparer.Ordinal);
        public readonly Dictionary<string, bool> JobOpen = new(StringComparer.Ordinal);

        public ThreatPosture FinalPosture;
        public int Passed;
        public int Failed;

        public void Interrupt(JobId job, long workerId, InterruptReason reason)
        {
            LastInterrupt[job.Value.ToString()] = reason;
            Count("interrupt." + reason);
        }

        public void Count(string key)
        {
            Counters.TryGetValue(key, out var value);
            Counters[key] = value + 1;
        }

        public void NoteStore(string key, int quantity) => StoreQuantity[key] = quantity;

        public void NoteBagTotal(string defId, int quantity) => BagTotal[defId] = quantity;

        public int StoreCountOf(string key) => StoreQuantity.TryGetValue(key, out var value) ? value : -1;

        public int BagTotalOf(string defId) => BagTotal.TryGetValue(defId, out var value) ? value : -1;

        public void NoteClaim(string worker, string job, double t, float hour, JobVec2 workPoint, float progress)
        {
            ClaimLog.Add(new ClaimSample(t, hour, worker, job, true, InterruptReason.Ordered));
            ClaimsOnJob.TryGetValue(job, out var count);
            ClaimsOnJob[job] = count + 1;
            if (!FirstClaim.ContainsKey(worker))
            {
                FirstClaim[worker] = job;
                FirstClaimTime[worker] = t;
            }

            if (!ClaimOrder.TryGetValue(worker, out var order))
            {
                order = new List<string>();
                ClaimOrder[worker] = order;
            }

            if (!order.Contains(job))
            {
                order.Add(job);
            }

            NoteWorkPoint(job, workPoint);
            LastProgress[job] = progress;
        }

        public void NoteRelease(string worker, string job, double t, float hour, float progress, InterruptReason reason)
        {
            ClaimLog.Add(new ClaimSample(t, hour, worker, job, false, reason));
            if (!ReleaseProgress.ContainsKey(job))
            {
                ReleaseProgress[job] = progress;
            }

            LastProgress[job] = progress;
        }

        public void NoteWorkPoint(string job, JobVec2 workPoint)
        {
            if (!WorkPoints.TryGetValue(job, out var points))
            {
                points = new HashSet<long>();
                WorkPoints[job] = points;
            }

            points.Add(Pack(workPoint));
        }

        public void NoteProgress(string job, float progress)
        {
            if (LastProgress.TryGetValue(job, out var previous) && MathF.Abs(previous - progress) < 1e-6f)
            {
                return;
            }

            LastProgress[job] = progress;
        }

        public void NoteFatigue(string worker, double t, float fatigue)
        {
            if (Fatigue.Count > 0)
            {
                var last = Fatigue[Fatigue.Count - 1];
                if (last.Worker == worker && MathF.Abs(last.Fatigue - fatigue) < 1e-6f)
                {
                    return;
                }
            }

            Fatigue.Add(new FatigueSample(t, worker, fatigue));
            if (!MinFatigue.TryGetValue(worker, out var min) || fatigue < min)
            {
                MinFatigue[worker] = fatigue;
            }

            if (!MaxFatigue.TryGetValue(worker, out var max) || fatigue > max)
            {
                MaxFatigue[worker] = fatigue;
            }
        }

        public void NoteNeed(double t, float hour, string worker, float ratio) =>
            Needs.Add(new NeedSample(t, hour, worker, ratio));

        public void NoteXp(double t, string worker, string skill, float amount) =>
            Xp.Add(new XpSample(t, worker, skill, amount));

        public void NotePosture(double t, ThreatPosture posture)
        {
            FinalPosture = posture;
            if (Posture.Count == 0 || Posture[Posture.Count - 1].Posture != posture)
            {
                Posture.Add(new PostureSample(t, posture));
            }
        }

        public void NoteProfile(string worker, MemberJobProfile profile)
        {
            var priorities = new int[JobColumns.Count];
            for (var i = 0; i < JobColumns.Count; i++)
            {
                priorities[i] = profile.Priorities[i];
            }

            ProfilePriorities[worker] = priorities;
            ProfilePlayerSet[worker] = profile.PlayerSetMask;
        }

        public float ProgressAt(string job, double t)
        {
            var value = 0f;
            for (var i = 0; i < Progress.Count; i++)
            {
                var sample = Progress[i];
                if (sample.T > t)
                {
                    break;
                }

                if (sample.Job == job)
                {
                    value = sample.Progress;
                }
            }

            return value;
        }

        public float FatigueAt(string worker, double t)
        {
            var value = -1f;
            for (var i = 0; i < Fatigue.Count; i++)
            {
                var sample = Fatigue[i];
                if (sample.T > t)
                {
                    break;
                }

                if (sample.Worker == worker)
                {
                    value = sample.Fatigue;
                }
            }

            return value;
        }

        public ThreatPosture PostureAt(double t)
        {
            var value = ThreatPosture.Calm;
            for (var i = 0; i < Posture.Count; i++)
            {
                if (Posture[i].T > t)
                {
                    break;
                }

                value = Posture[i].Posture;
            }

            return value;
        }

        public float MinProgressBetween(string job, double from, double to)
        {
            var min = float.MaxValue;
            for (var i = 0; i < Progress.Count; i++)
            {
                var sample = Progress[i];
                if (sample.T < from || sample.T > to || sample.Job != job)
                {
                    continue;
                }

                if (sample.Progress < min)
                {
                    min = sample.Progress;
                }
            }

            return min == float.MaxValue ? ProgressAt(job, from) : min;
        }

        public float MaxProgressBetween(string job, double from, double to)
        {
            var max = float.MinValue;
            for (var i = 0; i < Progress.Count; i++)
            {
                var sample = Progress[i];
                if (sample.T < from || sample.T > to || sample.Job != job)
                {
                    continue;
                }

                if (sample.Progress > max)
                {
                    max = sample.Progress;
                }
            }

            return max == float.MinValue ? ProgressAt(job, to) : max;
        }

        public float TotalProgress()
        {
            var total = 0f;
            foreach (var pair in FinalProgress)
            {
                total += pair.Value;
            }

            return total;
        }

        private static long Pack(JobVec2 point) =>
            ((long)MathF.Round(point.X * 10f) << 32) ^ (uint)MathF.Round(point.Z * 10f);
    }
}
