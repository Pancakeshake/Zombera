// LabBench.cs — 12 workers x 500 jobs, 2000 scheduler ticks + matching AdvanceWork calls, mean/p99/alloc.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Zombera.Jobs;
using Zombera.JobsLab.World;

namespace Zombera.JobsLab.Bench
{
    internal static class LabBench
    {
        private const int WorkerCount = 12;
        private const int JobCount = 500;
        private const int Ticks = 2000;
        private const int WarmupTicks = 300;
        private const int ProbeCount = 512;
        private const int RefillEvery = 20;
        private const float GameMinutesPerTick = 0.6f;

        public static void Run(string outDir)
        {
            Directory.CreateDirectory(outDir);
            var board = new JobBoard { TravelCost = new LabStraightTravel() };
            var telemetry = new NullTelemetry();
            var typeIds = new List<string>();
            var workers = new List<IJobWorker>();
            var roster = new List<IJobWorker>();

            for (var i = 0; i < WorkerCount; i++)
            {
                var worker = new LabWorker(i + 1, "W" + (i + 1), "w" + (i + 1),
                    new JobVec2(500f + ((i % 4) * 7f), 500f + ((i / 4) * 7f)))
                {
                    AtWorkPoint = true
                };
                var profile = board.Profiles.GetOrCreate(worker.WorkerId, worker.SaveKey);
                for (var column = 0; column < JobColumns.Count; column++)
                {
                    profile.SetByPlayer(column, 3);
                }

                workers.Add(worker);
                roster.Add(worker);
            }

            for (var i = 0; i < JobColumns.Count; i++)
            {
                typeIds.Add("bench" + i);
                board.RegisterHandler(typeIds[i], new SimpleJobHandler(telemetry));
            }

            var random = new Random(20261028);
            var done = new DoneRing(4096);
            board.JobStateChanged += (id, state) =>
            {
                if (state == JobState.Done)
                {
                    done.Push(id.Value);
                }
            };

            PostMany(board, 0, JobCount, random, typeIds);
            var context = new JobPolicyContext { Hour = 12f, Posture = ThreatPosture.Calm };

            for (var i = 0; i < WarmupTicks; i++)
            {
                if (i % RefillEvery == 0)
                {
                    // Same batch shape as the measured loop, so every pooled list/stack has grown already.
                    Refill(board, done, random, typeIds);
                    ResetFatigue(board, workers);
                }

                board.RunScheduler(roster, in context, 2);
                board.AdvanceWork(GameMinutesPerTick, roster);
            }

            var schedulerMicros = new double[Ticks];
            var advanceMicros = new double[Ticks];
            long allocated = 0;
            long allocMax = 0;
            var allocTicks = 0;
            var tick = Stopwatch.Frequency / 1_000_000.0;
            for (var i = 0; i < Ticks; i++)
            {
                if (i % RefillEvery == 0)
                {
                    Refill(board, done, random, typeIds);
                    ResetFatigue(board, workers);
                }

                var before = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                board.RunScheduler(roster, in context, 2);
                var middle = Stopwatch.GetTimestamp();
                board.AdvanceWork(GameMinutesPerTick, roster);
                var end = Stopwatch.GetTimestamp();
                var delta = GC.GetAllocatedBytesForCurrentThread() - before;
                allocated += delta;
                if (delta > 0)
                {
                    allocTicks++;
                    if (delta > allocMax)
                    {
                        allocMax = delta;
                    }
                }

                schedulerMicros[i] = (middle - start) / tick;
                advanceMicros[i] = (end - middle) / tick;
            }

            var claimMicros = MeasureTryClaim(board, context, out var probes);

            var schedulerMean = Mean(schedulerMicros);
            var schedulerP99 = Percentile(schedulerMicros, 0.99);
            var advanceMean = Mean(advanceMicros);
            var advanceP99 = Percentile(advanceMicros, 0.99);
            var claimMean = Mean(claimMicros);
            var claimP99 = Percentile(claimMicros, 0.99);
            var allocPerTick = (double)allocated / Ticks;
            var perFrameMs = ((schedulerMean / 30.0) + advanceMean) / 1000.0;
            var budgetOk = perFrameMs <= 0.3;

            var text = new StringBuilder();
            text.AppendLine("jobs-lab bench — " + WorkerCount + " workers x " + JobCount + " jobs, " + Ticks +
                            " ticks after " + WarmupTicks + " warm-up ticks");
            text.AppendLine("world: positions spread over 1000 x 1000 m, 10 mixed columns, WorkAmount 6 game-minutes," +
                            " MaxWorkers 4");
            text.AppendLine("cadence: RunScheduler(roster, budget 2) every 0.5 s; AdvanceWork(" +
                            F(GameMinutesPerTick) + " game-minutes) every tick");
            text.AppendLine("workers: IsAtWorkPoint true so every tick is a working tick; fatigue reset every " +
                            RefillEvery + " ticks; completed jobs re-posted between batches");
            text.AppendLine();
            text.AppendLine("per-call microseconds (n=" + Ticks + ")");
            text.AppendLine("  RunScheduler   mean=" + F3(schedulerMean) + "  p99=" + F3(schedulerP99));
            text.AppendLine("  AdvanceWork    mean=" + F3(advanceMean) + "  p99=" + F3(advanceP99));
            text.AppendLine("  TryClaimNext   mean=" + F3(claimMean) + "  p99=" + F3(claimP99) + "  (n=" +
                            probes + " fresh probe workers)");
            text.AppendLine();
            text.AppendLine("allocated bytes per tick (RunScheduler + AdvanceWork)   mean=" +
                            F1(allocPerTick) + "  total=" + allocated + " over " + Ticks + " ticks" +
                            "  ticksWithAlloc=" + allocTicks + "  maxTick=" + allocMax);
            text.AppendLine("per-frame equivalent at 60 fps = scheduler/30 + AdvanceWork = " + F4(perFrameMs) +
                            " ms/frame");
            text.AppendLine("PLAN 12 budget <= 0.3 ms/frame: " + (budgetOk ? "PASS" : "FAIL"));
            var path = Path.Combine(outDir, "bench.txt");
            File.WriteAllText(path, text.ToString());

            Console.WriteLine("BENCH workers=" + WorkerCount + " jobs=" + JobCount + " ticks=" + Ticks +
                              " schedMeanUs=" + F3(schedulerMean) + " schedP99Us=" + F3(schedulerP99) +
                              " advanceMeanUs=" + F3(advanceMean) + " advanceP99Us=" + F3(advanceP99) +
                              " claimMeanUs=" + F3(claimMean) + " claimP99Us=" + F3(claimP99) +
                              " allocPerTick=" + F1(allocPerTick) + " allocTotal=" + allocated +
                              " perFrameMs=" + F4(perFrameMs) +
                              " budget=" + (budgetOk ? "PASS" : "FAIL"));
            Console.WriteLine("BENCH_OUT=" + Path.GetFullPath(path));
        }

