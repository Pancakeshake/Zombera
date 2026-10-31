// C2d: owning book for crafting bills. Turns a bill into a Squad Jobs JobSpec, keeps the bill<->job
// mapping and an OwnerId index, and re-posts every live bill after a load so the board can rebind the
// saved JobId. Jobs are marked HandlerAwardsXp, so the board never books labour XP for a craft.
// Inputs/refunds stay in the crafting BillLedger.
using System;
using System.Collections.Generic;
using System.Numerics;
using Zombera.Jobs;

namespace Zombera.Crafting
{
    /// <summary>Plain serializable state: bills + held-input ledger. Job ids are not saved.</summary>
    [Serializable]
    public sealed class CraftBillBookState
    {
        public List<CraftBill> Bills = new List<CraftBill>();
        public List<HeldBillState> Ledger = new List<HeldBillState>();
    }

    /// <summary>
    /// Owns the durable bills and their board jobs. One instance per save/session; call
    /// <see cref="Rebind"/> once on a board that has already been restored.
    /// </summary>
    public sealed class CraftBillBook
    {
        public const string CraftTypeId = "craft";
        public const string CookTypeId = "cook";

        // Crafting reach around the station/work point; the board copies this into the claim.
        public const float WorkRadius = 2f;

        private readonly RecipeCatalog _catalog;
        private readonly BillLedger _ledger;
        private readonly StationRegistry _stations;
        private readonly Dictionary<string, CraftBill> _bills =
            new Dictionary<string, CraftBill>(StringComparer.Ordinal);
        private readonly Dictionary<string, JobId> _jobByBill =
            new Dictionary<string, JobId>(StringComparer.Ordinal);
        private readonly Dictionary<long, CraftBill> _billByOwnerId = new Dictionary<long, CraftBill>();
        private readonly List<CraftBill> _orderBuffer = new List<CraftBill>(8);

        private readonly Func<string, bool> _outputDefinitionExists;
        private JobBoard _board;
        private long _nextOwnerId = 1L;
        private bool _rebound;

        public CraftBillBook(
            RecipeCatalog catalog,
            BillLedger ledger,
            StationRegistry stations,
            JobBoard board,
            Func<string, bool> outputDefinitionExists = null)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
            _stations = stations ?? throw new ArgumentNullException(nameof(stations));
            _board = board ?? throw new ArgumentNullException(nameof(board));
            _outputDefinitionExists = outputDefinitionExists;
        }

        /// <summary>Null means unchecked; the gameplay host supplies the inventory lookup.</summary>
        public Func<string, bool> OutputDefinitionExists => _outputDefinitionExists;

        public RecipeCatalog Catalog
        {
            get { return _catalog; }
        }

        public BillLedger Ledger
        {
            get { return _ledger; }
        }

        public StationRegistry Stations
        {
            get { return _stations; }
        }

        public JobBoard Board
        {
            get { return _board; }
        }

        public int BillCount
        {
            get { return _bills.Count; }
        }

        /// <summary>Next stable owner id; saved with the world so a reload cannot re-use an owner key.</summary>
        public long NextOwnerId
        {
            get { return _nextOwnerId; }
            set { _nextOwnerId = value < 1L ? 1L : value; }
        }

        /// <summary>
        /// Assigns a stable numeric owner id (JobSpec.OwnerId is long, not the string BillId),
        /// posts the job, and returns the durable bill. Null when the recipe is unknown.
        /// </summary>
        public CraftBill AddBill(string recipeId, string stationId, CraftBillMode mode, int count)
        {
            return AddBill(recipeId, stationId, mode, count, Vector3.Zero);
        }

        /// <summary>Hand crafts have no station, so the caller supplies the posted work position.</summary>
        public CraftBill AddBill(
            string recipeId,
            string stationId,
            CraftBillMode mode,
            int count,
            Vector3 handPosition)
        {
            RecipeDef recipe;
            if (string.IsNullOrEmpty(recipeId) || !_catalog.TryGet(recipeId, out recipe))
            {
                return null;
            }

            if (!CraftOutputGuard.HasAllOutputs(recipe, _outputDefinitionExists))
            {
                return null;
            }

            var position = handPosition;
            StationInfo station;
            if (!string.IsNullOrEmpty(stationId) && _stations.TryGet(stationId, out station))
            {
                position = station.Position;
            }

            var bill = new CraftBill
            {
                BillId = "bill:" + _nextOwnerId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                OwnerId = _nextOwnerId++,
                RecipeId = recipeId,
                StationId = stationId ?? "",
                Mode = mode,
                Count = mode == CraftBillMode.Count && count < 1 ? 1 : count,
                PositionX = position.X,
                PositionZ = position.Z
            };
            bill.JobType = ResolveJobType(bill);

            var jobId = _board.Post(BuildSpec(bill, recipe));
            _bills[bill.BillId] = bill;
            _billByOwnerId[bill.OwnerId] = bill;
            _jobByBill[bill.BillId] = jobId;
            return bill;
        }

