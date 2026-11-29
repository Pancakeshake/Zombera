// Jobs-side adapter: owner handlers for the five farm types, JobSpec posting and stores near the job.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters.Work;
using Zombera.Core.Environment;
using Zombera.Farming;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Needs;
using JobOwnerKind = Zombera.Jobs.OwnerKind;

namespace Zombera.World.Farming
{
    public sealed class FarmJobBridge : IFarmJobPosting, IFarmStores, IFarmStoreScope
    {
        private const float NearbyStoreRadiusM = 60f;
        private const float DefaultJobRadiusM = 1.5f;

        private readonly FarmWorldHost _host;
        private readonly ButcheryTable _butchery;
        private readonly CropCatalog _catalog;
        private readonly Dictionary<OpenKey, JobId> _open = new Dictionary<OpenKey, JobId>();
        private readonly Dictionary<long, OpenKey> _openByJob = new Dictionary<long, OpenKey>();
        private readonly Dictionary<long, ItemStoreSetFarmStores> _plotStores =
            new Dictionary<long, ItemStoreSetFarmStores>();
        private readonly Dictionary<long, ItemStoreSetFarmStores> _jobStores =
            new Dictionary<long, ItemStoreSetFarmStores>();
        private readonly List<ContainerCandidate> _candidates = new List<ContainerCandidate>(16);
        private readonly List<ContainerRecord> _scratch = new List<ContainerRecord>(16);
        private readonly List<IItemStore> _stores = new List<IItemStore>(16);

        private WorkManager _work;
        private JobBoard _board;
        private ItemStoreSetFarmStores _active;
        private bool _attached;
        private bool _boardHooked;
        private static bool _loggedMissingColumn;
        private static bool _loggedMissingPosition;
        private static readonly Func<string, bool> KnownItemLookup =
            id => InventoryRuntime.TryGetDef(id, out _);

        public FarmJobBridge(FarmWorldHost host, CropCatalog catalog, ButcheryTable butchery)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _catalog = catalog;
            _butchery = butchery;
        }

        /// <summary>Registers the five owner handlers once; safe to call before or after the board exists.</summary>
        public void TryAttach()
        {
            if (_attached || _host == null || _host.World == null)
            {
                return;
            }

            _work = WorkManager.Instance;
            if (_work == null)
            {
                return;
            }

            _attached = true;
            if (!_boardHooked)
            {
                WorkManager.BoardReady += OnBoardReady;
                _boardHooked = true;
            }

            var water = _host.World.Water;
            Register(FarmJobTypes.Plant, water);
            Register(FarmJobTypes.Water, water);
            Register(FarmJobTypes.Harvest, water);
            Register(FarmJobTypes.Butcher, water);
            Register(FarmJobTypes.FetchWater, water);
            if (WorkManager.HasBoard)
            {
                AttachBoard(_work.Board);
            }
        }

        public void Dispose()
        {
            if (_board != null)
            {
                _board.JobStateChanged -= OnJobStateChanged;
                _board = null;
            }

            if (_boardHooked)
            {
                WorkManager.BoardReady -= OnBoardReady;
                _boardHooked = false;
            }

            if (_attached && _work != null)
            {
                _work.UnregisterOwnerHandler(FarmJobTypes.Plant);
                _work.UnregisterOwnerHandler(FarmJobTypes.Water);
                _work.UnregisterOwnerHandler(FarmJobTypes.Harvest);
                _work.UnregisterOwnerHandler(FarmJobTypes.Butcher);
                _work.UnregisterOwnerHandler(FarmJobTypes.FetchWater);
            }

            _attached = false;
            _work = null;
            _open.Clear();
            _openByJob.Clear();
            _plotStores.Clear();
            _jobStores.Clear();
            _active = null;
        }

        public bool HasOpenJob(long plotId, string typeId)
        {
            var key = new OpenKey(plotId, typeId);
            if (!_open.TryGetValue(key, out var id))
            {
                return false;
            }

            if (IsLive(id))
            {
                return true;
            }

            Forget(key, id);
            return false;
        }