        private static double[] MeasureTryClaim(JobBoard board, in JobPolicyContext context, out int probes)
        {
            var probeWorkers = new List<IJobWorker>();
            for (var i = 0; i < ProbeCount; i++)
            {
                var worker = new LabWorker(10_000 + i, "P" + i, "p" + i, new JobVec2(500f, 500f))
                {
                    AtWorkPoint = true
                };
                var profile = board.Profiles.GetOrCreate(worker.WorkerId, worker.SaveKey);
                for (var column = 0; column < JobColumns.Count; column++)
                {
                    profile.SetByPlayer(column, 3);
                }

                probeWorkers.Add(worker);
            }

            // Warm the dictionaries, then drop the claims so the measured calls are the claim path again.
            for (var i = 0; i < probeWorkers.Count; i++)
            {
                board.TryClaimNext(probeWorkers[i], in context, out _);
            }

            for (var i = 0; i < probeWorkers.Count; i++)
            {
                board.Release(probeWorkers[i].WorkerId, InterruptReason.Preempted);
            }

            var samples = new double[probeWorkers.Count];
            var tick = Stopwatch.Frequency / 1_000_000.0;
            for (var i = 0; i < probeWorkers.Count; i++)
            {
                var start = Stopwatch.GetTimestamp();
                board.TryClaimNext(probeWorkers[i], in context, out _);
                var end = Stopwatch.GetTimestamp();
                samples[i] = (end - start) / tick;
            }

            probes = probeWorkers.Count;
            return samples;
        }

