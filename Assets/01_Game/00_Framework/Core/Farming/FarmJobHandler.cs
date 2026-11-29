// Board adapter for the five farm job types: inputs at first work, progress kept on interrupt, refund on cancel.
using System;
using System.Collections.Generic;
using Zombera.Jobs;
using Zombera.Needs;

namespace Zombera.Farming
{
    public sealed partial class FarmJobHandler : IJobWorkHandler, IJobRestoreListener
    {
        public const string FarmingSkillKey = "farming";
        public const string CookingSkillKey = "cooking";

        private const string BarrelSource = "barrel";
        private const string TapSource = "tap";

        private sealed class WorkState
        {
            public bool TookInput;
            public bool EffectApplied;
            public string HeldItemId;
            public int HeldQuantity;
            public string CropId;
        }

        private readonly string _typeId;
        private readonly FarmField _field;
        private readonly FarmOrders _orders;
        private readonly IFarmStores _stores;
        private readonly CropCatalog _catalog;
        private readonly ButcheryTable _butchery;
        private readonly WaterNetwork _water;
        private readonly Func<double> _nowHours;
        private readonly Action<string> _logWarning;
        private readonly HashSet<string> _loggedUnknownOutputs = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<long, WorkState> _states = new Dictionary<long, WorkState>();

        public FarmJobHandler(
            string typeId,
            FarmField field,
            FarmOrders orders,
            IFarmStores stores,
            CropCatalog catalog,
            ButcheryTable butchery = null,
            WaterNetwork water = null,
            Func<double> nowHours = null,
            Action<string> logWarning = null)
        {
            if (!FarmJobTypes.IsKnown(typeId))
            {
                throw new ArgumentException("Unknown farm job type '" + (typeId ?? "<null>") + "'.", nameof(typeId));
            }

            _typeId = typeId;
            _field = field ?? throw new ArgumentNullException(nameof(field));
            _orders = orders ?? throw new ArgumentNullException(nameof(orders));
            _stores = stores ?? throw new ArgumentNullException(nameof(stores));
            _catalog = catalog;
            _butchery = butchery;
            _water = water;
            _nowHours = nowHours ?? DefaultNowHours;
            _logWarning = logWarning;
        }

        public string TypeId
        {
            get { return _typeId; }
        }

        public int CompletedJobCount { get; private set; }

        public bool CanStart(in IJobWorker worker, in JobView job)
        {
            if (job.TypeId != _typeId)
            {
                return false;
            }

            // Butcher and fetch-water jobs are sourced from an item or a water vessel, not a plot.
            if (_typeId == FarmJobTypes.Butcher)
            {
                return CanButcher(in job);
            }

            if (_typeId == FarmJobTypes.FetchWater)
            {
                return _water != null && TryReadWaterRequest(in job, out _);
            }

            FarmPlotView view;
            if (!_field.TryGetPlot(job.OwnerId, out view))
            {
                return false;
            }

            switch (_typeId)
            {
                case FarmJobTypes.Plant:
                    return CanPlant(in job, in view);
                case FarmJobTypes.Water:
                    return CanWater(in job, in view);
                case FarmJobTypes.Harvest:
                    return view.Stage == CropStage.Mature;
                default:
                    return false;
            }
        }

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            var state = GetState(in job);
            if (!state.TookInput && !TryTakeInput(in job, state))
            {
                return WorkResult.Blocked;
            }

            var remaining = job.WorkAmount * (1f - job.Progress01);
            if (dtWork < remaining)
            {
                return WorkResult.Continue;
            }

            return Complete(in worker, in job, state);
        }

        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
        {
            WorkState state;
            if (reason != InterruptReason.Cancelled || !_states.TryGetValue(job.Id.Value, out state))
            {
                return;
            }

            // Progress and anything already taken are kept unless the job was cancelled before any work.
            if (job.Progress01 <= 0f)
            {
                Refund(state);
            }

            _states.Remove(job.Id.Value);
        }

        public void OnCompleted(in JobView job)
        {
            if (_states.Remove(job.Id.Value))
            {
                CompletedJobCount++;
            }
        }

        public bool TryGetWorkPoint(
            in IJobWorker worker,
            in JobView job,
            out JobVec2 point,
            out float radius)
        {
            point = job.Position;
            radius = job.Radius;
            return true;
        }

        private static double DefaultNowHours()
        {
            return 0d;
        }

        private bool CanPlant(in JobView job, in FarmPlotView view)
        {
            if (!view.IsEmpty)
            {
                return false;
            }

            WorkState state;
            if (_states.TryGetValue(job.Id.Value, out state) && state.TookInput)
            {
                return true;
            }

            CropDef def;
            return TryCropFor(job.OwnerId, null, out def) &&
                   !string.IsNullOrEmpty(def.SeedItemId) &&
                   _stores.CanTake(def.SeedItemId, 1);
        }