        public void Post(long plotId, string typeId, float workMinutes)
        {
            var column = JobColumns.ColumnOfType(typeId);
            if (JobColumns.IndexOf(column) < 0)
            {
                LogMissingColumnOnce();
                return;
            }

            var work = WorkManager.Instance;
            if (work == null || !WorkManager.HasBoard || work.Board == null)
            {
                return;
            }

            if (!FarmStructureBridge.TryGetPosition(plotId, out var position))
            {
                LogMissingPositionOnce();
                return;
            }

            var spec = new JobSpec
            {
                TypeId = typeId,
                ColumnId = column,
                Position = new JobVec2(position.x, position.z),
                Radius = DefaultJobRadiusM,
                WorkAmount = workMinutes,
                SkillKey = typeId == FarmJobTypes.Butcher
                    ? FarmJobHandler.CookingSkillKey
                    : FarmJobHandler.FarmingSkillKey,
                MinLevel = 0,
                OwnerKind = (byte)JobOwnerKind.Structure,
                OwnerId = plotId,
                MaxWorkers = 1,
                Noise = NoiseClass.Quiet,
                Outdoor = true,
                Repeat = false,
                HandlerAwardsXp = false
            };

            var id = work.Board.Post(in spec);
            if (id.IsNone)
            {
                return;
            }

            var key = new OpenKey(plotId, typeId);
            _open[key] = id;
            _openByJob[id.Value] = key;
        }

        public bool TryTake(string itemId, int qty) => _active != null && _active.TryTake(itemId, qty);

        public bool CanTake(string itemId, int qty) => _active != null && _active.CanTake(itemId, qty);

        public bool TryAdd(string itemId, int qty) => _active != null && _active.TryAdd(itemId, qty);

        public int Count(string itemId) => _active != null ? _active.Count(itemId) : 0;

        public bool IsKnownItem(string itemId) => KnownItemLookup(itemId);

        public void BindPlot(long plotId)
        {
            if (!_plotStores.TryGetValue(plotId, out var stores))
            {
                if (!FarmStructureBridge.TryGetPosition(plotId, out var position))
                {
                    _active = null;
                    return;
                }

                stores = ResolveStores(new Vector3(position.x, position.y, position.z));
                if (stores == null)
                {
                    _active = null;
                    return;
                }

                _plotStores[plotId] = stores;
            }

            _active = stores;
        }

        public void ForgetPlot(long plotId)
        {
            _plotStores.Remove(plotId);
        }

        private void Register(string typeId, WaterNetwork water)
        {
            var handler = new FarmJobHandler(
                typeId,
                _host.World.Field,
                _host.World.Orders,
                this,
                _catalog,
                _butchery,
                water,
                FarmStructureBridge.CurrentHours,
                LogFarmWarning);
            _work.RegisterOwnerHandler(typeId, new ScopedHandler(this, handler));
        }

        private void OnBoardReady(JobBoard board)
        {
            AttachBoard(board);
        }

        private void AttachBoard(JobBoard board)
        {
            if (ReferenceEquals(_board, board))
            {
                return;
            }

            if (_board != null)
            {
                _board.JobStateChanged -= OnJobStateChanged;
            }

            _board = board;
            if (_board != null)
            {
                _board.JobStateChanged += OnJobStateChanged;
            }
        }

        private void OnJobStateChanged(JobId id, JobState state)
        {
            if (state != JobState.Done && state != JobState.Cancelled)
            {
                return;
            }

            if (_openByJob.TryGetValue(id.Value, out var key))
            {
                Forget(key, id);
            }
        }

        private bool IsLive(JobId id)
        {
            if (_board == null || !_board.TryGetJob(id, out var view))
            {
                return false;
            }

            return view.State != JobState.Done && view.State != JobState.Cancelled;
        }

        private void Forget(OpenKey key, JobId id)
        {
            _open.Remove(key);
            _openByJob.Remove(id.Value);
            _jobStores.Remove(id.Value);
        }

