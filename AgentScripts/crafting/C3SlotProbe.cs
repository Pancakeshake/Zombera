// C3 slot probe (static state views): run as
//   unity command run_script --file AgentScripts/crafting/C3SlotProbe.cs --entry Zombera.AgentScripts.C3SlotProbe.Edit
// Self-contained on purpose: `run_script --file X` compiles X ALONE, so this file shares no class or helper
// with the other C3Slot*.cs files. Every entry returns a report string, never throws, and never writes a save.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Work;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;
using Zombera.Inventory.Runtime;
using Zombera.Jobs;
using Zombera.UI.SquadManagement;
using JobOwnerKind = Zombera.Jobs.OwnerKind;

namespace Zombera.AgentScripts
{
    public static class C3SlotProbe
    {
        private const string RecipesPath = "Zombera/Crafting/recipes";
        private const string SalvagePath = "Zombera/Crafting/salvage";

        // Same cross-call SessionState keys in every C3Slot*.cs file (run_script keeps no statics).
        internal const string RecipeKey = "C3SlotProbe.Recipe";
        internal const string GrantedKey = "C3SlotProbe.Granted";
        internal const string BaselineOutPrefix = "C3SlotProbe.BaselineOut.";
        internal const string BaselineXpPrefix = "C3SlotProbe.BaselineXp.";

        // ---------------------------------------------------------------- Edit
        public static string Edit()
        {
            var sb = new StringBuilder("C3SlotProbe.Edit\n");
            var hosts = UnityEngine.Object.FindObjectsByType<CraftingService>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            var boot = 0;
            for (var i = 0; i < hosts.Length; i++)
                if (hosts[i] != null && hosts[i].gameObject.scene.name == "Boot") boot++;
            sb.AppendLine("bootSceneLoaded=" + SceneManager.GetSceneByName("Boot").isLoaded);
            sb.AppendLine("craftingServiceHosts=" + hosts.Length + " bootHosts=" + boot);
            var asset = Resources.Load<TextAsset>(RecipesPath);
            if (asset == null) return sb.Append("RESULT: FAIL recipes TextAsset missing at " + RecipesPath).ToString();
            var errors = new List<string>();
            var catalog = RecipeCatalog.Parse(asset.text, out errors);
            sb.AppendLine("recipes parseErrors=" + errors.Count + " recipes=" + catalog.Count);
            for (var i = 0; i < errors.Count; i++) sb.AppendLine("  parse: " + errors[i]);
            var salvage = Resources.Load<TextAsset>(SalvagePath);
            sb.AppendLine("salvage loads=" + (salvage != null) + " bytes=" + (salvage == null ? 0 : salvage.text.Length));
            var blocked = Resources.Load<TextAsset>("Zombera/Crafting/recipes.blocked");
            var blockedWithExt = Resources.Load<TextAsset>("Zombera/Crafting/recipes.blocked.json");
            sb.AppendLine("recipes.blocked loadable=" + (blocked != null || blockedWithExt != null) + " (expected False)");
            var listed = 0;
            var hidden = new List<string>();
            for (var i = 0; i < catalog.All.Count; i++)
            {
                var recipe = catalog.All[i];
                if (CraftOutputGuard.HasAllOutputs(recipe, DefinitionExists)) listed++;
                else hidden.Add(recipe.Id);
            }
            sb.AppendLine("listedAfterOutputGuard=" + listed + "/" + catalog.Count);
            sb.AppendLine("hidden=" + (hidden.Count == 0 ? "(none)" : string.Join(", ", hidden)));
            sb.Append("RESULT: " + (errors.Count == 0 && salvage != null && blocked == null && blockedWithExt == null
                ? "PASS" : "FAIL"));
            return sb.ToString();
        }

        // ------------------------------------------------------------ Play state
        public static string PlayState()
        {
            var sb = new StringBuilder("C3SlotProbe.PlayState\n");
            if (!Application.isPlaying) return sb.Append("RESULT: FAIL not in play mode").ToString();
            var service = CraftingService.Instance;
            var host = WorkManager.Instance;
            if (service == null || host == null)
                return sb.Append("RESULT: FAIL crafting service or WorkManager missing").ToString();
            sb.AppendLine("hasWorld=" + service.HasWorld);
            sb.AppendLine("hasBoard=" + WorkManager.HasBoard);
            var handlers = Handlers(host.Board);
            sb.AppendLine("handlers=" + handlers.Count + " [" + string.Join(", ", handlers.Keys) + "]");
            sb.AppendLine("craftHandler=" + HandlerName(handlers, CraftBillBook.CraftTypeId));
            sb.AppendLine("cookHandler=" + HandlerName(handlers, CraftBillBook.CookTypeId));
            var records = BoardRecords(host.Board);
            var craftJobs = 0;
            var legacy = 0;
            for (var i = 0; i < records.Count; i++)
            {
                var type = SpecString(records[i], "TypeId");
                if (type != CraftBillBook.CraftTypeId && type != CraftBillBook.CookTypeId) continue;
                craftJobs++;
                if (SpecInt(records[i], "OwnerKind") != (int)JobOwnerKind.Bill) legacy++;
            }
            sb.AppendLine("boardJobs=" + records.Count + " craftOrCookJobs=" + craftJobs + " nonBillOwnedCraftJobs=" + legacy);
            var tab = UnityEngine.Object.FindFirstObjectByType<CraftingTabController>(FindObjectsInactive.Include);
            if (tab == null) sb.AppendLine("f3Tab=not found");
            else
            {
                var refs = SerializedRefs(tab);
                sb.AppendLine("f3Tab=" + tab.gameObject.name + " refs=" + refs.NonNull + "/" + refs.Total
                              + " null=[" + string.Join(", ", refs.NullNames) + "]");
                var content = Field(tab, "recipeListContent") as RectTransform;
                var rows = content == null ? -1 : content.GetComponentsInChildren<CraftingRecipeListItem>(true).Length;
                sb.AppendLine("f3RecipeRows=" + rows);
            }
            var direct = DirectControlRegistry.Current;
            sb.AppendLine("directControl=" + (direct == null ? "none" : direct.name)
                          + " hasActive=" + DirectControlRegistry.HasActive
                          + " suspended=" + DirectControlRegistry.IsSuspended);
            sb.Append("RESULT: " + (service.HasWorld && WorkManager.HasBoard ? "PASS" : "FAIL"));
            return sb.ToString();
        }

