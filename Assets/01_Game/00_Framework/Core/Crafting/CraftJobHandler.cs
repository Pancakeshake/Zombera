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

    public sealed class CraftJobHandler
    {
        private readonly RecipeCatalog _catalog;
        private readonly BillLedger _ledger;
        private readonly RepeatCraftFalloff _falloff;
        private readonly List<TakenItem> _takenBuffer = new List<TakenItem>(8);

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
            out CraftBlockReason reason)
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

            if (_ledger.HasHeld(bill.BillId))
            {
                return true;
            }

            if (stores == null || !stores.CanTakeAll(recipe.Inputs))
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
            CraftCompletion[] completions)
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
                dtWork -= remaining;
                progressMinutes = 0f;
                completions[written] = CompleteOne(bill, recipe, crafterLevel, stations, stores, tools, random);
                written++;
                bill.Done++;

                if (IsBillComplete(bill, recipe, stores) || dtWork <= 0f)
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

            var refund = _ledger.Refund(bill.BillId, progress01);
            if (stores != null)
            {
                for (var i = 0; i < refund.Count; i++)
                {
                    stores.TryAdd(refund[i].DefId, refund[i].Qty, refund[i].QualityTier);
                }
            }

            return refund;
        }

        private bool EnsureInputsHeld(CraftBill bill, RecipeDef recipe, ICraftStores stores)
        {
            if (_ledger.HasHeld(bill.BillId))
            {
                return true;
            }

            _takenBuffer.Clear();
            if (!stores.TryTakeAll(recipe.Inputs, _takenBuffer))
            {
                return false;
            }

            _ledger.Hold(bill.BillId, _takenBuffer);
            return true;
        }

        private CraftCompletion CompleteOne(
            CraftBill bill,
            RecipeDef recipe,
            float crafterLevel,
            StationRegistry stations,
            ICraftStores stores,
            IToolProvider tools,
            IRandomSource random)
        {
            var averageTier = AverageHeldTier(bill.BillId);
            var station = ResolveStation(bill, stations);
            var stationTier = station.Present &&
                              !string.Equals(station.TypeId, StationTypes.None, StringComparison.Ordinal)
                ? station.Tier
                : 1;
            var toolTier = HighestToolTier(recipe.Tools, tools);
            var quality = CraftRules.RollQuality(recipe, crafterLevel, averageTier, stationTier, toolTier, random);
            var xp = CraftRules.XpForCraft(recipe, crafterLevel, _falloff.NextMultiplier(recipe.Id));

            _ledger.Release(bill.BillId);
            for (var i = 0; i < recipe.Outputs.Count; i++)
            {
                var output = recipe.Outputs[i];
                if (output.Qty > 0 && !string.IsNullOrEmpty(output.DefId))
                {
                    stores.TryAdd(output.DefId, output.Qty, quality);
                }
            }

            return new CraftCompletion
            {
                BillId = bill.BillId,
                RecipeId = recipe.Id,
                QualityTier = quality,
                XpAwarded = xp
            };
        }

        private float AverageHeldTier(string billId)
        {
            IReadOnlyList<TakenItem> held;
            if (!_ledger.TryGetHeld(billId, out held) || held.Count == 0)
            {
                return 1f;
            }

            var weighted = 0f;
            var quantity = 0;
            for (var i = 0; i < held.Count; i++)
            {
                weighted += held[i].QualityTier * held[i].Qty;
                quantity += held[i].Qty;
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
