// Pure bill execution behind the job-board seam (PLAN.md §13). Never rescales dtWork.
// First tick takes inputs atomically and holds them; one Tick can complete several crafts.
using System;
using System.Collections.Generic;
using Zombera.Core;

namespace Zombera.Crafting
{
    public struct CraftCompletion
    {
        public string BillId;
        public string RecipeId;
        public int QualityTier;
        public float XpAwarded;
    }

    public sealed partial class CraftJobHandler
    {
        private readonly RecipeCatalog _catalog;
        private readonly BillLedger _ledger;
        private readonly RepeatCraftFalloff _falloff;
        private readonly List<TakenItem> _takenBuffer = new List<TakenItem>(8);
        private readonly List<TakenItem> _refundBuffer = new List<TakenItem>(8);
        private readonly List<IngredientLine> _consumableInputs = new List<IngredientLine>(4);

        public CraftJobHandler(RecipeCatalog catalog, BillLedger ledger, RepeatCraftFalloff falloff)
        {
            _catalog = catalog;
            _ledger = ledger;
            _falloff = falloff;
        }

        public BillLedger Ledger
        {
            get { return _ledger; }
        }

        public bool CanStart(
            CraftBill bill,
            float crafterLevel,
            StationRegistry stations,
            ICraftStores stores,
            out CraftBlockReason reason)
        {
            return CanStart(bill, crafterLevel, stations, stores, null, out reason);
        }