        private void BindJob(in JobView job)
        {
            if (!_jobStores.TryGetValue(job.Id.Value, out var stores))
            {
                stores = ResolveStores(new Vector3(job.Position.X, 0f, job.Position.Z));
                if (stores == null)
                {
                    _active = null;
                    return;
                }

                _jobStores[job.Id.Value] = stores;
            }

            _active = stores;
        }

        private ItemStoreSetFarmStores ResolveStores(Vector3 position)
        {
            var registry = InventoryRuntime.Registry;
            if (registry == null)
            {
                return null;
            }

            ContainerQuery.StoresNear(
                registry,
                new WorldPoint(position.x, position.y, position.z),
                NearbyStoreRadiusM,
                null,
                _candidates,
                _scratch);

            _stores.Clear();
            for (var i = 0; i < _candidates.Count; i++)
            {
                var store = _candidates[i].Store;
                if (store != null)
                {
                    _stores.Add(store);
                }
            }

            if (_stores.Count == 0)
            {
                return null;
            }

            return new ItemStoreSetFarmStores(new ItemStoreSet(_stores), KnownItemLookup);
        }

        private static void LogFarmWarning(string message)
        {
            Debug.LogWarning(message);
        }

        private static void LogMissingColumnOnce()
        {
            if (_loggedMissingColumn)
            {
                return;
            }

            _loggedMissingColumn = true;
            Debug.LogWarning("[FarmJobBridge] The Farm column is not in JobColumns.ColumnOfType yet; farm jobs are not posted.");
        }

        private static void LogMissingPositionOnce()
        {
            if (_loggedMissingPosition)
            {
                return;
            }

            _loggedMissingPosition = true;
            Debug.LogWarning("[FarmJobBridge] A farm plot has no remembered pose; jobs for it are not posted.");
        }

        private readonly struct OpenKey : IEquatable<OpenKey>
        {
            private readonly long _plotId;
            private readonly string _typeId;

            public OpenKey(long plotId, string typeId)
            {
                _plotId = plotId;
                _typeId = typeId;
            }

            public bool Equals(OpenKey other)
            {
                return _plotId == other._plotId && string.Equals(_typeId, other._typeId, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) => obj is OpenKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (_plotId.GetHashCode() * 397) ^ (_typeId != null ? _typeId.GetHashCode() : 0);
                }
            }
        }

        private sealed class ScopedHandler : IJobWorkHandler, IJobRestoreListener
        {
            private readonly FarmJobBridge _bridge;
            private readonly FarmJobHandler _inner;

            public ScopedHandler(FarmJobBridge bridge, FarmJobHandler inner)
            {
                _bridge = bridge;
                _inner = inner;
            }

            public string TypeId => _inner.TypeId;

            public int CompletedJobCount => _inner.CompletedJobCount;

            public void OnBoardRestored()
            {
                _inner.OnBoardRestored();
            }

            public bool CanStart(in IJobWorker worker, in JobView job)
            {
                _bridge.BindJob(in job);
                return _inner.CanStart(in worker, in job);
            }

            public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
            {
                _bridge.BindJob(in job);
                return _inner.Tick(in worker, in job, dtWork);
            }

            public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
            {
                _bridge.BindJob(in job);
                _inner.OnInterrupted(in worker, in job, reason);
                if (reason == InterruptReason.Cancelled)
                {
                    _bridge._jobStores.Remove(job.Id.Value);
                }
            }

            public void OnCompleted(in JobView job)
            {
                _bridge.BindJob(in job);
                _inner.OnCompleted(in job);
                _bridge._jobStores.Remove(job.Id.Value);
                if (job.TypeId == FarmJobTypes.Plant || job.TypeId == FarmJobTypes.Harvest)
                {
                    _bridge._host.RefreshPlot(job.OwnerId);
                }
            }

            public bool TryGetWorkPoint(
                in IJobWorker worker,
                in JobView job,
                out JobVec2 point,
                out float radius)
            {
                return _inner.TryGetWorkPoint(in worker, in job, out point, out radius);
            }
        }
    }
}
