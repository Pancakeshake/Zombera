// C2d: Squad Jobs adapter for crafting bills. Wraps the pure CraftJobHandler, passes dtWork
// through unchanged (the board already applied Crafting skill + fatigue), and keeps one repeat-craft
// falloff per worker. The book posts HandlerAwardsXp=true, so the board books no labour XP; each
// completion reports the crafting-formula XP exactly once through JobBoard.ReportXp.
using System;
using System.Collections.Generic;
using Zombera.Core;
using Zombera.Jobs;

namespace Zombera.Crafting
{
    /// <summary>
    /// One instance per job type ("craft" and "cook"), as the board keys handlers by TypeId.
    /// Bills resolve through <see cref="JobView.OwnerKind"/> + <see cref="JobView.OwnerId"/>.
    /// </summary>
    public sealed class CraftBoardHandler : IJobWorkHandler
    {
        public const string CraftingSkillKey = "crafting";
        public const int CompletionBufferSize = 8;

        /// <summary>
        ///     Raised with the station id after a tick advanced a station-bound bill's progress. C4's light
        ///     adapter uses it to keep a lit station lit; the argument is the bill's own string (no allocation).
        /// </summary>
        public event Action<string> StationWorked;

        private sealed class WorkerState
        {
            public readonly CraftJobHandler Handler;
            public readonly CraftCompletion[] Completions = new CraftCompletion[CompletionBufferSize];

            public WorkerState(CraftJobHandler handler)
            {
                Handler = handler;
            }
        }

        private readonly string _typeId;
        private readonly CraftBillBook _book;
        private readonly StationRegistry _stations;
        private readonly Func<IJobWorker, ICraftStores> _storesFor;
        private readonly Func<IJobWorker, IToolProvider> _toolsFor;
        private readonly IRandomSource _random;
        private readonly Func<IJobWorker, string, int> _crafterLevel;
        private readonly CraftJobHandler _gateHandler;
        private readonly Dictionary<long, WorkerState> _workers = new Dictionary<long, WorkerState>();

        /// <summary>
        ///     Constant-seam constructor kept for the existing callers/tests: both providers ignore the worker.
        /// </summary>
        public CraftBoardHandler(
            string typeId,
            CraftBillBook book,
            ICraftStores stores,
            IToolProvider tools,
            IRandomSource random,
            Func<IJobWorker, int> crafterLevel = null)
            : this(typeId, book, _ => stores, _ => tools, random, crafterLevel)
        {
            if (stores == null)
            {
                throw new ArgumentNullException(nameof(stores));
            }
        }

        /// <summary>
        ///     Per-worker seam (C3): a worker's bag/tools differ from the next one, so both are resolved
        ///     on every CanStart/Tick instead of being captured once.
        /// </summary>
        public CraftBoardHandler(
            string typeId,
            CraftBillBook book,
            Func<IJobWorker, ICraftStores> storesFor,
            Func<IJobWorker, IToolProvider> toolsFor,
            IRandomSource random,
            Func<IJobWorker, int> crafterLevel = null)
            : this(typeId, book, storesFor, toolsFor, random, AdaptLevelHook(crafterLevel))
        {
        }

        /// <summary>
        ///     Recipe-aware seam: the board reads the recipe's own skill key for the gate, the quality roll
        ///     and the XP report. No second skill ever enters the formula.
        /// </summary>
        public CraftBoardHandler(
            string typeId,
            CraftBillBook book,
            Func<IJobWorker, ICraftStores> storesFor,
            Func<IJobWorker, IToolProvider> toolsFor,
            IRandomSource random,
            Func<IJobWorker, string, int> crafterLevel)
        {
            if (string.IsNullOrEmpty(typeId))
            {
                throw new ArgumentException("A job type id is required.", nameof(typeId));
            }

            _typeId = typeId;
            _book = book ?? throw new ArgumentNullException(nameof(book));
            _stations = book.Stations;
            _storesFor = storesFor ?? throw new ArgumentNullException(nameof(storesFor));
            _toolsFor = toolsFor ?? throw new ArgumentNullException(nameof(toolsFor));
            _random = random ?? throw new ArgumentNullException(nameof(random));
            _crafterLevel = crafterLevel ?? DefaultCrafterLevel;
            _gateHandler = new CraftJobHandler(
                book.Catalog, book.Ledger, new RepeatCraftFalloff());
        }

