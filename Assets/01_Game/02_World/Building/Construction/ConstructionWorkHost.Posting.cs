// ConstructionWorkHost.Posting.cs
// Scope: the B3 entry points that put a construction job on the board, and the matching cancel path.
// They all go through one deduping poster, so a repeated click can never post a second job for the
// same (StructureId, typeId) while one is pending (PLAN §6.1).
using System;
using UnityEngine;
using Zombera.Building;
using Zombera.Characters.Work;
using Zombera.Jobs;

namespace Zombera.World.Building.Construction
{
    public sealed partial class ConstructionWorkHost
    {
        // Reused when reading the board's live jobs back into the poster; posts are rare, so this is
        // the only list the reseed allocates beyond the board's own Capture payload.
        private readonly System.Collections.Generic.List<PostedConstructionJob> _postedJobs = new(16);

        /// <summary>Posts the `build` job for a freshly committed site (B3 calls this).</summary>
        public bool TryPostBuild(StructureRecord record) => TryPost(record, ConstructionJobType.Build);

        /// <summary>Posts the `upgrade` job to tier + 1 for a Complete piece.</summary>
        public bool TryPostUpgrade(StructureRecord record) => TryPost(record, ConstructionJobType.Upgrade);

        /// <summary>Posts the `deconstruct` job for a Complete piece.</summary>
        public bool TryPostDeconstruct(StructureRecord record) => TryPost(record, ConstructionJobType.Deconstruct);

        /// <summary>Posts the `repair` job for a damaged or Broken piece.</summary>
        public bool TryPostRepair(StructureRecord record) => TryPost(record, ConstructionJobType.Repair);

        /// <summary>Posts one construction job unless one is already pending for this piece and type.</summary>
        public bool TryPost(StructureRecord record, ConstructionJobType jobType)
        {
            if (record == null || _poster == null || _workManager == null || _workManager.Board == null)
            {
                return false;
            }

            // Cheap in-memory check first, then rebuild from the board because it restores jobs from
            // the save while this poster is memory only (PLAN §6.1). Without the rebuild a load would
            // post a second job and PrepareRecord would zero the saved progress and consumed flag.
            if (_poster.IsPending(record.StructureId.Value, jobType))
            {
                return false;
            }

            ReseedPosterFromBoard();
            if (_poster.IsPending(record.StructureId.Value, jobType))
            {
                return false;
            }

            if (!BuildCatalog.TryGet(record.DefId, out var def) ||
                !TryGetWorldPose(record.StructureId.Value, out var centre, out var yawDegrees))
            {
                return false;
            }

            var spec = ConstructionJobSpec.Create(jobType, record, def, centre, yawDegrees);
            if (!_poster.TryPost(record, jobType, spec, PostToBoard, out var jobId))
            {
                return false;
            }

            StoreRecord(record);
            if (_logLifecycle)
            {
                Debug.Log("[ConstructionWork] posted " + spec.TypeId + " job#" + jobId.Value +
                          " for piece#" + record.StructureId.Value, this);
            }

            return true;
        }

        /// <summary>
        /// Rebuilds the poster from the board's live jobs. <see cref="JobBoard.Capture" /> is the
        /// board's existing read route (exposed to hosts as <see cref="WorkManager.CaptureBoard" />);
        /// it returns every restored/open job with its id, type id and packed owner key, so the
        /// construction jobs can be adopted without inventing a second enumeration API.
        /// </summary>
        public void ReseedPosterFromBoard()
        {
            var board = _workManager != null ? _workManager.Board : null;
            if (board == null || _poster == null)
            {
                return;
            }

            var save = board.Capture();
            _postedJobs.Clear();
            var jobs = save != null ? save.jobs : null;
            for (var i = 0; jobs != null && i < jobs.Count; i++)
            {
                var entry = jobs[i];
                if (entry == null || entry.id <= 0L)
                {
                    continue;
                }

                if (OwnerKey.KindOf(entry.ownerKey) != OwnerKind.Structure ||
                    !ConstructionJobSpec.TryParseTypeId(entry.typeId, out var jobType))
                {
                    continue;
                }

                _postedJobs.Add(new PostedConstructionJob(
                    OwnerKey.IdOf(entry.ownerKey), jobType, new JobId(entry.id)));
            }

            _poster.Rebuild(_postedJobs);
        }

        /// <summary>
        /// Cancels a pending job and applies the §4.5 refund band. The record's progress/consumed fields
        /// are cleared so the next job on this piece starts clean.
        /// </summary>
        public ItemCost[] CancelJob(ConstructionJobType jobType, long jobId, long structureId, long workerId)
        {
            var handler = HandlerFor(jobType);
            if (handler == null)
            {
                return Array.Empty<ItemCost>();
            }

            var refund = handler.Cancel(jobId, structureId, workerId);
            if (TryGetRecord(structureId, out var record))
            {
                StoreRecord(record);
            }

            return refund;
        }

        private ConstructionJobHandlerBase HandlerFor(ConstructionJobType jobType)
        {
            switch (jobType)
            {
                case ConstructionJobType.Build:
                    return _buildHandler;
                case ConstructionJobType.Upgrade:
                    return _upgradeHandler;
                case ConstructionJobType.Deconstruct:
                    return _deconstructHandler;
                case ConstructionJobType.Repair:
                    return _repairHandler;
                default:
                    return null;
            }
        }

        private JobId PostToBoard(in JobSpec spec) => _workManager.Board.Post(in spec);
    }
}