        public bool CanStart(
            CraftBill bill,
            float crafterLevel,
            StationRegistry stations,
            ICraftStores stores,
            IToolProvider tools,
            out CraftBlockReason reason,
            IItemInstances items = null)
        {
            reason = CraftBlockReason.None;
            if (bill == null || _catalog == null)
            {
                reason = CraftBlockReason.UnknownRecipe;
                return false;
            }

            RecipeDef recipe;
            if (!_catalog.TryGet(bill.RecipeId, out recipe))
            {
                reason = CraftBlockReason.UnknownRecipe;
                return false;
            }

            if (IsBillComplete(bill, recipe, stores))
            {
                reason = CraftBlockReason.BillComplete;
                return false;
            }

            var station = ResolveStation(bill, stations);
            if (!CraftRules.CanCraft(recipe, crafterLevel, station, tools, out reason))
            {
                return false;
            }

            var target = default(ItemInstanceState);
            if (recipe.IsRepair && !TryGetRepairTarget(bill, recipe, items, out target))
            {
                reason = CraftBlockReason.TargetMissing;
                return false;
            }

            if (recipe.IsRepair && IsAtCeiling(target))
            {
                reason = CraftBlockReason.TargetUndamaged;
                return false;
            }

            if (_ledger.HasHeld(bill.BillId))
            {
                return true;
            }

            if (stores == null || !stores.CanTakeAll(InputsFor(recipe)))
            {
                reason = CraftBlockReason.MissingInputs;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Advances the bill by <paramref name="dtWork"/> game-minutes exactly as supplied. Returns the
        /// number of completions written to <paramref name="completions"/> (never allocates per tick).
        /// </summary>
        public int Tick(
            CraftBill bill,
            ref float progressMinutes,
            float dtWork,
            float crafterLevel,
            StationRegistry stations,
            ICraftStores stores,
            IToolProvider tools,
            IRandomSource random,
            CraftCompletion[] completions,
            IItemInstances items = null)
        {
            if (bill == null || stores == null || completions == null || completions.Length == 0)
            {
                return 0;
            }

            RecipeDef recipe;
            if (_catalog == null || !_catalog.TryGet(bill.RecipeId, out recipe))
            {
                return 0;
            }

            if (IsBillComplete(bill, recipe, stores))
            {
                // An UntilStock bill can fill from elsewhere mid-craft: hand the unused inputs back before it closes.
                _ledger.TryRefundInto(bill.BillId, 0f, stores, _refundBuffer);
                return 0;
            }

            ItemInstanceState target;
            if (recipe.IsRepair && (!TryGetRepairTarget(bill, recipe, items, out target) || IsAtCeiling(target)))
            {
                return 0;
            }

            if (!EnsureInputsHeld(bill, recipe, stores))
            {
                return 0;
            }

            var work = recipe.EffectiveWorkMinutes;
            if (progressMinutes < 0f)
            {
                progressMinutes = 0f;
            }

            if (progressMinutes > work)
            {
                progressMinutes = work;
            }

            if (dtWork <= 0f)
            {
                return 0;
            }

            var remaining = work - progressMinutes;
            if (remaining <= 0f)
            {
                remaining = 0.0001f;
            }

            var written = 0;
            while (dtWork >= remaining && written < completions.Length)
            {
                CraftCompletion completion;
                if (!TryCompleteOne(
                        bill, recipe, crafterLevel, stations, stores, tools, random, items, out completion))
                {
                    break;
                }

                dtWork -= remaining;
                progressMinutes = 0f;
                completions[written] = completion;
                written++;
                bill.Done++;

                if (IsBillComplete(bill, recipe, stores) || dtWork <= 0f)
                {
                    break;
                }

                if (recipe.IsRepair && (!TryGetRepairTarget(bill, recipe, items, out target) || IsAtCeiling(target)))
                {
                    break;
                }

                if (!EnsureInputsHeld(bill, recipe, stores))
                {
                    break;
                }

                remaining = work;
            }

            if (written < completions.Length && dtWork > 0f &&
                !IsBillComplete(bill, recipe, stores) && _ledger.HasHeld(bill.BillId))
            {
                progressMinutes += dtWork;
                if (progressMinutes > work)
                {
                    progressMinutes = work;
                }
            }

            return written;
        }

        /// <summary>Convenience overload for recipes with no tool requirement.</summary>
        public int Tick(
            CraftBill bill,
            ref float progressMinutes,
            float dtWork,
            float crafterLevel,
            StationRegistry stations,
            ICraftStores stores,
            IRandomSource random,
            CraftCompletion[] completions)
        {
            return Tick(bill, ref progressMinutes, dtWork, crafterLevel, stations, stores, null, random, completions);
        }

        /// <summary>Cancels the bill: refunds held inputs and returns what was put back into the stores.</summary>
        public List<TakenItem> Cancel(CraftBill bill, float progress01)
        {
            return Cancel(bill, progress01, null);
        }

        /// <summary>Cancels the bill: refunds held inputs and returns what was put back into the stores.</summary>
        public List<TakenItem> Cancel(CraftBill bill, float progress01, ICraftStores stores)
        {
            if (bill == null || _ledger == null)
            {
                return new List<TakenItem>();
            }

            if (stores == null)
            {
                return _ledger.Refund(bill.BillId, progress01);
            }

            var refunded = new List<TakenItem>();
            _ledger.TryRefundInto(bill.BillId, progress01, stores, refunded);
            return refunded;
        }

        private bool EnsureInputsHeld(CraftBill bill, RecipeDef recipe, ICraftStores stores)
        {
            if (_ledger.HasHeld(bill.BillId))
            {
                return true;
            }

            _takenBuffer.Clear();
            if (!stores.TryTakeAll(InputsFor(recipe), _takenBuffer))
            {
                return false;
            }

            _ledger.Hold(bill.BillId, _takenBuffer);
            return true;
        }

        /// <summary>Repair rows drop the target tag line; every other recipe consumes all its inputs.</summary>
        private IReadOnlyList<IngredientLine> InputsFor(RecipeDef recipe)
        {
            if (recipe == null || !recipe.IsRepair)
            {
                return recipe != null ? recipe.Inputs : null;
            }

            RepairRules.CollectConsumableInputs(recipe, _consumableInputs);
            return _consumableInputs;
        }

        private bool TryCompleteOne(
            CraftBill bill,
            RecipeDef recipe,
            float crafterLevel,
            StationRegistry stations,
            ICraftStores stores,
            IToolProvider tools,
            IRandomSource random,
            IItemInstances items,
            out CraftCompletion completion)
        {
            completion = default;
            if (recipe.IsRepair)
            {
                return TryCompleteRepair(bill, recipe, crafterLevel, items, out completion);
            }

            var station = ResolveStation(bill, stations);
            var stationTier = station.Present &&
                              !string.Equals(station.TypeId, StationTypes.None, StringComparison.Ordinal)
                ? station.Tier
                : 1;
            var toolTier = HighestToolTier(recipe.Tools, tools);
            var quality = OutputQuality(bill.BillId, recipe, crafterLevel, stationTier, toolTier, random);
            if (!TryDeliverOutputs(recipe, quality, stores))
            {
                return false;
            }

            var xp = CraftRules.XpForCraft(recipe, crafterLevel, _falloff.NextMultiplier(recipe.Id));
            _ledger.Release(bill.BillId);

            completion = new CraftCompletion
            {
                BillId = bill.BillId,
                RecipeId = recipe.Id,
                QualityTier = quality,
                XpAwarded = xp
            };
            return true;
        }

        /// <summary>
        ///     Repair consumes the held inputs like a craft, repairs the chosen instance in place and
        ///     never adds or removes that instance. A target that vanished between the gate and the
        ///     completion leaves the inputs held (so a cancel can refund them) and produces no completion.
        /// </summary>
        private bool TryCompleteRepair(
            CraftBill bill,
            RecipeDef recipe,
            float crafterLevel,
            IItemInstances items,
            out CraftCompletion completion)
        {
            completion = default;
            ItemInstanceState target;
            if (!TryGetRepairTarget(bill, recipe, items, out target))
            {
                return false;
            }

            var repaired = RepairRules.Apply(target.Condition, target.MaxCondition, crafterLevel);
            if (!items.TrySetCondition(bill.TargetInstanceId, repaired.Condition, repaired.MaxCondition))
            {
                return false;
            }

            var xp = RepairRules.RepairXp(recipe, crafterLevel, _falloff.NextMultiplier(recipe.Id));
            _ledger.Release(bill.BillId);
            completion = new CraftCompletion
            {
                BillId = bill.BillId,
                RecipeId = recipe.Id,
                QualityTier = 1,
                XpAwarded = xp
            };
            return true;
        }

        // Director default (S2): a repair on an item already at its ceiling is refused, so it costs no
        // materials and never lowers MaxCondition for nothing.
        private static bool IsAtCeiling(ItemInstanceState target)
        {
            return target.Condition >= target.MaxCondition;
        }

        private static bool TryGetRepairTarget(
            CraftBill bill,
            RecipeDef recipe,
            IItemInstances items,
            out ItemInstanceState target)
        {
            target = default;
            if (recipe == null || !recipe.IsRepair)
            {
                return false;
            }

            return bill != null && bill.TargetInstanceId > 0L && items != null &&
                   items.TryGetInstance(bill.TargetInstanceId, out target) && target.HasAnyTag(recipe.RepairOf);
        }

        private int OutputQuality(string billId, RecipeDef recipe, float level, int stationTier, int toolTier,
            IRandomSource random)
        {
            var mode = recipe.QualityMode;
            if (mode == QualityMode.None)
            {
                return 1;
            }

            var average = HeldTiers(billId, out var lowest);
            if (mode == QualityMode.InheritLowest)
            {
                return lowest;
            }

            var tier = CraftRules.RollQuality(recipe, level, average, stationTier, toolTier, random);
            return mode == QualityMode.RollCappedByLowest ? Math.Min(tier, lowest) : tier;
        }

        private float HeldTiers(string billId, out int lowest)
        {
            IReadOnlyList<TakenItem> held;
            lowest = 1;
            if (!_ledger.TryGetHeld(billId, out held) || held.Count == 0)
            {
                return 1f;
            }

            var weighted = 0f;
            var quantity = 0;
            lowest = held[0].QualityTier;
            for (var i = 0; i < held.Count; i++)
            {
                weighted += held[i].QualityTier * held[i].Qty;
                quantity += held[i].Qty;
                lowest = Math.Min(lowest, held[i].QualityTier);
            }

            return quantity > 0 ? weighted / quantity : 1f;
        }

        private static int HighestToolTier(List<ToolLine> lines, IToolProvider tools)
        {
            if (lines == null || lines.Count == 0 || tools == null)
            {
                return 0;
            }

            var best = 0;
            for (var i = 0; i < lines.Count; i++)
            {
                var tier = tools.HighestToolTier(lines[i].Tag);
                if (tier > best)
                {
                    best = tier;
                }
            }

            return best > 2 ? 2 : best;
        }

        private static bool IsBillComplete(CraftBill bill, RecipeDef recipe, ICraftStores stores)
        {
            if (bill.Mode == CraftBillMode.Count)
            {
                return bill.Done >= bill.Count;
            }

            if (bill.Mode == CraftBillMode.UntilStock)
            {
                if (stores == null || recipe.Outputs.Count == 0)
                {
                    return false;
                }

                return stores.Count(recipe.Outputs[0].DefId) >= bill.Count;
            }

            return false;
        }

        private static StationContext ResolveStation(CraftBill bill, StationRegistry stations)
        {
            if (bill == null || bill.IsHandCraft || stations == null)
            {
                return StationContext.Hand;
            }

            StationInfo info;
            if (!stations.TryGet(bill.StationId, out info))
            {
                return StationContext.Missing;
            }

            return StationContext.At(info.TypeId, info.Tier);
        }
    }
}
