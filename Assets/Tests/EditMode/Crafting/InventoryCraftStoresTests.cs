// C2a: Crafting consumes a real Inventory ItemStoreSet through InventoryCraftStores.
// No UnityEngine types; the same file runs in the offline NUnitLite host and Unity EditMode.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Inventory;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class InventoryCraftStoresTests
    {
        private const string Scrap = "mat_scrap_metal";
        private const string Cloth = "cloth";
        private const string Bandage = "med_bandage";
        private const string BandageRecipeId = "recipe_med_bandage";

        private const string MedBandageJson =
            @"{
                ""version"": 1,
                ""recipes"": [
                    {
                        ""id"": ""recipe_med_bandage"",
                        ""displayName"": ""Bandage"",
                        ""category"": ""Medical"",
                        ""inputs"": [{ ""tag"": ""cloth"", ""qty"": 2 }],
                        ""tools"": [],
                        ""station"": { ""typeId"": ""none"", ""minTier"": 1 },
                        ""workMinutes"": 8,
                        ""minLevel"": 0,
                        ""outputs"": [{ ""defId"": ""med_bandage"", ""qty"": 1 }],
                        ""qualityMode"": ""Rolled"",
                        ""discovery"": ""Starter""
                    }
                ]
            }";

        private ItemCatalog _catalog;
        private ItemInstanceIdAllocator _ids;
        private ItemContainer _bag;
        private ItemContainer _nearby;
        private ItemStoreSet _set;
        private InventoryCraftStores _stores;

        [SetUp]
        public void SetUp()
        {
            _catalog = BuildCatalog();
            _ids = new ItemInstanceIdAllocator();
            _bag = NewBag("bag", 100f);
            _nearby = NewBag("nearby", 100f);
            _set = new ItemStoreSet(new IItemStore[] { _bag, _nearby });
            _stores = new InventoryCraftStores(_set);
        }

        [Test]
        public void TryTakeAllByDefIdSpansStoresBagFirst()
        {
            Add(_bag, Scrap, 1, ItemQuality.Poor);
            Add(_nearby, Scrap, 2, ItemQuality.Good);
            var bagInstance = _bag.Contents[0];

            var lines = new[] { IngredientLine.FromDef(Scrap, 2) };
            Assert.That(_stores.CanTakeAll(lines), Is.True);

            var taken = new List<TakenItem>();
            Assert.That(_stores.TryTakeAll(lines, taken), Is.True);

            Assert.That(_bag.Count(Scrap), Is.EqualTo(0));
            Assert.That(_nearby.Count(Scrap), Is.EqualTo(1));
            Assert.That(taken.Count, Is.EqualTo(2));
            Assert.That(taken[0].DefId, Is.EqualTo(Scrap));
            Assert.That(taken[0].Qty, Is.EqualTo(1));
            Assert.That(taken[0].QualityTier, Is.EqualTo(0));
            Assert.That(taken[1].QualityTier, Is.EqualTo(2));
            Assert.That(_stores.LastTaken.Count, Is.EqualTo(2));
            Assert.That(ReferenceEquals(_stores.LastTaken[0], bagInstance), Is.True);
        }

        [Test]
        public void TryTakeAllByTagSpansStoresBagFirst()
        {
            Add(_bag, Cloth, 1, ItemQuality.Poor);
            Add(_nearby, Cloth, 2, ItemQuality.Good);

            var taken = new List<TakenItem>();
            Assert.That(_stores.TryTakeAll(
                new[] { IngredientLine.FromTag("cloth", 2) },
                taken), Is.True);

            Assert.That(_bag.Count(Cloth), Is.EqualTo(0));
            Assert.That(_nearby.Count(Cloth), Is.EqualTo(1));
            Assert.That(taken.Count, Is.EqualTo(2));
            Assert.That(taken[0].QualityTier, Is.EqualTo(0));
            Assert.That(taken[1].QualityTier, Is.EqualTo(2));
        }

        [Test]
        public void CanTakeAllSumsBothStoresForDefAndTag()
        {
            Add(_bag, Cloth, 1);
            Add(_nearby, Cloth, 2);

            Assert.That(_stores.CanTakeAll(new[] { IngredientLine.FromDef(Cloth, 3) }), Is.True);
            Assert.That(_stores.CanTakeAll(new[] { IngredientLine.FromDef(Cloth, 4) }), Is.False);
            Assert.That(_stores.CanTakeAll(new[] { IngredientLine.FromTag("cloth", 3) }), Is.True);
            Assert.That(_stores.Count(Cloth), Is.EqualTo(3));
            Assert.That(_stores.CountTag("cloth"), Is.EqualTo(3));
        }

        [Test]
        public void InsufficientTakeLeavesBothContainersUnchanged()
        {
            Add(_bag, Scrap, 1);
            Add(_nearby, Cloth, 1);
            var bagBefore = Snapshot(_bag);
            var nearbyBefore = Snapshot(_nearby);

            var lines = new[]
            {
                IngredientLine.FromDef(Scrap, 1),
                IngredientLine.FromTag("cloth", 2)
            };

            Assert.That(_stores.CanTakeAll(lines), Is.False);
            var taken = new List<TakenItem>();
            Assert.That(_stores.TryTakeAll(lines, taken), Is.False);

            Assert.That(Snapshot(_bag), Is.EqualTo(bagBefore));
            Assert.That(Snapshot(_nearby), Is.EqualTo(nearbyBefore));
            Assert.That(_bag.Count(Scrap), Is.EqualTo(1));
            Assert.That(_nearby.CountTag("cloth"), Is.EqualTo(1));
            Assert.That(taken.Count, Is.EqualTo(0));
            Assert.That(_stores.LastTaken.Count, Is.EqualTo(0));
        }

        [Test]
        public void OverlapAwareCanTakeAllMatchesTryTakeAll()
        {
            Add(_bag, Scrap, 2);
            var bagBefore = Snapshot(_bag);
            var nearbyBefore = Snapshot(_nearby);
            var taken = new List<TakenItem>();
            var tooMany = new[] { IngredientLine.FromDef(Scrap, 1), IngredientLine.FromTag("scrap", 2) };
            Assert.That(_stores.CanTakeAll(tooMany), Is.False);
            Assert.That(_stores.TryTakeAll(tooMany, taken), Is.False);
            Assert.That(Snapshot(_bag), Is.EqualTo(bagBefore));
            Assert.That(Snapshot(_nearby), Is.EqualTo(nearbyBefore));
            Assert.That(taken.Count, Is.EqualTo(0));
            var fits = new[] { IngredientLine.FromDef(Scrap, 1), IngredientLine.FromTag("scrap", 1) };
            Assert.That(_stores.CanTakeAll(fits), Is.True);
            Assert.That(_stores.TryTakeAll(fits, taken), Is.True);
            Assert.That(taken.Count, Is.EqualTo(2));
            Assert.That(_bag.Count(Scrap), Is.EqualTo(0));
        }

        [Test]
        public void SeededRandomRequestsAgreeWithAtomicTakeOnAFreshCopy()
        {
            var random = new Random(20261028);
            for (var iteration = 0; iteration < 20; iteration++)
            {
                var lines = RandomLines(random);
                var bag = NewBag("bag", 100f);
                var nearby = NewBag("nearby", 100f);
                AddRandom(bag, random, Scrap, Cloth, Bandage);
                AddRandom(nearby, random, Scrap, Cloth);
                var stores = new InventoryCraftStores(new ItemStoreSet(new IItemStore[] { bag, nearby }));
                var before = Snapshot(bag) + Snapshot(nearby);
                var taken = new List<TakenItem>();
                var canTake = stores.CanTakeAll(lines);
                var didTake = stores.TryTakeAll(lines, taken);
                Assert.That(canTake, Is.EqualTo(didTake), "dry run disagreed with take #" + iteration);
                if (!didTake)
                {
                    Assert.That(Snapshot(bag) + Snapshot(nearby), Is.EqualTo(before), "failed take mutated #" + iteration);
                    Assert.That(taken.Count, Is.EqualTo(0));
                }
            }
        }

        [Test]
        public void TakenItemQualityTierMapsAllFiveQualities()
        {
            Add(_bag, Scrap, 1, ItemQuality.Poor);
            Add(_bag, Scrap, 1, ItemQuality.Common);
            Add(_bag, Scrap, 1, ItemQuality.Good);
            Add(_bag, Scrap, 1, ItemQuality.Excellent);
            Add(_bag, Scrap, 1, ItemQuality.Masterwork);

            var taken = new List<TakenItem>();
            Assert.That(_stores.TryTakeAll(
                new[] { IngredientLine.FromTag("scrap", 5) },
                taken), Is.True);

            Assert.That(taken.Count, Is.EqualTo(5));
            for (var i = 0; i < 5; i++)
            {
                Assert.That(taken[i].QualityTier, Is.EqualTo(i));
                Assert.That((int)_stores.LastTaken[i].Quality, Is.EqualTo(i));
            }
        }

        [TestCase(0, ItemQuality.Poor)]
        [TestCase(1, ItemQuality.Common)]
        [TestCase(2, ItemQuality.Good)]
        [TestCase(3, ItemQuality.Excellent)]
        [TestCase(4, ItemQuality.Masterwork)]
        public void TryAddQualityRoundtrip(int tier, ItemQuality expected)
        {
            Assert.That(_stores.TryAdd(Bandage, 1, tier), Is.True);
            Assert.That(_bag.Count(Bandage), Is.EqualTo(1));
            Assert.That(_bag.Contents[0].Quality, Is.EqualTo(expected));
        }

        [TestCase(-1)]
        [TestCase(5)]
        public void TryAddRejectsInvalidTier(int tier)
        {
            Assert.That(_stores.TryAdd(Bandage, 1, tier), Is.False);
            Assert.That(_bag.Count(Bandage), Is.EqualTo(0));
            Assert.That(_nearby.Count(Bandage), Is.EqualTo(0));
        }

        [Test]
        public void TryAddFallsThroughToNearbyWhenBagIsFull()
        {
            var bag = NewBag("small_bag", 1f);
            var nearby = NewBag("nearby_bag", 10f);
            Add(bag, Scrap, 1);
            var stores = new InventoryCraftStores(new ItemStoreSet(new IItemStore[] { bag, nearby }));

            Assert.That(stores.TryAdd(Bandage, 1, 2), Is.True);
            Assert.That(bag.Count(Bandage), Is.EqualTo(0));
            Assert.That(nearby.Count(Bandage), Is.EqualTo(1));
            Assert.That(nearby.Contents[0].Quality, Is.EqualTo(ItemQuality.Good));
        }

        [Test]
        public void TryAddNowhereReturnsFalseAndChangesNothing()
        {
            var bag = NewBag("tiny_bag", 0.5f);
            var nearby = NewBag("tiny_nearby", 0.5f);
            var stores = new InventoryCraftStores(new ItemStoreSet(new IItemStore[] { bag, nearby }));
            var bagBefore = Snapshot(bag);
            var nearbyBefore = Snapshot(nearby);

            Assert.That(stores.TryAdd(Scrap, 1, 1), Is.False);
            Assert.That(Snapshot(bag), Is.EqualTo(bagBefore));
            Assert.That(Snapshot(nearby), Is.EqualTo(nearbyBefore));
            Assert.That(bag.Count(Scrap), Is.EqualTo(0));
            Assert.That(nearby.Count(Scrap), Is.EqualTo(0));
        }

        [Test]
        public void CountAndCountTagDelegateToTheSet()
        {
            Add(_bag, Cloth, 2);
            Add(_nearby, Scrap, 3);

            Assert.That(_stores.Count(Cloth), Is.EqualTo(2));
            Assert.That(_stores.Count(Scrap), Is.EqualTo(3));
            Assert.That(_stores.CountTag("cloth"), Is.EqualTo(2));
            Assert.That(_stores.CountTag("scrap"), Is.EqualTo(3));
            Assert.That(_stores.CountTag("missing"), Is.EqualTo(0));
        }

        [Test]
        public void RebindSwitchesStoresAndClearsLastTaken()
        {
            Add(_bag, Scrap, 1);
            Assert.That(_stores.TryTakeAll(
                new[] { IngredientLine.FromDef(Scrap, 1) },
                new List<TakenItem>()), Is.True);
            Assert.That(_stores.LastTaken.Count, Is.EqualTo(1));

            var replacement = NewBag("replacement", 10f);
            Add(replacement, Cloth, 2);
            _stores.Rebind(new ItemStoreSet(new IItemStore[] { replacement }));

            Assert.That(_stores.LastTaken.Count, Is.EqualTo(0));
            Assert.That(_stores.Count(Cloth), Is.EqualTo(2));
            Assert.That(_stores.Count(Scrap), Is.EqualTo(0));
        }

        [Test]
        public void EmptyOrNullInputListSucceedsAndTakesNothing()
        {
            Assert.That(_stores.TryTakeAll(null, new List<TakenItem>()), Is.True);
            Assert.That(_stores.TryTakeAll(Array.Empty<IngredientLine>(), new List<TakenItem>()), Is.True);
            Assert.That(_stores.CanTakeAll(Array.Empty<IngredientLine>()), Is.True);
            Assert.That(_stores.LastTaken.Count, Is.EqualTo(0));
        }

        [Test]
        public void FailedTakeClearsLastTakenFromThePreviousSuccess()
        {
            Add(_bag, Scrap, 1);
            Assert.That(_stores.TryTakeAll(
                new[] { IngredientLine.FromDef(Scrap, 1) },
                new List<TakenItem>()), Is.True);
            Assert.That(_stores.LastTaken.Count, Is.EqualTo(1));

            Assert.That(_stores.TryTakeAll(
                new[] { IngredientLine.FromDef(Scrap, 1) },
                new List<TakenItem>()), Is.False);
            Assert.That(_stores.LastTaken.Count, Is.EqualTo(0));
        }

        [Test]
        public void EndToEndCraftConsumesInputsAndWritesTheRolledTier()
        {
            Add(_bag, Cloth, 2, ItemQuality.Common);
            Add(_nearby, Cloth, 1, ItemQuality.Common);
            var handler = NewHandler();
            var bill = NewBill();

            CraftBlockReason reason;
            Assert.That(handler.CanStart(bill, 1f, new StationRegistry(), _stores, null, out reason), Is.True);

            var progress = 0f;
            var completions = new CraftCompletion[2];
            var random = new ScriptedRandomSource(0.5f);
            var completed = handler.Tick(
                bill, ref progress, 8f, 1f, new StationRegistry(), _stores, null, random, completions);

            Assert.That(completed, Is.EqualTo(1));
            Assert.That(random.DrawCount, Is.EqualTo(1));
            Assert.That(completions[0].QualityTier, Is.EqualTo(0));
            Assert.That(_bag.Count(Cloth), Is.EqualTo(0));
            Assert.That(_nearby.Count(Cloth), Is.EqualTo(1));
            Assert.That(_bag.Count(Bandage), Is.EqualTo(1));

            var bandage = Find(_bag, Bandage);
            Assert.That(bandage.Quality, Is.EqualTo(ItemQuality.Poor));
            Assert.That((int)bandage.Quality, Is.EqualTo(completions[0].QualityTier));
            Assert.That(handler.Ledger.HasHeld(bill.BillId), Is.False);
        }

        [Test]
        public void EndToEndCancelAtFivePercentRefundsEverythingIntoTheBag()
        {
            Add(_bag, Cloth, 2, ItemQuality.Common);
            var handler = NewHandler();
            var bill = NewBill();

            var progress = 0f;
            var completions = new CraftCompletion[1];
            var completed = handler.Tick(
                bill, ref progress, 0.4f, 1f, new StationRegistry(), _stores, null,
                new ScriptedRandomSource(0.5f), completions);

            Assert.That(completed, Is.EqualTo(0));
            Assert.That(progress, Is.EqualTo(0.4f).Within(1e-5f));
            Assert.That(_bag.Count(Cloth), Is.EqualTo(0));
            Assert.That(handler.Ledger.HasHeld(bill.BillId), Is.True);

            var refund = handler.Cancel(bill, 0.05f, _stores);

            Assert.That(refund.Count, Is.EqualTo(1));
            Assert.That(refund[0].DefId, Is.EqualTo(Cloth));
            Assert.That(refund[0].Qty, Is.EqualTo(2));
            Assert.That(_bag.Count(Cloth), Is.EqualTo(2));
            Assert.That(_nearby.Count(Cloth), Is.EqualTo(0));
            Assert.That(_bag.Count(Bandage), Is.EqualTo(0));
            Assert.That(handler.Ledger.HasHeld(bill.BillId), Is.False);
        }

        private CraftJobHandler NewHandler()
        {
            List<string> errors;
            var recipes = RecipeCatalog.Parse(MedBandageJson, out errors);
            Assert.That(errors, Is.Empty);
            Assert.That(recipes.Count, Is.EqualTo(1));
            return new CraftJobHandler(recipes, new BillLedger(), new RepeatCraftFalloff());
        }

        private static CraftBill NewBill()
        {
            return new CraftBill
            {
                BillId = "bill_med_bandage",
                RecipeId = BandageRecipeId,
                Mode = CraftBillMode.Count,
                Count = 1
            };
        }

        private static IngredientLine[] RandomLines(Random random)
        {
            var lines = new IngredientLine[random.Next(0, 4)];
            for (var i = 0; i < lines.Length; i++)
            {
                var qty = random.Next(1, 4);
                var pick = random.Next(0, 5);
                lines[i] = pick == 0 ? IngredientLine.FromTag("scrap", qty)
                    : pick == 1 ? IngredientLine.FromTag("cloth", qty)
                    : IngredientLine.FromDef(pick == 2 ? Scrap : pick == 3 ? Cloth : Bandage, qty);
            }

            return lines;
        }

        private static void AddRandom(ItemContainer container, Random random, params string[] defIds)
        {
            for (var i = 0; i < defIds.Length; i++)
            {
                var qty = random.Next(0, 4);
                if (qty > 0)
                {
                    Add(container, defIds[i], qty);
                }
            }
        }

        private static ItemCatalog BuildCatalog()
        {
            var defs = new List<ItemDef>
            {
                Def(Scrap, ItemCategory.Material, new[] { "scrap" }, 1f, 1f),
                Def(Cloth, ItemCategory.Material, new[] { "cloth" }, 0.5f, 0.5f),
                Def(Bandage, ItemCategory.Medical, Array.Empty<string>(), 0.1f, 0.1f, 10)
            };
            return new ItemCatalog(defs);
        }

        private static ItemDef Def(
            string id,
            ItemCategory category,
            string[] tags,
            float weightKg,
            float volumeL,
            int maxStack = 20)
        {
            return new ItemDef(
                id, id, category, tags, weightKg, volumeL, true, maxStack,
                0, 0, 1, "", "", 0f, EquipSlotHint.None);
        }

        private ItemContainer NewBag(string id, float maxWeightKg)
        {
            return new ItemContainer(
                id,
                ItemOwner.Player,
                new WeightCapacity(() => maxWeightKg),
                _ids,
                _catalog);
        }

        private static void Add(
            ItemContainer container,
            string defId,
            int qty,
            ItemQuality quality = ItemQuality.Common)
        {
            Assert.That(
                container.TryAdd(new ItemStackKey(defId, (byte)quality, 0L), qty),
                Is.True,
                "fixture add failed: " + defId + " x" + qty);
        }

        private static ItemInstance Find(ItemContainer container, string defId)
        {
            var contents = container.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (string.Equals(contents[i].DefId, defId, StringComparison.Ordinal))
                {
                    return contents[i];
                }
            }

            Assert.Fail("expected item not found: " + defId);
            return null;
        }

        private static string Snapshot(ItemContainer container)
        {
            var builder = new StringBuilder();
            builder.Append("v=").Append(container.Version).Append(';');
            var contents = container.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                builder.Append(item.InstanceId).Append('|')
                    .Append(item.DefId).Append('|')
                    .Append(item.Quantity).Append('|')
                    .Append((int)item.Quality).Append('|')
                    .Append(item.Condition.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                    .Append(item.MaxCondition.ToString("R", CultureInfo.InvariantCulture)).Append(';');
            }

            return builder.ToString();
        }
    }
}
