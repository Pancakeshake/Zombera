// GodotWorkbenchModels.cs — Milestone G52. RimWorld/Kenshi bill-driven workbench, quality-tier,
// prop-salvage, and base claim/storage value types. Pure data + static math, headless-safe:
// no Godot nodes, no UnityEngine refs. Named to mirror live Zombera.{Crafting,Building,Inventory}.
using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    // Tier-1 Zombera.Crafting station catalogue (5 stations).
    public enum WorkbenchStation { AmmoPress, WeaponBench, WoodworkingBench, MedicalTable, ForgeSmelter }

    // Salvageable world-prop targets.
    public enum SalvageProp { WreckedCar, ScrapPile, WoodenCrate, BrokenAppliance }

    // Zombera.Building construction tier ladder: Wood -> ReinforcedWood -> Concrete -> Steel.
    public enum ConMaterial { Wood, ReinforcedWood, Concrete, Steel }

    // Zombera.Crafting QualityEffects tiers (skill-rolled).
    public enum QualityTier { Shoddy, Normal, Good, Masterwork, Legendary }

    // CraftBillBook repeat modes.
    public enum BillMode { DoXTimes, DoUntilYouHave, DoForever }

    public static class QualityEffects
    {
        // Stat multiplier applied to a crafted item by its rolled quality tier.
        public static float Multiplier(QualityTier t) => t switch
        {
            QualityTier.Shoddy => 0.7f,
            QualityTier.Normal => 1.0f,
            QualityTier.Good => 1.15f,
            QualityTier.Masterwork => 1.4f,
            QualityTier.Legendary => 1.8f,
            _ => 1.0f,
        };

        // Higher crafter skill (0..100) rolls a higher tier. Deterministic (headless-safe, no RNG).
        public static QualityTier Roll(float crafterSkill) => crafterSkill switch
        {
            >= 85f => QualityTier.Legendary,
            >= 65f => QualityTier.Masterwork,
            >= 40f => QualityTier.Good,
            >= 15f => QualityTier.Normal,
            _ => QualityTier.Shoddy,
        };
    }

    // One workbench recipe: which station, raw inputs pulled from storage, work units to complete, output id.
    public sealed class WorkbenchRecipe
    {
        public WorkbenchStation Station;
        public string OutputId;
        public float WorkCost;
        public readonly Dictionary<string, int> Inputs = new();
    }

    public static class WorkbenchCatalog
    {
        public static readonly IReadOnlyDictionary<string, WorkbenchRecipe> Recipes =
            new Dictionary<string, WorkbenchRecipe>
            {
                ["9mm_ammo"] = Recipe(WorkbenchStation.AmmoPress, "9mm_ammo", 1f, ("scrap", 2)),
                ["pipe_pistol"] = Recipe(WorkbenchStation.WeaponBench, "pipe_pistol", 4f, ("scrap", 5), ("wood", 2)),
                ["plank"] = Recipe(WorkbenchStation.WoodworkingBench, "plank", 1f, ("wood", 2)),
                ["bandage"] = Recipe(WorkbenchStation.MedicalTable, "bandage", 1f, ("scrap", 1)),
                ["steel_ingot"] = Recipe(WorkbenchStation.ForgeSmelter, "steel_ingot", 3f, ("scrap", 4), ("fuel", 1)),
            };

        private static WorkbenchRecipe Recipe(WorkbenchStation s, string outId, float cost, params (string, int)[] ins)
        {
            var r = new WorkbenchRecipe { Station = s, OutputId = outId, WorkCost = cost };
            foreach (var (id, n) in ins) r.Inputs[id] = n;
            return r;
        }
    }

    // RimWorld bill on a station: produce OutputId per Mode until the target condition is met.
    public sealed class CraftBill
    {
        public WorkbenchStation Station;
        public string RecipeId;
        public int Target;
        public BillMode Mode;
        public int Made;
        public float Work; // accumulated work units toward the current item
        public bool Done; // DoXTimes/DoUntilYouHave satisfied
    }

    // Linked base storage network: shared item pool that bills pull inputs from and push outputs to.
    public sealed class BaseStorageNetwork
    {
        public readonly List<int> ContainerIds = new();
        private readonly Dictionary<string, int> _items = new();

        public int Count(string id) => _items.TryGetValue(id, out var n) ? n : 0;
        public void Add(string id, int n) { if (n != 0) _items[id] = Count(id) + n; }

        public bool CanPull(IReadOnlyDictionary<string, int> inputs)
        {
            foreach (var kv in inputs) if (Count(kv.Key) < kv.Value) return false;
            return true;
        }

        public bool TryPull(IReadOnlyDictionary<string, int> inputs)
        {
            if (!CanPull(inputs)) return false;
            foreach (var kv in inputs) _items[kv.Key] = Count(kv.Key) - kv.Value;
            return true;
        }
    }

    // Base claim: control radius around an anchor, linked to one storage network.
    public sealed class BaseClaim
    {
        public float Radius;
        public BaseStorageNetwork Storage;
    }

    // A placed structure that can be upgraded up the material ladder or deconstructed for a refund.
    public sealed class ConstructionSite
    {
        public ConMaterial Tier = ConMaterial.Wood;
        public int Invested; // total material units sunk in (for the 60% deconstruct refund)

        // Material units to advance to the next tier (null at Steel = max).
        public static int? UpgradeCost(ConMaterial t) => t switch
        {
            ConMaterial.Wood => 10,
            ConMaterial.ReinforcedWood => 15,
            ConMaterial.Concrete => 20,
            _ => null,
        };
    }
}
