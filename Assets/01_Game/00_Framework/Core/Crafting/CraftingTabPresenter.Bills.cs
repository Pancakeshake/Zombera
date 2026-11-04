// C5 presenter, bills + sub-modes half: open bills, salvage yields, repair restore and the C6 gates
// (PLAN.md §10, §11, §13, §14). Execution itself stays out of the presenter.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    public sealed partial class CraftingTabPresenter
    {
        /// <summary>Repair recipes only (PLAN.md §10); the Craft bucket deliberately excludes them.</summary>
        public void BuildRepairRows(List<CraftingRecipeRowState> into)
        {
            into.Clear();
            if (_catalog == null)
            {
                return;
            }

            for (var i = 0; i < _catalog.All.Count; i++)
            {
                var recipe = _catalog.All[i];
                if (recipe == null || !recipe.IsRepair)
                {
                    continue;
                }

                if (!CraftOutputGuard.HasAllOutputs(recipe, _outputExists))
                {
                    continue;
                }

                into.Add(RowFor(recipe, true));
            }
        }

        public List<CraftingRecipeRowState> BuildRepairRows()
        {
            var rows = new List<CraftingRecipeRowState>();
            BuildRepairRows(rows);
            return rows;
        }

        /// <summary>Every open bill; a closed bill drops out.</summary>
        public void BuildBillRows(List<CraftingBillRowState> into)
        {
            into.Clear();
            if (_bills == null)
            {
                return;
            }

            var count = _bills.CopyOpenBills(_billBuffer);
            for (var i = 0; i < count; i++)
            {
                var bill = _billBuffer[i];
                if (!bill.Closed)
                {
                    into.Add(BuildBillRow(bill));
                }
            }
        }

        public List<CraftingBillRowState> BuildBillRows()
        {
            var rows = new List<CraftingBillRowState>();
            BuildBillRows(rows);
            return rows;
        }

        public void BuildSalvageRows(List<CraftingSalvageRowState> into)
        {
            into.Clear();
            if (_salvage == null)
            {
                return;
            }

            _salvageKeyBuffer.Clear();
            _salvage.CopyDefKeys(_salvageKeyBuffer);
            _salvageKeyBuffer.Sort(StringComparer.Ordinal);
            for (var i = 0; i < _salvageKeyBuffer.Count; i++)
            {
                into.Add(new CraftingSalvageRowState { DefId = _salvageKeyBuffer[i] });
            }
        }

        public List<CraftingSalvageRowState> BuildSalvageRows()
        {
            var rows = new List<CraftingSalvageRowState>();
            BuildSalvageRows(rows);
            return rows;
        }

        /// <summary>Yield preview uses the same SalvageRules roll the C6 executor will use (fixed draw by default).</summary>
        public CraftingSalvageDetailState BuildSalvageDetail(string defId, float condition)
        {
            var detail = new CraftingSalvageDetailState
            {
                DefId = defId,
                Condition = CraftRules.Clamp(condition, 0f, 1f),
                Lines = new List<CraftingSalvageLineState>(),
                ActionEnabled = false,
                DisabledReason = SubModeReason(CraftingSubMode.Salvage)
            };

            if (_salvage == null)
            {
                detail.DisabledReason = "Salvage table is not configured.";
                return detail;
            }

            var result = SalvageRules.Roll(
                _salvage,
                defId,
                null,
                null,
                condition,
                LevelOf(CraftBoardHandler.CraftingSkillKey),
                _previewRandom,
                _salvageCap,
                _salvageYieldBuffer);
            detail.Found = result.Found;
            detail.TotalQuantity = result.TotalQuantity;
            for (var i = 0; i < result.LineCount; i++)
            {
                detail.Lines.Add(new CraftingSalvageLineState
                {
                    DefId = _salvageYieldBuffer[i].DefId,
                    Qty = _salvageYieldBuffer[i].Qty
                });
            }

            // C6: the action is live when the table resolves and a bag instance of that def exists.
            detail.ActionEnabled = detail.Found && _stores != null &&
                                   !string.IsNullOrEmpty(defId) && _stores.Count(defId) > 0;
            detail.DisabledReason = detail.ActionEnabled ? null : "No bag item to salvage.";
            return detail;
        }

        /// <summary>Restore preview for a repair recipe, using the recipe's own skill key for the level.</summary>
        public CraftingRepairDetailState BuildRepairDetail(
            string recipeId,
            float condition,
            float maxCondition)
        {
            var detail = new CraftingRepairDetailState
            {
                RecipeId = recipeId,
                ConditionBefore = CraftRules.Clamp(condition, 0f, 1f),
                MaxConditionBefore = CraftRules.Clamp(maxCondition, 0f, 1f),
                ActionEnabled = false,
                DisabledReason = SubModeReason(CraftingSubMode.Repair)
            };

            RecipeDef recipe;
            if (!TryGetRecipe(recipeId, out recipe) || !recipe.IsRepair)
            {
                detail.DisabledReason = "Select a repair recipe.";
                return detail;
            }

            var result = RepairRules.Apply(condition, maxCondition, LevelOf(recipe.SkillKey));
            detail.Found = true;
            detail.DisplayName = recipe.DisplayName;
            detail.ConditionAfter = result.Condition;
            detail.MaxConditionAfter = result.MaxCondition;
            detail.ActionEnabled = HasRepairTarget(recipe);
            detail.DisabledReason = detail.ActionEnabled ? null : "No matching item in the bag.";
            return detail;
        }

        public bool HasRepairTarget(RecipeDef recipe)
        {
            if (recipe == null || !recipe.IsRepair || recipe.RepairOf == null || _stores == null)
            {
                return false;
            }

            for (var i = 0; i < recipe.RepairOf.Count; i++)
            {
                if (_stores.CountTag(recipe.RepairOf[i]) > 0)
                {
                    return true;
                }
            }

            return false;
        }

        public CraftingSubModeState BuildSubMode(CraftingSubMode mode)
        {
            switch (mode)
            {
                case CraftingSubMode.Salvage:
                    return new CraftingSubModeState
                    {
                        Mode = mode,
                        ActionEnabled = _salvage != null,
                        DisabledReason = _salvage != null ? null : "Salvage table is not configured."
                    };
                case CraftingSubMode.Repair:
                    return new CraftingSubModeState
                    {
                        Mode = mode,
                        ActionEnabled = _stores != null && HasAnyRepairRecipe(),
                        DisabledReason = _stores != null ? null : "No bag."
                    };
                default:
                    return new CraftingSubModeState { Mode = mode, ActionEnabled = true };
            }
        }

        public static string SubModeReason(CraftingSubMode mode)
        {
            return null;
        }

        private bool HasAnyRepairRecipe()
        {
            if (_catalog == null)
            {
                return false;
            }

            for (var i = 0; i < _catalog.All.Count; i++)
            {
                if (_catalog.All[i] != null && _catalog.All[i].IsRepair)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Skill key -> display label; unknown keys stay verbatim (same map the tab used in C3).</summary>
        public static string SkillName(string skillKey)
        {
            switch (skillKey)
            {
                case "crafting": return "Crafting";
                case "cooking": return "Cooking";
                case "mechanics": return "Mechanics";
                case "medical": return "Medical";
                case "engineering": return "Engineering";
                case "vigilance": return "Vigilance";
                case "scavenging": return "Scavenging";
                default: return string.IsNullOrEmpty(skillKey) ? "Crafting" : skillKey;
            }
        }

        private CraftingBillRowState BuildBillRow(CraftBill bill)
        {
            RecipeDef recipe;
            TryGetRecipe(bill.RecipeId, out recipe);
            return new CraftingBillRowState
            {
                BillId = bill.BillId,
                RecipeName = recipe != null ? recipe.DisplayName : bill.RecipeId,
                Mode = bill.Mode,
                ModeText = ModeText(bill.Mode),
                Done = bill.Done,
                Count = bill.Count,
                Progress01 = _bills.Progress01(bill),
                StationLabel = StationLabel(bill),
                CancelActionId = "cancel:" + bill.BillId
            };
        }

        private string StationLabel(CraftBill bill)
        {
            if (bill.IsHandCraft)
            {
                return "Hand";
            }

            StationInfo station;
            if (_stations != null && _stations.TryGet(bill.StationId, out station))
            {
                return station.TypeId + " " + RomanTier(station.Tier);
            }

            return bill.StationId;
        }

        private static string RomanTier(int tier)
        {
            switch (tier)
            {
                case 1: return "I";
                case 2: return "II";
                case 3: return "III";
                default: return tier.ToString();
            }
        }

        private static string ModeText(CraftBillMode mode)
        {
            switch (mode)
            {
                case CraftBillMode.UntilStock: return "Until stock";
                case CraftBillMode.Forever: return "Forever";
                default: return "Count";
            }
        }
    }
}
