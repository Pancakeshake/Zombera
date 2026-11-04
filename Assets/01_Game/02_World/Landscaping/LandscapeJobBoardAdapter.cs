// The live Squad Jobs seam: translates Zombera.Jobs.IJobWorkHandler onto the Unity-free
// LandscapeWorkHandler. One adapter owns a handler per posted board job id; the poster (L4) calls
// Register with the id JobBoard.Post returned. No UnityEngine types, so the real adapter and the
// real pure JobBoard can be driven by the offline tests.
using System;
using System.Collections.Generic;
using Zombera.Jobs;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed class LandscapeJobBoardAdapter : IJobWorkHandler
    {
        /// <summary>The type id the plan and JobColumns.Landscape agree on.</summary>
        public const string JobTypeId = JobColumns.Landscape;

        private readonly LandscapeHandlerContext _context;
        private readonly Dictionary<long, LandscapeWorkHandler> _handlers = new();
        private readonly Func<float> _rain01;
        private readonly Func<float> _nowGameHour;
        private readonly Func<float> _realDtSeconds;

        public LandscapeJobBoardAdapter(
            LandscapeHandlerContext context,
            Func<float> rain01 = null,
            Func<float> nowGameHour = null,
            Func<float> realDtSeconds = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _rain01 = rain01 ?? (() => 0f);
            _nowGameHour = nowGameHour ?? (() => 0f);
            _realDtSeconds = realDtSeconds ?? (() => 0f);
        }

        public int RegisteredCount => _handlers.Count;

        /// <summary>Binds a handler to the board's JobId. Registering the same id replaces it.</summary>
        public void Register(long boardJobId, LandscapeWorkHandler handler)
        {
            if (boardJobId == 0L || handler == null)
            {
                return;
            }

            _handlers[boardJobId] = handler;
        }

        public bool Unregister(long boardJobId) => _handlers.Remove(boardJobId);

        public LandscapeWorkHandler Get(long boardJobId) =>
            _handlers.TryGetValue(boardJobId, out LandscapeWorkHandler handler) ? handler : null;

        public bool CanStart(in IJobWorker worker, in JobView job)
        {
            LandscapeWorkHandler handler = Get(job.Id.Value);
            return handler != null && handler.CanStart(worker.WorkerId);
        }

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            LandscapeWorkHandler handler = Get(job.Id.Value);
            if (handler == null)
            {
                // No handler yet: refuse rather than reporting Done, which would complete a job
                // whose terrain was never written.
                return WorkResult.Blocked;
            }

            LandscapeWorkStep step = handler.Tick(
                worker.WorkerId, dtWork, _realDtSeconds(), _rain01(), _nowGameHour());
            return ToWorkResult(step);
        }

        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
        {
            _ = reason;
            Get(job.Id.Value)?.OnInterrupted(worker.WorkerId);
        }

        public void OnCompleted(in JobView job)
        {
            LandscapeWorkHandler handler = Get(job.Id.Value);
            if (handler == null)
            {
                return;
            }

            handler.OnCompleted();
            _handlers.Remove(job.Id.Value);
        }

        public bool TryGetWorkPoint(in IJobWorker worker, in JobView job, out JobVec2 point, out float radius)
        {
            LandscapeWorkHandler handler = Get(job.Id.Value);
            if (handler == null ||
                !handler.TryGetWorkPoint(worker.WorkerId, out float x, out float z, out radius))
            {
                point = job.Position;
                radius = job.Radius;
                return false;
            }

            point = new JobVec2(x, z);
            return true;
        }

        /// <summary>Save hook: the handler's done flags keyed by the posting board job id.</summary>
        public LandscapeJobState Capture(long boardJobId) => Get(boardJobId)?.Capture();

        public void Restore(long boardJobId, LandscapeJobState state)
        {
            if (boardJobId == 0L || state == null)
            {
                return;
            }

            var handler = new LandscapeWorkHandler(_context);
            handler.Restore(state);
            _handlers[boardJobId] = handler;
        }

        public static WorkResult ToWorkResult(LandscapeWorkStep step)
        {
            switch (step)
            {
                case LandscapeWorkStep.Continue:
                    return WorkResult.Continue;
                case LandscapeWorkStep.Retarget:
                    return WorkResult.Retarget;
                case LandscapeWorkStep.Completed:
                    return WorkResult.Done;
                default:
                    // NeedsDirt / NeedsBreakTool: no progress this tick. The board's 2-game-hour
                    // no-progress rule parks the job as Blocked; a later Unblock resumes it.
                    return WorkResult.Blocked;
            }
        }
    }
}