        private bool CanWater(in JobView job, in FarmPlotView view)
        {
            if (view.IsEmpty || view.Stage == CropStage.Mature)
            {
                return false;
            }

            WorkState state;
            if (_states.TryGetValue(job.Id.Value, out state) && state.TookInput)
            {
                return true;
            }

            return !view.IsWet(_nowHours()) && _stores.CanTake(FarmItems.DirtyWater, 1);
        }

        private bool CanButcher(in JobView job)
        {
            WorkState state;
            if (_states.TryGetValue(job.Id.Value, out state) && state.TookInput)
            {
                return true;
            }

            string carcass;
            return _butchery != null &&
                   TryCarcass(in job, out carcass) &&
                   _butchery.TryGet(carcass, out _) &&
                   _stores.Count(FarmItems.Knife) > 0 &&
                   _stores.CanTake(carcass, 1);
        }

        private bool TryTakeInput(in JobView job, WorkState state)
        {
            switch (_typeId)
            {
                case FarmJobTypes.Plant:
                    return TakePlant(in job, state);
                case FarmJobTypes.Water:
                    return TakeItem(FarmItems.DirtyWater, 1, state);
                case FarmJobTypes.Butcher:
                    return TakeButcher(in job, state);
                default:
                    state.TookInput = true;
                    return true;
            }
        }

        private bool TakePlant(in JobView job, WorkState state)
        {
            CropDef def;
            if (!TryCropFor(job.OwnerId, null, out def) || string.IsNullOrEmpty(def.SeedItemId))
            {
                return false;
            }

            if (!TakeItem(def.SeedItemId, 1, state))
            {
                return false;
            }

            state.CropId = def.Id;
            return true;
        }

        private bool TakeButcher(in JobView job, WorkState state)
        {
            string carcass;
            if (_butchery == null ||
                !TryCarcass(in job, out carcass) ||
                !_butchery.TryGet(carcass, out _) ||
                _stores.Count(FarmItems.Knife) <= 0)
            {
                return false;
            }

            return TakeItem(carcass, 1, state);
        }

        private bool TakeItem(string itemId, int qty, WorkState state)
        {
            if (!_stores.TryTake(itemId, qty))
            {
                return false;
            }

            state.TookInput = true;
            state.HeldItemId = itemId;
            state.HeldQuantity = qty;
            return true;
        }

        private void Refund(WorkState state)
        {
            if (state.EffectApplied || !state.TookInput || string.IsNullOrEmpty(state.HeldItemId) ||
                state.HeldQuantity <= 0)
            {
                return;
            }

            _stores.TryAdd(state.HeldItemId, state.HeldQuantity);
        }

        private void AddBestEffort(string itemId, int quantity)
        {
            if (quantity > 0 && !string.IsNullOrEmpty(itemId))
            {
                _stores.TryAdd(itemId, quantity);
            }
        }

        private void LogUnknownOutputOnce(string itemId)
        {
            if (!_loggedUnknownOutputs.Add(itemId) || _logWarning == null)
            {
                return;
            }

            _logWarning("[FarmJobHandler] butchery output '" + itemId + "' is not a known item; skipped.");
        }

        /// <summary>A save restore replaces every job, so per-job memory from before it is stale.</summary>
        public void OnBoardRestored()
        {
            _states.Clear();
        }

        private WorkState GetState(in JobView job)
        {
            WorkState state;
            if (_states.TryGetValue(job.Id.Value, out state))
            {
                return state;
            }

            // The board adds progress only after a tick that took the input, so a job that arrives with progress
            // (restored from a save) already spent its input before the save.
            state = new WorkState { TookInput = job.Progress01 > 0f };
            _states[job.Id.Value] = state;
            return state;
        }

        private bool TryCropFor(long plotId, string preferredCropId, out CropDef def)
        {
            def = null;
            if (_catalog == null)
            {
                return false;
            }

            var cropId = preferredCropId;
            if (string.IsNullOrEmpty(cropId) && !_orders.TryGet(plotId, out cropId))
            {
                return false;
            }

            return !string.IsNullOrEmpty(cropId) && _catalog.TryGet(cropId, out def);
        }

        private static bool TryCarcass(in JobView job, out string carcass)
        {
            carcass = null;
            var items = job.RequiredItems;
            if (items == null || items.Length == 0 || string.IsNullOrEmpty(items[0]))
            {
                return false;
            }

            carcass = items[0];
            return true;
        }

        private static int LevelOf(in IJobWorker worker, string skillKey)
        {
            return worker == null ? 0 : worker.LevelOf(skillKey);
        }
    }
}