        private static Func<IJobWorker, string, int> AdaptLevelHook(Func<IJobWorker, int> constant)
        {
            return constant == null ? null : (worker, _) => constant(worker);
        }

        public string TypeId
        {
            get { return _typeId; }
        }

        public CraftBillBook Book
        {
            get { return _book; }
        }

        /// <summary>Last gate reason from CanStart/Tick; diagnostics only.</summary>
        public CraftBlockReason LastBlockReason { get; private set; }

        /// <summary>How many completion XP reports have been sent to the board.</summary>
        public int XpReportCount { get; private set; }

        /// <summary>XP amount of the most recent completion report; diagnostics only.</summary>
        public float LastReportedXp { get; private set; }

        public int InterruptCount { get; private set; }

        public InterruptReason LastInterruptReason { get; private set; }

        public int CompletedJobCount { get; private set; }

        public bool CanStart(in IJobWorker worker, in JobView job)
        {
            LastBlockReason = CraftBlockReason.None;
            CraftBill bill;
            if (!TryResolve(job, out bill) || !_book.MatchesJobType(bill, _typeId))
            {
                return false;
            }

            RecipeDef recipe;
            if (!_book.Catalog.TryGet(bill.RecipeId, out recipe))
            {
                LastBlockReason = CraftBlockReason.UnknownRecipe;
                return false;
            }

            if (!CraftOutputGuard.HasAllOutputs(recipe, _book.OutputDefinitionExists))
            {
                LastBlockReason = CraftBlockReason.UnknownRecipe;
                return false;
            }

            var level = LevelFor(worker, recipe.SkillKey);
            var stores = StoresFor(worker);
            var tools = ToolsFor(worker);
            CraftBlockReason reason;
            var canStart = _gateHandler.CanStart(
                bill, level, _stations, stores, tools, out reason, ItemsFor(worker));
            LastBlockReason = reason;
            return canStart;
        }

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            LastBlockReason = CraftBlockReason.None;
            CraftBill bill;
            if (!TryResolve(job, out bill) || !_book.MatchesJobType(bill, _typeId))
            {
                LastBlockReason = CraftBlockReason.UnknownRecipe;
                return WorkResult.Blocked;
            }

            RecipeDef recipe;
            if (!_book.Catalog.TryGet(bill.RecipeId, out recipe) ||
                !CraftOutputGuard.HasAllOutputs(recipe, _book.OutputDefinitionExists))
            {
                LastBlockReason = CraftBlockReason.UnknownRecipe;
                return WorkResult.Blocked;
            }

            var level = LevelFor(worker, recipe.SkillKey);
            var stores = StoresFor(worker);
            var tools = ToolsFor(worker);
            CraftBlockReason gateReason;
            if (!CraftRules.CanCraft(recipe, level, ResolveStation(bill), tools, out gateReason))
            {
                LastBlockReason = gateReason;
                return WorkResult.Blocked;
            }

            var workerId = worker != null ? worker.WorkerId : 0L;
            var state = GetWorker(workerId);
            var progressBefore = bill.ProgressMinutes;
            var written = state.Handler.Tick(
                bill,
                ref bill.ProgressMinutes,
                dtWork,
                level,
                _stations,
                stores,
                tools,
                _random,
                state.Completions,
                ItemsFor(worker));

            if (bill.ProgressMinutes > progressBefore && !bill.IsHandCraft && !string.IsNullOrEmpty(bill.StationId))
            {
                StationWorked?.Invoke(bill.StationId);
            }

            if (written > 0)
            {
                ReportCompletions(workerId, state, written, recipe.SkillKey);
            }

