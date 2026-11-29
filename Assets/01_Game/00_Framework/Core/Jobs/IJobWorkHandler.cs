// Handler seam implemented by each job owner (build, landscape, craft, guard, ...); no Unity types.
namespace Zombera.Jobs
{
    public interface IJobWorkHandler
    {
        bool CanStart(in IJobWorker worker, in JobView job);

        WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork);

        void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason);

        void OnCompleted(in JobView job);

        bool TryGetWorkPoint(in IJobWorker worker, in JobView job, out JobVec2 point, out float radius);
    }

    /// <summary>
    /// Optional for a handler that keeps per-job state keyed by job id: the board calls it when a save
    /// restore replaces every job, because restored ids can name different work than the state remembers.
    /// </summary>
    public interface IJobRestoreListener
    {
        void OnBoardRestored();
    }
}
