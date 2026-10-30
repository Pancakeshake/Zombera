// ConstructionRunner.cs — §3: a T1 wall built by 1, 2, 3 and 4 workers, progress bars over time.
using System;
using System.Collections.Generic;
using Zombera.Building;

namespace Zombera.BuildingLab.Sim
{
    internal static class ConstructionRunner
    {
        private const float TickSeconds = 1f / 240f;

        public static void Run(LabScenario scenario, LabRunResult result, MetricBag metrics)
        {
            ConstructionDef def = scenario.Construction;
            BuildPieceDef piece = BuildCatalog.Get(def.PieceId);
            float work = piece.BuildMinutesAt(def.Tier);
            float eased = EasedStub.Eased(def.Level, def.MaxLevel);
            float gameMinutesPerRealSecond = 1f / def.RealSecondsPerGameMinute;
            float dtWork = TickSeconds * gameMinutesPerRealSecond * (1f + eased) * def.Fatigue;

            int frameCount = (int)MathF.Floor(def.LimitSeconds / def.FrameEverySeconds) + 1;
            var perWorkerProgress = new List<float[]>();
            var completedAt = new List<float>();

            foreach (int workers in def.Workers)
            {
                var consumed = new ConsumeCounter();
                var site = new ConstructionSite(new StructureId(1000 + workers), piece, def.Tier, consumed.Consume);
                if (!site.TryBeginSite()) throw new InvalidOperationException("site did not begin");
                float[] progress = new float[frameCount];
                float completion = def.LimitSeconds + 1f;
                float t = 0f;
                int nextFrame = 0;
                while (t <= def.LimitSeconds + 1e-6f)
                {
                    while (nextFrame < frameCount && t + 1e-6f >= nextFrame * def.FrameEverySeconds)
                    {
                        progress[nextFrame] = site.Progress;
                        nextFrame++;
                    }
                    if (site.State == StructureState.Complete) break;
                    WorkTickResult tick = site.AddWork(dtWork * workers);
                    t += TickSeconds;
                    if (tick == WorkTickResult.Completed)
                    {
                        completion = t;
                        break;
                    }
                }
                for (int i = nextFrame; i < frameCount; i++) progress[i] = site.Progress;
                perWorkerProgress.Add(progress);
                completedAt.Add(completion);

                metrics.Add("workers." + workers + ".completedSeconds", completion);
                metrics.Add("workers." + workers + ".expectedSeconds", 25.0 / workers);
                metrics.Add("workers." + workers + ".consumedCalls", consumed.Calls);
                metrics.Add("workers." + workers + ".progress", site.Progress);
                metrics.Add("workers." + workers + ".state", site.State.ToString());
            }

            bool monotone = true;
            for (int i = 1; i < completedAt.Count; i++)
            {
                if (!(completedAt[i - 1] > completedAt[i])) monotone = false;
            }
            metrics.Add("workers.monotoneSpeedup", monotone);
            metrics.Add("construction.workGameMinutes", work);
            metrics.Add("construction.tier", def.Tier);
            metrics.Add("construction.level", def.Level);
            metrics.Add("construction.eased", eased);
            metrics.Add("construction.easedCurve", EasedStub.Description);
            metrics.Add("construction.fatigue", def.Fatigue);
            metrics.Add("construction.realSecondsPerGameMinute", def.RealSecondsPerGameMinute);
            metrics.Add("construction.tickSeconds", TickSeconds);
            metrics.Add("construction.frameCount", frameCount);

            for (int frame = 0; frame < frameCount; frame++)
            {
                var payload = new ConstructionFrame { Seconds = frame * def.FrameEverySeconds };
                for (int w = 0; w < def.Workers.Count; w++)
                {
                    payload.Labels.Add(def.Workers[w] + (def.Workers[w] == 1 ? " builder" : " builders"));
                    payload.Progress.Add(perWorkerProgress[w][frame]);
                    payload.CompletedAt.Add(completedAt[w]);
                }
                result.Frames.Add(new LabFrame("construction", payload));
            }
        }

        private sealed class ConsumeCounter
        {
            public int Calls;

            public bool Consume(ItemCost[] cost)
            {
                Calls++;
                return true;
            }
        }
    }
}
