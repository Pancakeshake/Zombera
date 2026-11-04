// L4 live post seam. Maps the Unity-free order request onto the real JobSpec, posts exactly one job on
// the WorkManager board, then registers that job's handler through LandscapingRuntime.RegisterJobHandler.
// If the handler cannot be registered the job is cancelled, so a posted landscape job never waits handlerless.
using Zombera.Characters.Work;
using Zombera.Jobs;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed class LandscapeJobPoster : ILandscapeJobPostPort
    {
        private readonly LandscapingRuntime _runtime;

        public LandscapeJobPoster(LandscapingRuntime runtime)
        {
            _runtime = runtime;
        }

        /// <summary>Diagnostic only: how many orders this session successfully posted.</summary>
        public int PostCount { get; private set; }

        public bool TryPost(in LandscapeJobPostRequest request, LandscapeWorkHandler handler,
                            out long boardJobId)
        {
            boardJobId = 0L;
            WorkManager manager = WorkManager.Instance;
            JobBoard board = manager != null ? manager.Board : null;
            if (board == null || handler == null || _runtime == null)
            {
                return false;
            }

            var spec = new JobSpec
            {
                TypeId = request.TypeId,
                ColumnId = request.ColumnId,
                Position = new JobVec2(request.PositionX, request.PositionZ),
                RectSize = new JobVec2(request.RectWidth, request.RectHeight),
                Radius = request.Radius,
                WorkAmount = request.WorkAmountGameMinutes,
                SkillKey = request.SkillKey,
                OwnerKind = request.OwnerKind,
                OwnerId = request.OwnerId,
                MaxWorkers = request.MaxWorkers,
                Outdoor = true,
                Noise = NoiseClass.Normal,
            };

            JobId id = board.Post(in spec);
            if (id.IsNone)
            {
                return false;
            }

            if (!_runtime.RegisterJobHandler(id.Value, handler))
            {
                board.Cancel(id, "landscape handler not registered");
                return false;
            }

            boardJobId = id.Value;
            PostCount++;
            return true;
        }
    }
}