        // ------------------------------------------------------- Live separator
        public static string PlayKnown()
        {
            var sb = new StringBuilder("C3SlotProbe.PlayKnown (read-only)\n");
            if (!Application.isPlaying) return sb.Append("RESULT: FAIL not in play mode").ToString();
            var service = CraftingService.Instance;
            if (service == null || !service.HasWorld)
                return sb.Append("RESULT: FAIL crafting service/world missing").ToString();
            var world = service.World;
            var catalog = service.Catalog;
            sb.AppendLine("worldRecipes=" + world.Recipes.Count);
            sb.AppendLine("catalog=" + (catalog == null ? -1 : catalog.Count));
            sb.AppendLine("knownRecipes=" + service.KnownRecipes().Count);
            var pending = Field(service, "_pendingWorld");
            if (pending == null) sb.AppendLine("pending=none");
            else
            {
                var known = Field(pending, "knownRecipes") as System.Collections.ICollection;
                sb.AppendLine("pending=present knownRecipes=" + (known == null ? 0 : known.Count));
            }
            string[] ids = { "med_bandage", "mat_rope", "trap_bottle_noisemaker", "tool_scoop_improvised" };
            for (var i = 0; i < ids.Length; i++)
            {
                var id = ids[i];
                var hasDefinition = InventoryRuntime.TryGetDefinition(id, out _);
                RecipeDef recipe = null;
                var inCatalog = catalog != null && catalog.TryGet(id, out recipe);
                sb.AppendLine(id + " known=" + world.Recipes.IsKnown(id)
                              + " def=" + hasDefinition
                              + " station=" + (inCatalog ? recipe.Station.TypeId : "<missing>")
                              + " discovery=" + (inCatalog ? recipe.Discovery.Kind.ToString() : "<missing>"));
            }
            var ok = catalog != null && catalog.Count > 0 && world.Recipes.Count > 0;
            sb.Append("RESULT: " + (ok ? "PASS" : "FAIL") + " (book empty -> separator)");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- helpers
        private static bool DefinitionExists(string defId) => InventoryRuntime.TryGetDefinition(defId, out _);

        private static List<object> BoardRecords(JobBoard board)
        {
            var records = new List<object>();
            var slots = Field(board, "_slots") as System.Collections.IEnumerable;
            if (slots == null) return records;
            foreach (var slot in slots) if (slot != null) records.Add(slot);
            return records;
        }

        private static Dictionary<string, object> Handlers(JobBoard board)
        {
            var handlers = new Dictionary<string, object>(StringComparer.Ordinal);
            var raw = Field(board, "_handlers") as System.Collections.IDictionary;
            if (raw == null) return handlers;
            foreach (System.Collections.DictionaryEntry entry in raw) handlers[(string)entry.Key] = entry.Value;
            return handlers;
        }

        private static string HandlerName(Dictionary<string, object> handlers, string typeId)
        {
            object handler;
            return handlers.TryGetValue(typeId, out handler) && handler != null ? handler.GetType().Name : "<missing>";
        }

        private static string SpecString(object record, string field)
        {
            var spec = Field(record, "Spec");
            return spec == null ? "" : Convert.ToString(Field(spec, field));
        }

        private static int SpecInt(object record, string field)
        {
            var spec = Field(record, "Spec");
            return spec == null ? -1 : Convert.ToInt32(Field(spec, field));
        }

        private sealed class RefReport
        {
            public int Total;
            public int NonNull;
            public readonly List<string> NullNames = new List<string>();
        }

        private static RefReport SerializedRefs(object target)
        {
            var report = new RefReport();
            var fields = target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (field.GetCustomAttribute<SerializeField>() == null) continue;
                if (!typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType)) continue;
                report.Total++;
                if (field.GetValue(target) as UnityEngine.Object != null) report.NonNull++;
                else report.NullNames.Add(field.Name);
            }
            return report;
        }

        private static object Field(object target, string name)
        {
            if (target == null) return null;
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return field == null ? null : field.GetValue(target);
        }
    }
}