        public bool TryGetBill(string billId, out CraftBill bill)
        {
            if (string.IsNullOrEmpty(billId))
            {
                bill = null;
                return false;
            }

            return _bills.TryGetValue(billId, out bill);
        }

        /// <summary>Handlers resolve through <c>JobView.OwnerId</c>; OwnerId is the stable bill identity.</summary>
        public bool TryGetBillByOwnerId(long ownerId, out CraftBill bill)
        {
            if (ownerId <= 0L)
            {
                bill = null;
                return false;
            }

            return _billByOwnerId.TryGetValue(ownerId, out bill);
        }

        public bool TryGetJobId(string billId, out JobId jobId)
        {
            jobId = JobId.None;
            return !string.IsNullOrEmpty(billId) && _jobByBill.TryGetValue(billId, out jobId);
        }

        public string JobTypeOf(CraftBill bill)
        {
            if (bill == null)
            {
                return null;
            }

            return string.IsNullOrEmpty(bill.JobType) ? ResolveJobType(bill) : bill.JobType;
        }

        private string ResolveJobType(CraftBill bill)
        {
            RecipeDef recipe;
            if (bill == null || !_catalog.TryGet(bill.RecipeId, out recipe))
            {
                return null;
            }

            StationInfo station;
            if (!bill.IsHandCraft &&
                _stations.TryGet(bill.StationId, out station) &&
                StationTypes.IsCookStation(station.TypeId))
            {
                return CookTypeId;
            }

            return recipe.JobType;
        }

        public bool MatchesJobType(CraftBill bill, string typeId)
        {
            return string.Equals(JobTypeOf(bill), typeId, StringComparison.Ordinal);
        }

        /// <summary>Current-unit progress 0..1, used by the cancel refund rule.</summary>
        public float Progress01(CraftBill bill)
        {
            RecipeDef recipe;
            if (bill == null || !_catalog.TryGet(bill.RecipeId, out recipe))
            {
                return 0f;
            }

            var work = recipe.EffectiveWorkMinutes;
            var value = bill.ProgressMinutes / work;
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }

        /// <summary>
        /// Cancels the bill's job and refunds the held inputs (100% below 10% progress, else 50%
        /// floored per line). The board's OnInterrupted callback intentionally does not refund.
        /// </summary>
        public bool CancelBill(
            string billId,
            string reason,
            ICraftStores stores,
            out List<TakenItem> refund)
        {
            refund = new List<TakenItem>();
            CraftBill bill;
            if (!TryGetBill(billId, out bill) || bill.Closed)
            {
                return false;
            }

            var progress = Progress01(bill);
            JobId jobId;
            if (_board != null && _jobByBill.TryGetValue(billId, out jobId))
            {
                _board.Cancel(jobId, reason);
            }

            var held = _ledger.Refund(billId, progress);
            for (var i = 0; i < held.Count; i++)
            {
                refund.Add(held[i]);
                if (stores != null)
                {
                    stores.TryAdd(held[i].DefId, held[i].Qty, held[i].QualityTier);
                }
            }

            bill.Closed = true;
            DropJob(billId);
            return true;
        }

        /// <summary>
        /// One-time post-load step: re-posts each open bill with the same owner key and typeId so the
        /// board's owner rebind returns the saved JobId, then rebuilds the job lookup.
        /// </summary>
        public void Rebind(JobBoard board)
        {
            if (board == null)
            {
                throw new ArgumentNullException(nameof(board));
            }

            if (ReferenceEquals(_board, board) && _rebound)
            {
                return;
            }

            _board = board;
            _jobByBill.Clear();
            _orderBuffer.Clear();

            foreach (var pair in _bills)
            {
                if (!pair.Value.Closed && !IsComplete(pair.Value))
                {
                    _orderBuffer.Add(pair.Value);
                }
            }

            _orderBuffer.Sort(CompareBills);
            for (var i = 0; i < _orderBuffer.Count; i++)
            {
                var bill = _orderBuffer[i];
                RecipeDef recipe;
                if (!_catalog.TryGet(bill.RecipeId, out recipe))
                {
                    continue;
                }

                // Stay open instead of posting a job that can never produce its output.
                if (!CraftOutputGuard.HasAllOutputs(recipe, _outputDefinitionExists))
                {
                    continue;
                }

                var jobId = board.Post(BuildSpec(bill, recipe));
                _jobByBill[bill.BillId] = jobId;
            }

            _orderBuffer.Clear();
            _rebound = true;
        }