            // A complete bill whose refund the stores refused still holds inputs; closing it now would strand them.
            if (IsComplete(bill, recipe, stores) && !_book.Ledger.HasHeld(bill.BillId))
            {
                LastBlockReason = CraftBlockReason.None;
                return WorkResult.Done;
            }

            if (written > 0)
            {
                return WorkResult.Continue;
            }

            CraftBlockReason reason;
            if (!state.Handler.CanStart(
                    bill, level, _stations, stores, tools, out reason, ItemsFor(worker)))
            {
                LastBlockReason = reason;
                return WorkResult.Blocked;
            }

            return WorkResult.Continue;
        }

        /// <summary>Keep progress and held inputs; a refund only happens through CancelBill.</summary>
        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
        {
            InterruptCount++;
            LastInterruptReason = reason;
        }

        public void OnCompleted(in JobView job)
        {
            CompletedJobCount++;
            CraftBill bill;
            if (job.OwnerKind == OwnerKind.Bill && _book.TryGetBillByOwnerId(job.OwnerId, out bill))
            {
                _book.CloseBill(bill);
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

            CraftBill bill;
            if (!TryResolve(job, out bill))
            {
                return false;
            }

            if (bill.IsHandCraft)
            {
                return true;
            }

            StationInfo station;
            if (_stations.TryGet(bill.StationId, out station))
            {
                point = new JobVec2(station.Position.X, station.Position.Z);
                radius = CraftBillBook.WorkRadius;
                return true;
            }

            return false;
        }

        private bool TryResolve(in JobView job, out CraftBill bill)
        {
            bill = null;
            return job.OwnerKind == OwnerKind.Bill &&
                   _book.TryGetBillByOwnerId(job.OwnerId, out bill) &&
                   bill != null &&
                   !bill.Closed;
        }

        private WorkerState GetWorker(long workerId)
        {
            WorkerState state;
            if (_workers.TryGetValue(workerId, out state))
            {
                return state;
            }

            state = new WorkerState(new CraftJobHandler(
                _book.Catalog, _book.Ledger, new RepeatCraftFalloff()));
            _workers[workerId] = state;
            return state;
        }

        private void ReportCompletions(long workerId, WorkerState state, int written, string skillKey)
        {
            var board = _book.Board;
            for (var i = 0; i < written; i++)
            {
                var xp = state.Completions[i].XpAwarded;
                LastReportedXp = xp;
                XpReportCount++;
                board.ReportXp(workerId, skillKey, xp);
            }
        }

        private StationContext ResolveStation(CraftBill bill)
        {
            if (bill.IsHandCraft)
            {
                return StationContext.Hand;
            }

            StationInfo station;
            if (_stations.TryGet(bill.StationId, out station))
            {
                return StationContext.At(station.TypeId, station.Tier);
            }

            return StationContext.Missing;
        }

        private float LevelFor(IJobWorker worker, string skillKey)
        {
            if (worker == null)
            {
                return 0f;
            }

            var level = _crafterLevel(worker, skillKey);
            return level < 0 ? 0f : level;
        }

        private bool IsComplete(CraftBill bill, RecipeDef recipe, ICraftStores stores)
        {
            if (bill.Mode == CraftBillMode.Count)
            {
                return bill.Done >= bill.Count;
            }

            if (bill.Mode == CraftBillMode.UntilStock)
            {
                if (recipe.Outputs == null || recipe.Outputs.Count == 0)
                {
                    return false;
                }

                return stores != null && stores.Count(recipe.Outputs[0].DefId) >= bill.Count;
            }

            return false;
        }

        private ICraftStores StoresFor(IJobWorker worker)
        {
            return _storesFor(worker);
        }

        /// <summary>The same adapter carries the instance seam; a bare fake without it blocks repair.</summary>
        private IItemInstances ItemsFor(IJobWorker worker)
        {
            return _storesFor(worker) as IItemInstances;
        }

        private IToolProvider ToolsFor(IJobWorker worker)
        {
            return _toolsFor(worker);
        }

        private static int DefaultCrafterLevel(IJobWorker worker, string skillKey)
        {
            return worker != null ? worker.LevelOf(skillKey) : 0;
        }
    }
}
