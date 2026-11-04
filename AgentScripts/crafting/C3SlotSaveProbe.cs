// C3 slot save round-trip probe: run as
//   unity command run_script --file AgentScripts/crafting/C3SlotSaveProbe.cs --entry Zombera.AgentScripts.C3SlotSaveProbe.PlaySaveRoundTrip
// Self-contained on purpose: `run_script --file X` compiles X ALONE, so this file shares no class or helper with the
// other C3Slot*.cs files. It touches only the in-memory save provider; it never lists, deletes or writes a save file.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEditor;
using Zombera.Characters;
using Zombera.Characters.Work;
using Zombera.Core;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;
using Zombera.Inventory.Runtime;
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.AgentScripts
{
    public static class C3SlotSaveProbe
    {
        private const string HandRecipeId = "med_bandage";
        private const string LegacyRecipeId = "mat_rope";

        // Same cross-call SessionState keys in every C3Slot*.cs file (run_script keeps no statics).
        internal const string RecipeKey = "C3SlotProbe.Recipe";
        internal const string GrantedKey = "C3SlotProbe.Granted";
        internal const string BaselineOutPrefix = "C3SlotProbe.BaselineOut.";
        internal const string BaselineXpPrefix = "C3SlotProbe.BaselineXp.";

        // ---------------------------------------------------------- Save round trip
        public static string PlaySaveRoundTrip()
        {
            var sb = new StringBuilder("C3SlotProbe.PlaySaveRoundTrip (in memory only)\n");
            if (!Application.isPlaying) return sb.Append("RESULT: FAIL not in play mode").ToString();
            var service = CraftingService.Instance;
            var host = WorkManager.Instance;
            var leader = Leader();
            if (service == null || !service.HasWorld || host == null || !WorkManager.HasBoard
                || leader == null || leader.Inventory == null)
                return sb.Append("RESULT: FAIL no world/board/leader").ToString();
            var provider = UnityEngine.Object.FindFirstObjectByType<CraftingSaveProvider>();
            GameObject providerHost = null;
            if (provider == null)
            {
                providerHost = new GameObject("~C3SlotProbeProvider");
                provider = providerHost.AddComponent<CraftingSaveProvider>();
            }
            var granted = new List<TakenItem>();
            CraftBill created = null;
            var recipe = FindRecipe(service, SessionGet(RecipeKey))
                         ?? FindHandRecipe(service);
            if (recipe == null)
            {
                if (providerHost != null) UnityEngine.Object.Destroy(providerHost);
                return sb.Append("RESULT: FAIL no known hand recipe").ToString();
            }
            var inventory = (IInventoryHolder)leader.Inventory;
            IItemStore bag;
            UnitItemStores.TryGet(leader, out bag);
            var stores = service.StoresFor(leader, inventory);
            var recipeId = recipe.Id;
            try
            {
                string error;
                var existing = SingleOpenBill(service, recipeId, out error);
                if (error != null) return sb.Append("RESULT: FAIL " + error).ToString();
                if (existing == null)
                {
                    if (bag == null || stores == null) return sb.Append("RESULT: FAIL no leader bag").ToString();
                    if (!service.CanCraftNow(recipe, leader, inventory)) GrantInputs(sb, bag, recipe, granted);
                    if (!service.CanCraftNow(recipe, leader, inventory))
                    {
                        RemoveGranted(bag, granted);
                        return sb.Append("RESULT: FAIL cannot make a bill: inputs/level gate").ToString();
                    }
                    created = service.QueueCraft(recipe, leader, inventory, 1);
                    if (created == null)
                    {
                        RemoveGranted(bag, granted);
                        return sb.Append("RESULT: FAIL cannot make a bill: QueueCraft returned null").ToString();
                    }
                }
                var bill = existing ?? created;
                sb.AppendLine("bill=" + bill.BillId + " recipe=" + bill.RecipeId + " created=" + (created != null));
                var entryWorld = service.CaptureWorld();
                var entryBoard = host.CaptureBoard();
                var entryJobIds = JobIds(service);
                var entryBills = entryWorld.bills.Bills.Count;
                var entryLedger = entryWorld.bills.Ledger.Count;
                var entryLedgerJson = JsonUtility.ToJson(entryWorld.bills.Ledger);
                var boardJson = JsonUtility.ToJson(entryBoard);
                host.RestoreBoard(JsonUtility.FromJson<JobBoardSaveData>(boardJson));
                var save = new GameSaveData();
                provider.OnSave(save);
                var json = JsonUtility.ToJson(save);
                var roundTrip = JsonUtility.FromJson<GameSaveData>(json);
                var roundTripBills = roundTrip.crafting.world.bills.Bills.Count;
                var ledgerOk = roundTrip.crafting.world.bills.Ledger.Count == entryLedger
                               && JsonUtility.ToJson(roundTrip.crafting.world.bills.Ledger) == entryLedgerJson;
                var countsOk = roundTrip.crafting.version == 2 && roundTripBills == entryBills && roundTripBills >= 1;
                sb.AppendLine("version=" + roundTrip.crafting.version + " expected=2");
                sb.AppendLine("bills=" + roundTripBills + " expected=" + entryBills + " (must be >=1)");
                sb.AppendLine("ledger=" + roundTrip.crafting.world.bills.Ledger.Count + " expected=" + entryLedger
                              + " match=" + ledgerOk);
                provider.OnLoad(roundTrip);
                var restored = JobIds(service);
                var same = SameJobIds(entryJobIds, restored);
                var awaiting = AwaitingOwners(host.Board, restored);
                sb.AppendLine("jobIdsUnchanged=" + same + " awaitingOwner=" + awaiting);
                var legacy = JsonUtility.FromJson<GameSaveData>(LegacyJson());
                provider.OnLoad(legacy);
                var legacyOk = service.World.Bills.BillCount == 1
                               && service.World.Bills.Capture().Bills[0].RecipeId == LegacyRecipeId;
                sb.AppendLine("legacyImported=" + legacyOk + " bills=" + service.World.Bills.BillCount
                              + " (one Queued kept, one Complete dropped)");
                var restoreOk = false;
                try
                {
                    restoreOk = Restore(host, boardJson, entryWorld, entryJobIds, entryBills);
                    sb.AppendLine("restored=" + restoreOk + " bills=" + service.World.Bills.BillCount
                                  + " expected=" + entryBills);
                }
                catch (Exception restoreError)
                {
                    sb.AppendLine("restored=False (" + restoreError.GetType().Name + ": " + restoreError.Message + ")");
                }
                if (created != null)
                {
                    var live = SingleOpenBill(service, recipeId, out _);
                    if (live != null)
                    {
                        List<TakenItem> refund;
                        service.World.Bills.CancelBill(live.BillId, "C3SlotProbe PlaySaveRoundTrip cleanup", stores, out refund);
                    }
                }
                RemoveGranted(bag, granted);
                sb.Append("RESULT: " + (countsOk && ledgerOk && same && awaiting && legacyOk && restoreOk ? "PASS" : "FAIL"));
                return sb.ToString();
            }
            catch (Exception exception)
            {
                if (created != null)
                {
                    var live = SingleOpenBill(service, recipeId, out _);
                    if (live != null)
                    {
                        List<TakenItem> refund;
                        service.World.Bills.CancelBill(live.BillId, "C3SlotProbe exception cleanup", stores, out refund);
                    }
                }
                RemoveGranted(bag, granted);
                sb.AppendLine("exception=" + exception.GetType().Name + ": " + exception.Message);
                sb.Append("RESULT: FAIL");
                return sb.ToString();
            }
            finally
            {
                if (providerHost != null) UnityEngine.Object.Destroy(providerHost);
            }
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

        private static Dictionary<string, long> JobIds(CraftingService service)
        {
            var ids = new Dictionary<string, long>(StringComparer.Ordinal);
            var bills = service.CaptureWorld().bills.Bills;
            for (var i = 0; i < bills.Count; i++)
            {
                JobId id;
                if (service.World.Bills.TryGetJobId(bills[i].BillId, out id)) ids[bills[i].BillId] = id.Value;
            }
            return ids;
        }

        private static bool SameJobIds(Dictionary<string, long> before, Dictionary<string, long> after)
        {
            if (before.Count != after.Count) return false;
            foreach (var pair in before)
            {
                long value;
                if (!after.TryGetValue(pair.Key, out value) || value != pair.Value) return false;
            }
            return true;
        }

        private static bool Restore(
            WorkManager host, string boardJson, CraftingWorldState world,
            Dictionary<string, long> entryJobIds, int entryBills)
        {
            host.RestoreBoard(JsonUtility.FromJson<JobBoardSaveData>(boardJson));
            CraftingService.Instance.RestoreWorld(world);
            var after = JobIds(CraftingService.Instance);
            return CraftingService.Instance.World.Bills.BillCount == entryBills
                   && SameJobIds(entryJobIds, after);
        }

        private static string LegacyJson()
        {
            return "{\"crafting\":{\"queueEntries\":["
                   + "{\"queueEntryId\":\"probe-q\",\"recipeId\":\"" + LegacyRecipeId
                   + "\",\"quantityRemaining\":1,\"status\":0},"
                   + "{\"queueEntryId\":\"probe-c\",\"recipeId\":\"" + LegacyRecipeId
                   + "\",\"quantityRemaining\":1,\"status\":3}]}}";
        }

        private static List<object> BoardRecords(JobBoard board)
        {
            var records = new List<object>();
            var slots = Field(board, "_slots") as System.Collections.IEnumerable;
            if (slots == null) return records;
            foreach (var slot in slots) if (slot != null) records.Add(slot);
            return records;
        }

        private static bool AwaitingOwners(JobBoard board, Dictionary<string, long> jobs)
        {
            var records = BoardRecords(board);
            foreach (var pair in jobs)
            {
                var found = false;
                for (var i = 0; i < records.Count; i++)
                {
                    var id = Convert.ToInt64(Field(records[i], "Id").ToString());
                    if (id != pair.Value) continue;
                    found = true;
                    if (Convert.ToBoolean(Field(records[i], "AwaitingOwner"))) return false;
                }
                if (!found) return false;
            }
            return true;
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

        private static void RemoveGranted(IItemStore bag, IReadOnlyList<TakenItem> granted)
        {
            if (bag == null || granted == null) return;
            for (var i = 0; i < granted.Count; i++)
            {
                var qty = Math.Min(granted[i].Qty, bag.Count(granted[i].DefId));
                if (qty > 0) bag.TryRemove(granted[i].DefId, qty, null);
            }
        }

        private static object Field(object target, string name)
        {
            if (target == null) return null;
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return field == null ? null : field.GetValue(target);
        }
    }
}
