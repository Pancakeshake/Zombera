// ConstructionWorkHost.Solo.cs
// Scope: the B3b solo route and saved-site job recovery. The world starts with the main character
// only, and a directly controlled unit is not eligible for job work, so the player builds a committed
// site by holding Interact next to it. The same BuildJobHandler a worker's board tick calls is driven
// here; the site's board job is taken off the board for the duration of the hold so no worker can
// claim it, and the handler's own record progress/consumed fields are the resume state.
//
// A Site spawned from a save/stream with no board job is also re-posted here. The poster dedupes by
// (StructureId, Build), and the resumed post deliberately does not reset the saved progress/consumed.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.Jobs;

namespace Zombera.World.Building.Construction
{
    public sealed partial class ConstructionWorkHost
    {
        private const int MaxPendingSpawnedSites = 128;

        // Records a stream/save spawned before this host existed; flushed once when handlers register.
        private static readonly List<StructureRecord> PendingSpawnedSites = new(16);

        private long _soloStructureId;
        private bool _soloActive;

        /// <summary>True while a player hold owns a site's build job (no board job exists).</summary>
        public bool IsSoloActive => _soloActive;

        /// <summary>Structure id the current solo hold owns, or 0.</summary>
        public long SoloStructureId => _soloStructureId;

        /// <summary>
        /// Called by the tile stream host when it spawns a record under construction. Posts the missing
        /// build job, or queues the record if this host has not registered yet. Idempotent by StructureId.
        /// </summary>
        public static void NoteSpawnedSite(StructureRecord record)
        {
            if (record == null)
            {
                return;
            }

            var host = _instance;
            if (host != null && host.EnsureBuildJob(record))
            {
                return;
            }

            if (record.State != StructureState.Site && record.State != StructureState.Building)
            {
                return;
            }

            if (PendingSpawnedSites.Count >= MaxPendingSpawnedSites)
            {
                return;
            }

            for (var i = 0; i < PendingSpawnedSites.Count; i++)
            {
                if (ReferenceEquals(PendingSpawnedSites[i], record))
                {
                    return;
                }
            }

            PendingSpawnedSites.Add(record);
        }

        /// <summary>
        /// A spawned/streamed Site must have a build job. Safe to call repeatedly: the poster adopts the
        /// board's live job first, so a tile reload never creates a second one. Returns true when a job
        /// is pending (adopted or newly posted).
        /// </summary>
        public bool EnsureBuildJob(StructureRecord record)
        {
            if (record == null || _poster == null || _workManager == null || _workManager.Board == null)
            {
                return false;
            }

            if (record.State != StructureState.Site && record.State != StructureState.Building)
            {
                return false;
            }

            var structureId = record.StructureId.Value;
            if (structureId <= 0L || (_soloActive && structureId == _soloStructureId))
            {
                return false;
            }

            if (_poster.IsPending(structureId, ConstructionJobType.Build))
            {
                return true;
            }

            ReseedPosterFromBoard();
            if (_poster.IsPending(structureId, ConstructionJobType.Build))
            {
                return true;
            }

            return PostResumedBuild(record);
        }

        /// <summary>
        /// Takes the site's build job off the board for one solo hold and returns the captured view.
        /// Progress and the consumed flag live on the record, so cancelling the board job does not lose
        /// work and no worker can claim the site while the player holds it.
        /// </summary>
        public bool TryBeginSoloBuild(StructureRecord record, out JobId jobId, out JobView view)
        {
            jobId = JobId.None;
            view = default;

            if (record == null || _buildHandler == null || _poster == null ||
                _workManager == null || _workManager.Board == null || _soloActive)
            {
                return false;
            }

            if (record.State != StructureState.Site && record.State != StructureState.Building)
            {
                return false;
            }

            var board = _workManager.Board;
            var structureId = record.StructureId.Value;

            ReseedPosterFromBoard();
            if (!_poster.TryGetJobId(structureId, ConstructionJobType.Build, out var existing))
            {
                if (!PostResumedBuild(record))
                {
                    return false;
                }

                if (!_poster.TryGetJobId(structureId, ConstructionJobType.Build, out existing))
                {
                    return false;
                }
            }

            if (!board.TryGetJob(existing, out view))
            {
                _poster.Release(structureId, ConstructionJobType.Build);
                return false;
            }

            // Capture the view first, then remove the job: Cancel releases any worker's claim through
            // the handler (progress is saved), and after this point only the solo tick advances it.
            board.Cancel(existing, "solo build");
            _poster.Release(structureId, ConstructionJobType.Build);

            _soloStructureId = structureId;
            _soloActive = true;
            jobId = existing;
            return true;
        }

        /// <summary>One solo tick against the same handler the board would call.</summary>
        public WorkResult TickSoloBuild(in JobView view, IJobWorker worker, float dtWork)
        {
            if (!_soloActive || _buildHandler == null)
            {
                return WorkResult.Blocked;
            }

            return _buildHandler.Tick(worker, in view, dtWork);
        }

        /// <summary>
        /// Ends a solo hold. <paramref name="completed"/> means the handler already finished, so the job
        /// must not be re-posted (that would be a second job for a Complete piece). Otherwise progress
        /// is kept and the build job goes back on the board for a worker to resume.
        /// </summary>
        public void EndSoloBuild(in JobView view, IJobWorker worker, bool completed)
        {
            if (!_soloActive)
            {
                return;
            }

            var structureId = _soloStructureId;
            _soloStructureId = 0L;
            _soloActive = false;

            if (_buildHandler == null)
            {
                return;
            }

            if (completed)
            {
                return;
            }

            _buildHandler.OnInterrupted(worker, in view, InterruptReason.Ordered);

            // The hold cancelled this job id and the repost gets a new one; drop the handler's memory
            // entry. The record already carries the progress and consumed flag.
            _buildHandler.ForgetActive(view.Id);

            if (TryGetRecord(structureId, out var record))
            {
                EnsureBuildJob(record);
            }
        }

        private bool PostResumedBuild(StructureRecord record)
        {
            if (record == null || _poster == null || _workManager == null || _workManager.Board == null)
            {
                return false;
            }

            var structureId = record.StructureId.Value;
            if (!BuildCatalog.TryGet(record.DefId, out var def) ||
                !TryGetWorldPose(structureId, out var centre, out var yawDegrees))
            {
                return false;
            }

            var spec = ConstructionJobSpec.Create(ConstructionJobType.Build, record, def, centre, yawDegrees);
            if (!_poster.TryPostResumed(
                    record, ConstructionJobType.Build, spec, PostToBoard, out _))
            {
                return false;
            }

            StoreRecord(record);
            return true;
        }

        /// <summary>Flushes records spawned before this host registered. Called once per registration.</summary>
        private void FlushPendingSpawnedSites()
        {
            if (PendingSpawnedSites.Count == 0)
            {
                return;
            }

            for (var i = PendingSpawnedSites.Count - 1; i >= 0; i--)
            {
                var record = PendingSpawnedSites[i];
                if (record == null || EnsureBuildJob(record))
                {
                    PendingSpawnedSites.RemoveAt(i);
                }
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPendingSpawnedSites()
        {
            PendingSpawnedSites.Clear();
        }
    }
}