        /// <summary>The board completed the job: close the bill and drop the job lookup.</summary>
        public void CloseBill(CraftBill bill)
        {
            if (bill == null || bill.Closed)
            {
                return;
            }

            bill.Closed = true;
            DropJob(bill.BillId);
        }

        public CraftBillBookState Capture()
        {
            var state = new CraftBillBookState();
            _orderBuffer.Clear();
            foreach (var pair in _bills)
            {
                _orderBuffer.Add(pair.Value);
            }

            _orderBuffer.Sort(CompareBills);
            for (var i = 0; i < _orderBuffer.Count; i++)
            {
                state.Bills.Add(Copy(_orderBuffer[i]));
            }

            state.Ledger = _ledger.ToState();
            _orderBuffer.Clear();
            return state;
        }

        /// <summary>Loads bills + ledger without posting anything; call <see cref="Rebind"/> next.</summary>
        public void LoadState(CraftBillBookState state)
        {
            _bills.Clear();
            _billByOwnerId.Clear();
            _jobByBill.Clear();
            _nextOwnerId = 1L;
            _rebound = false;

            if (state != null && state.Bills != null)
            {
                for (var i = 0; i < state.Bills.Count; i++)
                {
                    var saved = state.Bills[i];
                    if (saved == null || string.IsNullOrEmpty(saved.BillId))
                    {
                        continue;
                    }

                    var bill = Copy(saved);
                    _bills[bill.BillId] = bill;
                    _billByOwnerId[bill.OwnerId] = bill;
                    if (bill.OwnerId >= _nextOwnerId)
                    {
                        _nextOwnerId = bill.OwnerId + 1L;
                    }
                }
            }

            _ledger.LoadState(state != null ? state.Ledger : null);
        }

        private JobSpec BuildSpec(CraftBill bill, RecipeDef recipe)
        {
            var x = bill.PositionX;
            var z = bill.PositionZ;
            StationInfo station;
            if (!bill.IsHandCraft && _stations.TryGet(bill.StationId, out station))
            {
                x = station.Position.X;
                z = station.Position.Z;
            }

            var typeId = JobTypeOf(bill);
            return new JobSpec
            {
                TypeId = typeId,
                ColumnId = string.Equals(typeId, CookTypeId, StringComparison.Ordinal)
                    ? JobColumns.Cook
                    : JobColumns.Craft,
                Position = new JobVec2(x, z),
                Radius = WorkRadius,
                WorkAmount = recipe.WorkMinutes,
                SkillKey = recipe.SkillKey,
                MinLevel = recipe.MinLevel,
                RequiredItems = EncodeInputs(recipe),
                StationId = bill.StationId,
                OwnerKind = (byte)OwnerKind.Bill,
                OwnerId = bill.OwnerId,
                MaxWorkers = 1,
                Noise = NoiseFor(recipe.NoiseRadius),
                Outdoor = false,
                Repeat = bill.Mode != CraftBillMode.Count,
                HandlerAwardsXp = true,
                PriorityBias = 0
            };
        }

        private static string[] EncodeInputs(RecipeDef recipe)
        {
            var lines = recipe.Inputs;
            if (lines == null || lines.Count == 0)
            {
                return Array.Empty<string>();
            }

            var encoded = new string[lines.Count];
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var key = line.UsesTag ? "#" + line.Tag : line.DefId;
                encoded[i] = key + ":" +
                             line.Qty.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return encoded;
        }

        // JobSpec.Noise is a NoiseClass, not the recipe's metre radius; band the authored radius here.
        public static NoiseClass NoiseFor(float radius)
        {
            if (radius <= 0f)
            {
                return NoiseClass.Silent;
            }

            if (radius < 8f)
            {
                return NoiseClass.Quiet;
            }

            return radius < 18f ? NoiseClass.Normal : NoiseClass.Loud;
        }

        private bool IsComplete(CraftBill bill)
        {
            if (bill.Mode == CraftBillMode.Count)
            {
                return bill.Done >= bill.Count;
            }

            return bill.Closed;
        }

        private void DropJob(string billId) => _jobByBill.Remove(billId);

        private static int CompareBills(CraftBill left, CraftBill right)
        {
            return left.OwnerId.CompareTo(right.OwnerId);
        }

        private static CraftBill Copy(CraftBill source)
        {
            return new CraftBill
            {
                BillId = source.BillId,
                OwnerId = source.OwnerId,
                RecipeId = source.RecipeId,
                StationId = source.StationId,
                JobType = source.JobType,
                Mode = source.Mode,
                Count = source.Count,
                Done = source.Done,
                ProgressMinutes = source.ProgressMinutes,
                PositionX = source.PositionX,
                PositionZ = source.PositionZ,
                Closed = source.Closed
            };
        }
    }
}
