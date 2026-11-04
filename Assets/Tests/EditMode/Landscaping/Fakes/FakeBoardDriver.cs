// Board-shaped driver used by the L2 tests: claim -> TryGetWorkPoint -> Tick,
// with dtWork = game-minutes * (1 + eased) exactly as the agreed JobBoard does.
using System;
using System.Collections.Generic;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping.Fakes
{
    public sealed class FakeBoardDriver
    {
        private readonly LandscapeWorkHandler _handler;
        private readonly float[] _eased;

        public FakeBoardDriver(LandscapeWorkHandler handler, TerrainEditQueue queue, long[] workers,
                               float[] eased)
        {
            _handler = handler;
            Queue = queue;
            Workers = workers;
            _eased = eased ?? Array.Empty<float>();
        }

        public long[] Workers { get; set; }

        public TerrainEditQueue Queue { get; set; }

        public float GameMinutesPerStep { get; set; } = 600f;

        public float Rain { get; set; }

        public float NowGameHour { get; set; }

        public float RealSecondsPerStep { get; set; } = 0.1f;

        public double RealNow { get; set; }

        public List<int> CommittedUnits { get; } = new();

        public List<int> CommittedLayers { get; } = new();

        public LandscapeWorkStep LastStep { get; private set; }

        public int Steps { get; private set; }

        public bool RunToCompletion(out string reason)
        {
            return Run(int.MaxValue, out reason);
        }

        public bool RunUntilDone(int doneTarget, out string reason)
        {
            return Run(doneTarget, out reason);
        }

        public void InterruptAll()
        {
            for (int i = 0; i < Workers.Length; i++)
            {
                _handler.OnInterrupted(Workers[i]);
            }
        }

        public void PumpQueue()
        {
            if (Queue == null)
            {
                return;
            }

            int guard = 0;
            while (Queue.PendingCount > 0 && guard++ < 256)
            {
                RealNow += 0.01;
                Queue.Pump(RealNow);
            }
        }

        private bool Run(int stopDone, out string reason)
        {
            int idle = 0;
            for (int step = 0; step < 200000; step++)
            {
                Steps = step;
                if (_handler.DoneCount >= stopDone)
                {
                    reason = "done";
                    return true;
                }

                bool progressed = false;
                for (int i = 0; i < Workers.Length; i++)
                {
                    long workerId = Workers[i];
                    if (!_handler.CanStart(workerId))
                    {
                        continue;
                    }

                    if (!_handler.TryGetWorkPoint(workerId, out _, out _, out _))
                    {
                        continue;
                    }

                    float eased = i < _eased.Length ? _eased[i] : 0f;
                    float dtWork = GameMinutesPerStep * (1f + eased);
                    int commitsBefore = _handler.UnitCommitCount;
                    LastStep = _handler.Tick(workerId, dtWork, RealSecondsPerStep, Rain, NowGameHour);
                    NowGameHour += dtWork / 60f;
                    if (_handler.UnitCommitCount > commitsBefore)
                    {
                        CommittedUnits.Add(_handler.LastCommittedUnit);
                        CommittedLayers.Add(_handler.LastCommittedLayer);
                    }

                    PumpQueue();
                    if (LastStep == LandscapeWorkStep.Completed)
                    {
                        reason = "completed";
                        return true;
                    }

                    if (LastStep == LandscapeWorkStep.BlockedNeedsDirt ||
                        LastStep == LandscapeWorkStep.BlockedNeedsBreakTool)
                    {
                        reason = LastStep == LandscapeWorkStep.BlockedNeedsDirt ? "needs-dirt" : "needs-break";
                        return false;
                    }

                    progressed = true;
                }

                if (!progressed)
                {
                    idle++;
                    if (idle > 4)
                    {
                        reason = "idle";
                        return false;
                    }
                }
                else
                {
                    idle = 0;
                }
            }

            reason = "step-limit";
            return false;
        }
    }

    public sealed class LandscapeTestHarness
    {
        private static long _nextJobId = 1;

        public LandscapeTestHarness(FakeTerrainWorld world, int seed = 1)
        {
            World = world;
            Registry = new LandscapeTileRegistry(world, seed);
            Queue = new TerrainEditQueue(world);
            Context = new LandscapeHandlerContext
            {
                Surfaces = world,
                Queue = Queue,
                Registry = Registry,
                Material = Material,
                Noise = Noise,
                Witness = Witness,
                ForeignLand = Foreign,
                Nav = Nav,
                XpSink = Xp,
                XpLedger = Ledger,
                Tools = Tools,
                Skill = Skill,
                Protection = Protection.ToArray(),
            };
        }

        public FakeTerrainWorld World { get; }

        public LandscapeTileRegistry Registry { get; }

        public TerrainEditQueue Queue { get; }

        public LandscapeHandlerContext Context { get; }

        public RecordingMaterialPort Material { get; } = new();

        public RecordingNoisePort Noise { get; } = new();

        public RecordingWitnessPort Witness { get; } = new();

        public FakeForeignLandQuery Foreign { get; } = new();

        public RecordingNavPort Nav { get; } = new();

        public RecordingXpSink Xp { get; } = new();

        public LandscapeXpLedger Ledger { get; } = new();

        public FakeToolQuery Tools { get; } = new();

        public FakeSkillQuery Skill { get; } = new();

        public List<IProtectionSource> Protection { get; } = new();

        public LandscapeWorkHandler Handler { get; private set; }

        public FakeBoardDriver Board { get; private set; }

        public LandscapeJob Job { get; private set; }

        public LandscapeJob StartJob(LandscapeOrder order, float eased = 0f, long[] workers = null,
                                     float[] workerEased = null)
        {
            LandscapeLimits limits = LandscapeLimits.FromEased(eased);
            Job = LandscapeJob.Create(_nextJobId++, order, limits, World);
            Context.Protection = Protection.ToArray();
            Handler = new LandscapeWorkHandler(Job, Context);
            Board = new FakeBoardDriver(Handler, Queue, workers ?? new long[] { 1, 2, 3, 4 },
                                        workerEased);
            return Job;
        }

        public void RestartBoard()
        {
            Board = new FakeBoardDriver(Handler, Queue, new long[] { 1, 2, 3, 4 }, null);
        }

        public LandscapeJob RestoreJob(LandscapeJobState state, long[] workers = null,
                                       float[] workerEased = null)
        {
            Context.Protection = Protection.ToArray();
            Handler = new LandscapeWorkHandler(Context);
            Handler.Restore(state);
            Job = Handler.Job;
            Board = new FakeBoardDriver(Handler, Queue, workers ?? new long[] { 1, 2, 3, 4 },
                                        workerEased);
            return Job;
        }

        public void ApplyTile(int tileX, int tileZ, string fingerprint)
        {
            if (World.TryGet(tileX, tileZ, out ITerrainTileSurface surface))
            {
                Registry.OnTileApplied(tileX, tileZ, fingerprint, surface);
            }
        }

        public void PumpUntilEmpty()
        {
            int guard = 0;
            while (Queue.PendingCount > 0 && guard++ < 256)
            {
                Queue.Pump(guard * 0.01);
            }
        }
    }
}
