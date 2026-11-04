// C2c test kit: a real JobBoard + real Inventory ItemStoreSet + StationRegistry, plus a fake worker.
// Kept separate from CraftBoardHandlerTests so the fixtures stay under the 500-line file limit.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    internal sealed class FakeBoardWorker : IJobWorker
    {
        private readonly Dictionary<string, int> _levels = new Dictionary<string, int>(StringComparer.Ordinal);

        public FakeBoardWorker(long workerId, string saveKey)
        {
            WorkerId = workerId;
            SaveKey = saveKey;
        }

        public long WorkerId { get; }

        public string SaveKey { get; }

        public JobVec2 Position { get; set; }

        public bool IsPlayerLeader { get; set; }

        public bool IsHeldForCombat { get; set; }

        public bool EligibleNow { get; set; } = true;

        public bool IsAtWorkPoint { get; set; }

        public bool IsSleeping { get; set; }

        public bool IsInBed { get; set; }

        public float BodyWorkMultiplier => 1f;

        public FakeBoardWorker WithLevel(string skillKey, int level)
        {
            _levels[skillKey] = level;
            return this;
        }

        public int LevelOf(string skillKey)
        {
            int level;
            return !string.IsNullOrEmpty(skillKey) && _levels.TryGetValue(skillKey, out level) ? level : 0;
        }

        public bool CanUseColumn(string columnId) => true;
    }

    internal sealed class CraftBoardFixture
    {
        public const string BandageRecipe = "recipe_bandage";
        public const string PlankRecipe = "recipe_plank";
        public const string GearRecipe = "recipe_gear";
        public const string RelicRecipe = "recipe_relic";
        public const string StewRecipe = "recipe_stew";
        public const string BeamRecipe = "recipe_beam";
        public const string MechanicsRecipe = "recipe_mech_gear";
        public const string RepairRecipe = "recipe_repair_blade";

        private readonly ItemCatalog _items;
        private readonly ItemInstanceIdAllocator _ids;

        public CraftBoardFixture()
        {
            List<string> errors;
            Catalog = RecipeCatalog.Parse(CatalogTestData.Catalog(
                CatalogTestData.Recipe(
                    id: BandageRecipe,
                    inputs: "[{\"tag\":\"cloth\",\"qty\":2}]",
                    outputs: "[{\"defId\":\"med_bandage\",\"qty\":1}]",
                    workMinutes: "8",
                    qualityMode: "None",
                    extra: ",\"xpBase\":5,\"noiseRadius\":4"),
                CatalogTestData.Recipe(
                    id: PlankRecipe,
                    displayName: "Plank",
                    category: "Supplies",
                    inputs: "[{\"defId\":\"wood\",\"qty\":2}]",
                    outputs: "[{\"defId\":\"plank\",\"qty\":1}]",
                    workMinutes: "10",
                    qualityMode: "None",
                    extra: ",\"xpBase\":5"),
                CatalogTestData.Recipe(
                    id: GearRecipe,
                    displayName: "Gear",
                    category: "Supplies",
                    inputs: "[{\"defId\":\"wood\",\"qty\":1}]",
                    outputs: "[{\"defId\":\"gear\",\"qty\":1}]",
                    stationType: "workbench",
                    stationTier: 2,
                    workMinutes: "5",
                    qualityMode: "None"),
                CatalogTestData.Recipe(
                    id: RelicRecipe,
                    displayName: "Relic",
                    category: "Supplies",
                    inputs: "[{\"defId\":\"wood\",\"qty\":1}]",
                    outputs: "[{\"defId\":\"relic\",\"qty\":1}]",
                    workMinutes: "5",
                    minLevel: "10",
                    qualityMode: "None"),
                CatalogTestData.Recipe(
                    id: StewRecipe,
                    displayName: "Stew",
                    category: "Food",
                    inputs: "[{\"tag\":\"meat\",\"qty\":1}]",
                    outputs: "[{\"defId\":\"food_stew\",\"qty\":1}]",
                    stationType: "campfire",
                    stationTier: 1,
                    workMinutes: "6",
                    qualityMode: "None",
                    skillKey: "cooking"),
                CatalogTestData.Recipe(
                    id: MechanicsRecipe,
                    displayName: "Mechanics Gear",
                    category: "Supplies",
                    inputs: "[{\"defId\":\"wood\",\"qty\":1}]",
                    outputs: "[{\"defId\":\"gear\",\"qty\":1}]",
                    workMinutes: "5",
                    minLevel: "10",
                    qualityMode: "None",
                    skillKey: "mechanics",
                    extra: ",\"xpBase\":5"),
                CatalogTestData.Recipe(
                    id: BeamRecipe,
                    displayName: "Beam",
                    category: "Supplies",
                    inputs: "[{\"defId\":\"wood\",\"qty\":5}]",
                    outputs: "[{\"defId\":\"beam\",\"qty\":1}]",
                    workMinutes: "8",
                    qualityMode: "None",
                    extra: ",\"xpBase\":5"),
                CatalogTestData.Recipe(
                    id: RepairRecipe,
                    displayName: "Repair Blade",
                    category: "Misc",
                    inputs: "[{\"tag\":\"blade\",\"qty\":1},{\"tag\":\"scrap\",\"qty\":1}]",
                    outputs: "[]",
                    workMinutes: "5",
                    qualityMode: "None",
                    extra: ",\"xpBase\":5,\"repairOf\":[\"blade\"]")),
                out errors);
            Assert.That(errors, Is.Empty, "test catalog must parse");

            _items = BuildItemCatalog();
            _ids = new ItemInstanceIdAllocator();
            Bag = new ItemContainer(
                "bag", ItemOwner.Player, new WeightCapacity(() => 100f), _ids, _items);
            Stores = new InventoryCraftStores(new ItemStoreSet(new IItemStore[] { Bag }));
            Stations = new StationRegistry();
            Board = new JobBoard();
            Ledger = new BillLedger();
            Book = new CraftBillBook(Catalog, Ledger, Stations, Board);
            Craft = new CraftBoardHandler(
                CraftBillBook.CraftTypeId, Book, Stores, null, new FixedRandomSource(0.5f));
            Cook = new CraftBoardHandler(
                CraftBillBook.CookTypeId, Book, Stores, null, new FixedRandomSource(0.5f));
            Board.RegisterHandler(CraftBillBook.CraftTypeId, Craft);
            Board.RegisterHandler(CraftBillBook.CookTypeId, Cook);
        }

        public RecipeCatalog Catalog { get; }

        public ItemContainer Bag { get; }

        public InventoryCraftStores Stores { get; }

        public StationRegistry Stations { get; }

        public JobBoard Board { get; }

        public BillLedger Ledger { get; }

        public CraftBillBook Book { get; }

        public CraftBoardHandler Craft { get; }

        public CraftBoardHandler Cook { get; }

        public static JobPolicyContext Context => new JobPolicyContext { Hour = 12f };

        public FakeBoardWorker NewWorker(JobBoard board, long id, string saveKey, int level)
        {
            var worker = new FakeBoardWorker(id, saveKey) { Position = JobVec2.Zero };
            worker.WithLevel("crafting", level);
            var profile = board.Profiles.GetOrCreate(id, saveKey);
            profile.SetByPlayer(JobColumns.CraftIndex, 2);
            profile.SetByPlayer(JobColumns.CookIndex, 2);
            board.NotifyProfileChanged(id);
            return worker;
        }

        public FakeBoardWorker NewWorker(long id, string saveKey, int level)
        {
            return NewWorker(Board, id, saveKey, level);
        }

        public void Seed(string defId, int qty, ItemQuality quality = ItemQuality.Common)
        {
            Assert.That(
                Bag.TryAdd(new ItemStackKey(defId, (byte)quality, 0L), qty),
                Is.True,
                "fixture seed failed: " + defId + " x" + qty);
        }

        public int Count(string defId) => Bag.Count(defId);

        /// <summary>Reduces a seeded instance's condition through Inventory's own wear API (tests cannot set it).</summary>
        public void Damage(string defId, int uses)
        {
            ItemDef def;
            Assert.That(_items.TryGet(defId, out def), Is.True, "unknown item def: " + defId);
            for (var i = 0; i < Bag.Contents.Count; i++)
            {
                if (Bag.Contents[i].DefId == defId)
                {
                    ItemDurability.ApplyWear(Bag.Contents[i], def, uses);
                    return;
                }
            }

            Assert.Fail("no seeded instance: " + defId);
        }

        public CraftBill AddBill(string recipeId, string stationId, CraftBillMode mode, int count)
        {
            var bill = Book.AddBill(recipeId, stationId, mode, count);
            Assert.That(bill, Is.Not.Null, "AddBill failed");
            return bill;
        }

        public JobId IdOf(CraftBill bill)
        {
            JobId id;
            Assert.That(Book.TryGetJobId(bill.BillId, out id), Is.True, "bill has no job id");
            return id;
        }

        public bool TryView(CraftBill bill, out JobView view)
        {
            JobId id;
            if (Book.TryGetJobId(bill.BillId, out id) && Board.TryGetJob(id, out view))
            {
                return true;
            }

            view = default;
            return false;
        }

        public bool Claim(JobBoard board, FakeBoardWorker worker)
        {
            JobClaim claim;
            if (!board.TryClaimNext(worker, Context, out claim))
            {
                return false;
            }

            worker.IsAtWorkPoint = true;
            return true;
        }

        public bool Claim(FakeBoardWorker worker) => Claim(Board, worker);

        public void Advance(JobBoard board, FakeBoardWorker worker, float gameMinutes)
        {
            board.AdvanceWork(gameMinutes, new List<IJobWorker> { worker });
        }

        public void Advance(FakeBoardWorker worker, float gameMinutes)
        {
            Advance(Board, worker, gameMinutes);
        }

        public List<(long WorkerId, string SkillKey, float Xp)> Awards()
        {
            var awards = new List<(long WorkerId, string SkillKey, float Xp)>();
            Board.XpAwarded += (workerId, skillKey, xp) => awards.Add((workerId, skillKey, xp));
            return awards;
        }

        public JobSaveEntry SaveEntryFor(JobBoardSaveData data, JobId id)
        {
            for (var i = 0; i < data.jobs.Count; i++)
            {
                if (data.jobs[i].id == id.Value)
                {
                    return data.jobs[i];
                }
            }

            Assert.Fail("no save entry for job " + id.Value);
            return null;
        }

        private static ItemCatalog BuildItemCatalog()
        {
            var defs = new List<ItemDef>
            {
                Def("cloth", ItemCategory.Material, new[] { "cloth" }),
                Def("wood", ItemCategory.Material, new[] { "wood" }),
                Def("meat", ItemCategory.Material, new[] { "meat" }),
                Def("med_bandage", ItemCategory.Medical, Array.Empty<string>()),
                Def("plank", ItemCategory.Material, Array.Empty<string>()),
                Def("gear", ItemCategory.Material, Array.Empty<string>()),
                Def("relic", ItemCategory.Material, Array.Empty<string>()),
                Def("food_stew", ItemCategory.Food, Array.Empty<string>()),
                Def("beam", ItemCategory.Material, Array.Empty<string>()),
                Def("weapon_katana", ItemCategory.Weapon, new[] { "blade" }, 100),
                Def("mat_scrap_metal", ItemCategory.Material, new[] { "scrap" })            };
            return new ItemCatalog(defs);
        }

        private static ItemDef Def(string id, ItemCategory category, string[] tags, int maxDurability = 0)
        {
            return new ItemDef(
                id, id, category, tags, 0.1f, 0.1f, true, 20,
                maxDurability, 0, 1, "", "", 0f, EquipSlotHint.None);
        }
    }
}
