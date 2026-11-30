// GodotHordeStressBenchmark.cs — Scientific G10 .NET 10 SIMD crowd benchmark at 1,000, 2,500,
// and 5,000 live zombies (60 ticks each, including periodic Dijkstra flow-field rebuilds),
// tracking p50/p95/max step ms, per-thread GC allocation bytes, and GDExtension Go/No-Go verdict.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Godot;
using ZomberaOrchHub.WorldSim;
using Vector2 = Godot.Vector2;

namespace Zombera.GodotSpike.Crowd
{
    public sealed class HordeTierBenchDto
    {
        public int AgentCount { get; init; }
        public int Ticks { get; init; }
        public int FlowRebuilds { get; init; }
        public double MeanMs { get; init; }
        public double P50Ms { get; init; }
        public double P95Ms { get; init; }
        public double MaxMs { get; init; }
        public long GcAllocBytes { get; init; }
        public float Checksum { get; init; }
    }

    public sealed class HordeStressBenchReport
    {
        public bool Ok { get; init; } = true;
        public string DotNetRuntime { get; init; } = "";
        public string OsArchitecture { get; init; } = "";
        public int LogicalCores { get; init; }
        public bool SimdAccelerated { get; init; }
        public int SimdWidth { get; init; }
        public bool ParallelEnabled { get; init; }
        public int ObstacleCells { get; init; }
        public double ThresholdP95Ms { get; init; } = 3.5;
        public double N1000P95Ms { get; init; }
        public double N2500P95Ms { get; init; }
        public double N5000P95Ms { get; init; }
        public long TotalGcBytes { get; init; }
        public string Verdict { get; init; } = "NET10_SIMD_SUFFICIENT";
        public List<HordeTierBenchDto> Tiers { get; init; } = new();

        public string FormatSmokeLine()
        {
            var inv = CultureInfo.InvariantCulture;
            return $"[HordeSIMD] N1000={N1000P95Ms.ToString("F2", inv)}ms " +
                   $"N2500={N2500P95Ms.ToString("F2", inv)}ms " +
                   $"N5000={N5000P95Ms.ToString("F2", inv)}ms " +
                   $"GcBytes={TotalGcBytes} Verdict={Verdict}";
        }
    }

    public static class GodotHordeStressBenchmark
    {
        private const double GdExtTriggerP95Ms = 3.5;
        private const float FixedDt = 0.05f;
        private const int FlowRebuildEveryTicks = 15;
        private static readonly int[] TierCounts = { 1000, 2500, 5000 };

        public static HordeStressBenchReport Run(
            LoadedWorldSimScene scene,
            Vector2 cityCenter,
            int ticksPerTier = 60,
            bool allowParallel = false)
        {
            var ticks = Math.Clamp(ticksPerTier, 10, 240);
            var solver = new GodotSimdHordeFlowField(5120);
            solver.ConfigureArena(cityCenter.X, cityCenter.Y, scene);
            var samples = new double[ticks];
            var tiers = new List<HordeTierBenchDto>(TierCounts.Length);
            long totalGc = 0;

            for (var t = 0; t < TierCounts.Length; t++)
            {
                var tier = RunTier(solver, TierCounts[t], ticks, cityCenter, allowParallel, samples);
                tiers.Add(tier);
                totalGc += tier.GcAllocBytes;
            }

            var n1000 = tiers[0].P95Ms;
            var n2500 = tiers[1].P95Ms;
            var n5000 = tiers[2].P95Ms;
            var verdict = n5000 <= GdExtTriggerP95Ms ? "NET10_SIMD_SUFFICIENT" : "GDEXT_RECOMMENDED";

            return new HordeStressBenchReport
            {
                Ok = true,
                DotNetRuntime = RuntimeInformation.FrameworkDescription,
                OsArchitecture = $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})",
                LogicalCores = System.Environment.ProcessorCount,
                SimdAccelerated = Vector.IsHardwareAccelerated,
                SimdWidth = Vector<float>.Count,
                ParallelEnabled = allowParallel,
                ObstacleCells = solver.ObstacleCellCount,
                ThresholdP95Ms = GdExtTriggerP95Ms,
                N1000P95Ms = n1000,
                N2500P95Ms = n2500,
                N5000P95Ms = n5000,
                TotalGcBytes = totalGc,
                Verdict = verdict,
                Tiers = tiers
            };
        }

        private static HordeTierBenchDto RunTier(
            GodotSimdHordeFlowField solver,
            int agentCount,
            int ticks,
            Vector2 center,
            bool allowParallel,
            double[] samples)
        {
            solver.SeedAgents(agentCount, seed: 1337 + agentCount);
            solver.RebuildFlowField(center.X, center.Y);

            // Warmup JIT & caches outside timed region
            for (var w = 0; w < 6; w++)
                solver.Step(FixedDt, allowParallel);

            var rebuilds = 0;
            var gcBefore = GC.GetAllocatedBytesForCurrentThread();
            var tickToMs = 1000.0 / Stopwatch.Frequency;

            for (var i = 0; i < ticks; i++)
            {
                var t0 = Stopwatch.GetTimestamp();
                if (i > 0 && (i % FlowRebuildEveryTicks) == 0)
                {
                    var angle = i * 0.25f;
                    solver.RebuildFlowField(center.X + MathF.Cos(angle) * 18f, center.Y + MathF.Sin(angle) * 18f);
                    rebuilds++;
                }
                solver.Step(FixedDt, allowParallel);
                samples[i] = (Stopwatch.GetTimestamp() - t0) * tickToMs;
            }

            var gcAlloc = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
            Array.Sort(samples, 0, ticks);
            var sum = 0.0;
            for (var i = 0; i < ticks; i++) sum += samples[i];

            var p50Idx = Math.Clamp((int)Math.Floor((ticks - 1) * 0.50), 0, ticks - 1);
            var p95Idx = Math.Clamp((int)Math.Ceiling(ticks * 0.95) - 1, 0, ticks - 1);

            return new HordeTierBenchDto
            {
                AgentCount = agentCount,
                Ticks = ticks,
                FlowRebuilds = rebuilds,
                MeanMs = Math.Round(sum / ticks, 3),
                P50Ms = Math.Round(samples[p50Idx], 3),
                P95Ms = Math.Round(samples[p95Idx], 3),
                MaxMs = Math.Round(samples[ticks - 1], 3),
                GcAllocBytes = gcAlloc,
                Checksum = MathF.Round(solver.ComputePositionChecksum(), 3)
            };
        }
    }
}
