// C3 slot bill entries: PlayBill, PlayBillResult, Cleanup. Run as
//   unity command run_script --file AgentScripts/crafting/C3SlotBill.cs --entry Zombera.AgentScripts.C3SlotBill.PlayBill
// Self-contained on purpose: `run_script --file X` compiles X ALONE, so this file shares no class or helper with the
// other C3Slot*.cs files. Cross-call bill state lives only in editor SessionState, with the same keys as the rest.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEditor;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Work;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;
using Zombera.Inventory.Runtime;
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.AgentScripts
{
    public static class C3SlotBill
    {
        private const string HandRecipeId = "med_bandage";

        // Same cross-call SessionState keys in every C3Slot*.cs file (run_script keeps no statics).
        internal const string RecipeKey = "C3SlotProbe.Recipe";
        internal const string GrantedKey = "C3SlotProbe.Granted";
        internal const string BaselineOutPrefix = "C3SlotProbe.BaselineOut.";
        internal const string BaselineXpPrefix = "C3SlotProbe.BaselineXp.";

        // ---------------------------------------------------------------- Play bill
        public static string PlayBill() => PlayBillInternal(true);

        private static string PlayBillInternal(bool grantInputs)
        {
            var sb = new StringBuilder("C3SlotProbe.PlayBill grantInputs=" + grantInputs + "\n");
            if (!Application.isPlaying) return sb.Append("RESULT: FAIL not in play mode").ToString();
            var service = CraftingService.Instance;
            var leader = Leader();
            if (service == null || !service.HasWorld || leader == null || leader.Inventory == null)
                return sb.Append("RESULT: FAIL no world/leader/inventory").ToString();
            var recipe = FindHandRecipe(service);
            if (recipe == null) return sb.Append("RESULT: FAIL no known hand recipe").ToString();
            string error;
            var existing = SingleOpenBill(service, recipe.Id, out error);
            if (error != null) return sb.Append("RESULT: FAIL " + error).ToString();
            if (existing != null) return sb.Append("RESULT: FAIL bill already open: " + existing.BillId).ToString();
            var inventory = (IInventoryHolder)leader.Inventory;
            IItemStore bag;
            UnitItemStores.TryGet(leader, out bag);
            var stores = service.StoresFor(leader, inventory);
            if (bag == null || stores == null) return sb.Append("RESULT: FAIL no leader bag").ToString();
            var outputDefId = recipe.Outputs[0].DefId;
            SessionSet(RecipeKey, recipe.Id);
            SessionSet(BaselineOutPrefix + recipe.Id,
                stores.Count(outputDefId).ToString(CultureInfo.InvariantCulture));
            SessionSet(BaselineXpPrefix + recipe.Id,
                XpOf(leader, recipe.SkillKey).ToString("R", CultureInfo.InvariantCulture));
            var granted = new List<TakenItem>();
            if (grantInputs) GrantInputs(sb, bag, recipe, granted);
            StoreGranted(granted);
            sb.AppendLine("canCraftNow=" + service.CanCraftNow(recipe, leader, inventory));
            if (!service.CanCraftNow(recipe, leader, inventory))
            {
                RemoveGranted(bag, granted);
                StoreGranted(new List<TakenItem>());
                return sb.Append("RESULT: FAIL inputs/level gate did not pass").ToString();
            }
            var bill = service.QueueCraft(recipe, leader, inventory, 1);
            if (bill == null)
            {
                RemoveGranted(bag, granted);
                StoreGranted(new List<TakenItem>());
                return sb.Append("RESULT: FAIL QueueCraft returned null").ToString();
            }
            sb.AppendLine("bill=" + bill.BillId + " recipe=" + bill.RecipeId + " count=" + bill.Count);
            var direct = DirectControlRegistry.Current;
            sb.AppendLine("directControl=" + (direct == null ? "none" : direct.name)
                          + " leaderControlled=" + DirectControlRegistry.IsDirectlyControlled(leader)
                          + " suspended=" + DirectControlRegistry.IsSuspended);
            sb.Append("RESULT: PASS");
            return sb.ToString();
        }

        // -------------------------------------------------------------- Result
        public static string PlayBillResult()
        {
            var sb = new StringBuilder("C3SlotProbe.PlayBillResult\n");
            if (!Application.isPlaying) return sb.Append("RESULT: FAIL not in play mode").ToString();
            var service = CraftingService.Instance;
            var leader = Leader();
            if (service == null || !service.HasWorld || leader == null || leader.Inventory == null)
                return sb.Append("RESULT: FAIL no world/leader/inventory").ToString();
            var recipeId = SessionGet(RecipeKey);
            RecipeDef recipe = FindRecipe(service, recipeId);
            if (recipe == null) return sb.Append("RESULT: FAIL no hand recipe marker (run PlayBill first)").ToString();
            string error;
            var bill = SingleOpenBill(service, recipe.Id, out error);
            if (error != null) return sb.Append("RESULT: FAIL " + error).ToString();
            if (bill == null) return sb.Append("RESULT: FAIL no open probe bill for " + recipe.Id).ToString();
            JobId jobId;
            var hasJob = service.World.Bills.TryGetJobId(bill.BillId, out jobId);
            var job = "<dropped>";
            if (hasJob && WorkManager.HasBoard && WorkManager.Instance.Board.TryGetJob(jobId, out var view))
                job = "id=" + jobId.Value + " state=" + view.State + " progress01=" + view.Progress01.ToString("0.###");
            var stores = service.StoresFor(leader, (IInventoryHolder)leader.Inventory);
            var outputDefId = recipe.Outputs[0].DefId;
            var baselineOut = ParseInt(SessionGet(BaselineOutPrefix + recipe.Id));
            var baselineXp = ParseFloat(SessionGet(BaselineXpPrefix + recipe.Id));
            var output = stores == null ? 0 : stores.Count(outputDefId) - baselineOut;
            var xp = XpOf(leader, recipe.SkillKey) - baselineXp;
            sb.AppendLine("bill=" + bill.BillId + " recipe=" + bill.RecipeId + " closed=" + bill.Closed
                          + " done=" + bill.Done + "/" + bill.Count);
            sb.AppendLine("progressMinutes=" + bill.ProgressMinutes.ToString("0.###") + " job=" + job);
            sb.AppendLine("output=" + outputDefId + " delta=" + output + " xpDelta=" + xp.ToString("0.###"));
            sb.AppendLine("heldInputLines=" + service.World.Bills.Capture().Ledger.Count);
            sb.Append("RESULT: PASS");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- Cleanup
        public static string Cleanup()
        {
            var sb = new StringBuilder("C3SlotProbe.Cleanup\n");
            if (Application.isPlaying)
            {
                var service = CraftingService.Instance;
                var leader = Leader();
                var recipeId = SessionGet(RecipeKey);
                if (service != null && service.HasWorld && !string.IsNullOrEmpty(recipeId))
                {
                    string error;
                    var bill = SingleOpenBill(service, recipeId, out error);
                    if (error != null) sb.AppendLine("billLookup=" + error);
                    if (bill != null)
                    {
                        var stores = leader == null ? null : service.StoresFor(leader, (IInventoryHolder)leader.Inventory);
                        List<TakenItem> refund;
                        var cancelled = service.World.Bills.CancelBill(bill.BillId, "C3SlotProbe cleanup", stores, out refund);
                        sb.AppendLine("cancelled=" + cancelled + " refundLines=" + (refund == null ? 0 : refund.Count));
                    }
                }
                IItemStore bag;
                if (leader != null && UnitItemStores.TryGet(leader, out bag))
                    RemoveGranted(bag, ReadGranted());
            }
            SessionErase(RecipeKey);
            SessionErase(GrantedKey);
            sb.Append("RESULT: PASS");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- helpers
        private static Unit Leader()
        {
            return UnitManager.HasInstance ? UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player) : null;
        }

        private static RecipeDef FindRecipe(CraftingService service, string recipeId)
        {
            RecipeDef recipe;
            return service != null && !string.IsNullOrEmpty(recipeId) && service.Catalog.TryGet(recipeId, out recipe)
                ? recipe : null;
        }

        private static float XpOf(Unit unit, string skillKey)
        {
            if (unit == null || unit.Stats == null) return 0f;
            return unit.Stats.GetCurrentExperience(SkillOf(skillKey));
        }

        private static UnitSkillType SkillOf(string key)
        {
            switch (key)
            {
                case "cooking": return UnitSkillType.Cooking;
                case "medical": return UnitSkillType.Medical;
                case "mechanics": return UnitSkillType.Mechanics;
                case "engineering": return UnitSkillType.Engineering;
                case "vigilance": return UnitSkillType.Vigilance;
                case "scavenging": return UnitSkillType.Scavenging;
                default: return UnitSkillType.Crafting;
            }
        }

        private static RecipeDef FindHandRecipe(CraftingService service)
        {
            var known = service.KnownRecipes();
            RecipeDef fallback = null;
            for (var i = 0; i < known.Count; i++)
            {
                var recipe = known[i];
                if (recipe.Outputs == null || recipe.Outputs.Count == 0) continue;
                if (!string.Equals(recipe.Station.TypeId, StationTypes.None, StringComparison.Ordinal)) continue;
                if (string.Equals(recipe.Id, HandRecipeId, StringComparison.Ordinal)) return recipe;
                if (fallback == null) fallback = recipe;
            }
            return fallback;
        }

        private static void GrantInputs(StringBuilder sb, IItemStore bag, RecipeDef recipe, List<TakenItem> granted)
        {
            for (var i = 0; i < recipe.Inputs.Count; i++)
            {
                var line = recipe.Inputs[i];
                var defId = line.UsesTag ? FirstDefWithTag(line.Tag) : line.DefId;
                if (string.IsNullOrEmpty(defId)) continue;
                if (!bag.TryAdd(defId, line.Qty, ItemQuality.Common))
                {
                    sb.AppendLine("grant FAILED " + defId + " x" + line.Qty);
                    continue;
                }
                granted.Add(TakenItem.Create(defId, line.Qty, (int)ItemQuality.Common));
                sb.AppendLine("granted " + defId + " x" + line.Qty);
            }
        }

        private static string FirstDefWithTag(string tag)
        {
            var defs = InventoryRuntime.Catalog.ByTag(tag);
            return defs == null || defs.Count == 0 ? null : defs[0].Id;
        }

        // Locate the probe's bill from live CraftBillBook state: exactly one open bill for the recipe.
        private static CraftBill SingleOpenBill(CraftingService service, string recipeId, out string error)
        {
            error = null;
            if (service == null || !service.HasWorld || string.IsNullOrEmpty(recipeId)) return null;
            var state = service.World.Bills.Capture();
            CraftBill found = null;
            for (var i = 0; i < state.Bills.Count; i++)
            {
                var bill = state.Bills[i];
                if (bill == null || bill.Closed) continue;
                if (!string.Equals(bill.RecipeId, recipeId, StringComparison.Ordinal)) continue;
                if (found != null)
                {
                    error = "multiple open bills for " + recipeId;
                    return null;
                }
                found = bill;
            }
            return found;
        }

        private static string SessionGet(string key) => SessionState.GetString(key, "");
        private static void SessionSet(string key, string value) => SessionState.SetString(key, value ?? "");
        private static void SessionErase(string key) => SessionState.EraseString(key);

        private static void StoreGranted(IReadOnlyList<TakenItem> granted)
        {
            var text = "";
            for (var i = 0; i < granted.Count; i++)
                text += granted[i].DefId + ":" + granted[i].Qty + ";";
            SessionSet(GrantedKey, text);
        }

        private static List<TakenItem> ReadGranted()
        {
            var granted = new List<TakenItem>();
            var raw = SessionGet(GrantedKey);
            var parts = raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                var split = parts[i].LastIndexOf(':');
                int qty;
                if (split <= 0 || !int.TryParse(parts[i].Substring(split + 1), out qty)) continue;
                granted.Add(TakenItem.Create(parts[i].Substring(0, split), qty, (int)ItemQuality.Common));
            }
            return granted;
        }

        private static void RemoveGranted(IItemStore bag, IReadOnlyList<TakenItem> granted)
        {
            if (bag == null || granted == null) return;
            for (var i = 0; i < granted.Count; i++)
            {
                var qty = Math.Min(granted[i].Qty, bag.Count(granted[i].DefId));
                if (qty > 0) bag.TryRemove(granted[i].DefId, qty, null);
            }
        }

        private static int ParseInt(string text)
        {
            int value;
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : 0;
        }

        private static float ParseFloat(string text)
        {
            float value;
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : 0f;
        }
    }
}