        private static void PostMany(JobBoard board, int start, int count, Random random, List<string> typeIds)
        {
            for (var i = 0; i < count; i++)
            {
                var column = (start + i) % JobColumns.Count;
                var typeId = typeIds[column];
                board.Post(new JobSpec
                {
                    TypeId = typeId,
                    ColumnId = JobColumns.IdAt(column),
                    Position = new JobVec2((float)(random.NextDouble() * 1000.0), (float)(random.NextDouble() * 1000.0)),
                    Radius = 1.5f,
                    WorkAmount = 6f,
                    MaxWorkers = 4,
                    Noise = NoiseClass.Normal,
                    OwnerKind = (byte)OwnerKind.None
                });
            }
        }

        private static void Refill(JobBoard board, DoneRing done, Random random, List<string> typeIds)
        {
            while (done.Count > 0)
            {
                done.Pop();
                if (board.ActiveJobCount >= JobCount)
                {
                    continue;
                }

                var column = (int)(done.Total % JobColumns.Count);
                board.Post(new JobSpec
                {
                    TypeId = typeIds[column],
                    ColumnId = JobColumns.IdAt(column),
                    Position = new JobVec2((float)(random.NextDouble() * 1000.0), (float)(random.NextDouble() * 1000.0)),
                    Radius = 1.5f,
                    WorkAmount = 6f,
                    MaxWorkers = 4,
                    Noise = NoiseClass.Normal,
                    OwnerKind = (byte)OwnerKind.None
                });
            }
        }

        private static void ResetFatigue(JobBoard board, List<IJobWorker> workers)
        {
            for (var i = 0; i < workers.Count; i++)
            {
                if (board.Profiles.TryGet(workers[i].WorkerId, out var profile))
                {
                    profile.Fatigue01 = 0f;
                    profile.FatigueStopped = false;
                }
            }
        }

        private static double Mean(double[] values)
        {
            var sum = 0.0;
            for (var i = 0; i < values.Length; i++)
            {
                sum += values[i];
            }

            return sum / values.Length;
        }

        private static double Percentile(double[] values, double percentile)
        {
            var copy = (double[])values.Clone();
            Array.Sort(copy);
            var index = (int)Math.Floor((copy.Length - 1) * percentile);
            return copy[index];
        }

        private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        private static string F1(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);

        private static string F3(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);

        private static string F4(double value) => value.ToString("0.0000", CultureInfo.InvariantCulture);

        private sealed class NullTelemetry : ILabTelemetry
        {
            public void Interrupt(JobId job, long workerId, InterruptReason reason)
            {
            }

            public void Count(string key)
            {
            }
        }

        private sealed class DoneRing
        {
            private readonly long[] _items;
            private int _head;
            private int _tail;

            public DoneRing(int capacity)
            {
                _items = new long[capacity];
            }

            public int Count => _tail - _head;

            public long Total => _tail;

            public void Push(long id) => _items[_tail++ & (_items.Length - 1)] = id;

            public long Pop() => _items[_head++ & (_items.Length - 1)];
        }
    }

    internal sealed class LabStraightTravel : IJobTravelCost
    {
        public TravelEstimate Estimate(long workerId, JobVec2 from, JobVec2 to)
        {
            var meters = from.Distance(to);
            return new TravelEstimate(meters, meters / LabTravelCost.WalkSpeed, true);
        }
    }
}
