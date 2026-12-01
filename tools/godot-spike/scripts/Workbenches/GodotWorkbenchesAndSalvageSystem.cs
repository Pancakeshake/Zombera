// GodotWorkbenchesAndSalvageSystem.cs — Milestone G52. Bill-driven workbench crafting with
// skill-rolled quality tiers, world-prop salvaging, and base claim/storage + construction
// upgrade/deconstruct. Pure logic; runs standalone so RunHeadlessSelfTest() is GPU-free.
// Pooled MultiMeshInstance3D visuals only attach when a live host is present.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed record WorkbenchSelfTestResult(bool Ok, bool BillBookOk, bool QualityTiersOk, bool SalvageOk, bool BaseClaimStorageOk)
    {
        public int Stations => System.Enum.GetValues(typeof(WorkbenchStation)).Length;
        public string FormatSmokeLine() =>
            $"[Workbenches] SelfTest={(Ok ? "PASS" : "FAIL")} Stations={Stations} " +
            $"BillBookOk={BillBookOk} QualityTiersOk={QualityTiersOk} SalvageOk={SalvageOk} BaseClaimStorageOk={BaseClaimStorageOk}";
    }

    public sealed class GodotWorkbenchesAndSalvageSystem
    {
        private readonly List<CraftBill> _bills = new();
        private readonly List<ConstructionSite> _sites = new();
        public BaseClaim Claim { get; } = new() { Radius = 24f, Storage = new BaseStorageNetwork() };
        public BaseStorageNetwork Storage => Claim.Storage;
        public int ItemsCrafted { get; private set; }
        public QualityTier LastQuality { get; private set; } = QualityTier.Normal;

        private ZomberaMain _host;
        private MultiMeshInstance3D _benchVis;
        private MultiMeshInstance3D _crateVis;

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            Claim.Storage.ContainerIds.Add(1);
            Claim.Storage.ContainerIds.Add(2);
            // Seed the base with raw materials so live ticks have something to pull.
            Storage.Add("scrap", 40);
            Storage.Add("wood", 20);
            Storage.Add("fuel", 8);
            _sites.Add(new ConstructionSite());
            BuildVisuals();
        }

        // CraftBillBook: queue a bill on a station. Returns false for an unknown recipe/station mismatch.
        public bool AddCraftBill(WorkbenchStation station, string recipeId, int targetCount, BillMode mode)
        {
            if (!WorkbenchCatalog.Recipes.TryGetValue(recipeId, out var r) || r.Station != station) return false;
            _bills.Add(new CraftBill { Station = station, RecipeId = recipeId, Target = targetCount, Mode = mode });
            return true;
        }

        // Advance every active bill: pull inputs from base storage, roll quality by crafter skill, push the item.
        public void TickWorkbenchCrafting(float dt, float crafterSkill)
        {
            foreach (var b in _bills)
            {
                if (b.Done || !WorkbenchCatalog.Recipes.TryGetValue(b.RecipeId, out var r)) continue;
                if (BillSatisfied(b)) { b.Done = b.Mode != BillMode.DoForever; continue; }
                // Faster workers finish sooner; floor keeps low skill productive.
                b.Work += dt * (0.5f + crafterSkill / 100f);
                if (b.Work < r.WorkCost) continue;
                if (!Storage.TryPull(r.Inputs)) { b.Work = r.WorkCost; continue; } // stall until inputs arrive
                b.Work -= r.WorkCost;
                LastQuality = QualityEffects.Roll(crafterSkill);
                Storage.Add(r.OutputId, 1);
                b.Made++;
                ItemsCrafted++;
            }
        }

        private bool BillSatisfied(CraftBill b) => b.Mode switch
        {
            BillMode.DoXTimes => b.Made >= b.Target,
            BillMode.DoUntilYouHave => Storage.Count(WorkbenchCatalog.Recipes[b.RecipeId].OutputId) >= b.Target,
            _ => false,
        };

        // Salvage a world prop with a given tool tier (0..2); yields go straight into base storage.
        public IReadOnlyDictionary<string, int> SalvageWorldProp(SalvageProp prop, int toolTier)
        {
            var bonus = 1 + Mathf.Max(0, toolTier);
            var yields = prop switch
            {
                SalvageProp.WreckedCar => Yield(("scrap", 8 * bonus), ("electronics", 2 * bonus), ("fuel", 3)),
                SalvageProp.ScrapPile => Yield(("scrap", 5 * bonus)),
                SalvageProp.WoodenCrate => Yield(("wood", 4 * bonus), ("scrap", 1)),
                SalvageProp.BrokenAppliance => Yield(("scrap", 3 * bonus), ("electronics", 1 * bonus)),
                _ => Yield(),
            };
            foreach (var kv in yields) Storage.Add(kv.Key, kv.Value);
            return yields;
        }

        private static Dictionary<string, int> Yield(params (string, int)[] items)
        {
            var d = new Dictionary<string, int>();
            foreach (var (id, n) in items) d[id] = n;
            return d;
        }

        // Upgrade a site one step up the material ladder, consuming materials from storage.
        public bool UpgradeStructureSite(int siteIndex)
        {
            if (siteIndex < 0 || siteIndex >= _sites.Count) return false;
            var s = _sites[siteIndex];
            var cost = ConstructionSite.UpgradeCost(s.Tier);
            if (cost is not int c || Storage.Count("scrap") < c) return false;
            Storage.Add("scrap", -c);
            s.Invested += c;
            s.Tier = (ConMaterial)((int)s.Tier + 1);
            return true;
        }

        // Deconstruct a site, refunding 60% of invested materials back into storage as scrap.
        public int DeconstructSite(int siteIndex)
        {
            if (siteIndex < 0 || siteIndex >= _sites.Count) return 0;
            var s = _sites[siteIndex];
            var refund = (int)(s.Invested * 0.6f);
            Storage.Add("scrap", refund);
            _sites.RemoveAt(siteIndex);
            return refund;
        }

        public void Tick(float dt)
        {
            // Idle live crafting at a modest default crafter skill so bills progress in play.
            if (_bills.Count > 0) TickWorkbenchCrafting(dt, 45f);
        }

        private void BuildVisuals()
        {
            if (_host == null) return;
            var bench = new Color(0.35f, 0.25f, 0.15f);
            var crate = new Color(0.45f, 0.40f, 0.30f);
            GodotCompanionVisuals.CreateColoredPipMultiMesh(_host, "G52_Benches", 5, 0.5f, bench, true, out _benchVis);
            GodotCompanionVisuals.CreateColoredPipMultiMesh(_host, "G52_Crates", 4, 0.4f, crate, true, out _crateVis);
            if (_benchVis != null) _benchVis.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            if (_crateVis != null) _crateVis.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }

        public WorkbenchSelfTestResult RunHeadlessSelfTest()
        {
            var sim = new GodotWorkbenchesAndSalvageSystem();
            sim.Initialize(null);

            // 1) DoUntilYouHave pulls from base storage and stops exactly at the target count.
            sim.AddCraftBill(WorkbenchStation.AmmoPress, "9mm_ammo", 3, BillMode.DoUntilYouHave);
            for (var i = 0; i < 400; i++) sim.TickWorkbenchCrafting(0.1f, 90f);
            var count = sim.Storage.Count("9mm_ammo");
            var billBookOk = count == 3 && sim.Storage.Count("scrap") == 40 - 3 * 2;

            // 2) High crafter skill rolls a higher quality tier (stat multiplier > 1.0).
            var hi = QualityEffects.Roll(90f);
            var lo = QualityEffects.Roll(5f);
            var qualityOk = QualityEffects.Multiplier(hi) > 1.0f && QualityEffects.Multiplier(lo) < 1.0f && sim.LastQuality == hi;

            // 3) Salvaging a world prop yields scrap + components.
            var salv = sim.SalvageWorldProp(SalvageProp.WreckedCar, 1);
            var salvageOk = salv.TryGetValue("scrap", out var sc) && sc > 0 && salv.TryGetValue("electronics", out var el) && el > 0;

            // 4) Base-claim storage upgrade + deconstruct refund (60% of invested).
            var scrapBefore = sim.Storage.Count("scrap");
            var upgraded = sim.UpgradeStructureSite(0) && sim._sites[0].Tier == ConMaterial.ReinforcedWood;
            var refund = sim.DeconstructSite(0);
            var claimOk = upgraded && refund == (int)(10 * 0.6f) && sim.Storage.Count("scrap") == scrapBefore - 10 + refund
                          && sim.Claim.Storage.ContainerIds.Count == 2;

            var ok = billBookOk && qualityOk && salvageOk && claimOk;
            return new WorkbenchSelfTestResult(ok, billBookOk, qualityOk, salvageOk, claimOk);
        }
    }
}
