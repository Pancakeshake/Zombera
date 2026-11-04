// Offline-only C3 JSON proof. Unity's test assembly targets .NET Framework 4.6.1 and has no
// System.Text.Json, so the IncludeFields value roundtrip and the serialized save roundtrip live here.
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;
using Zombera.Core;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class OfflineSaveJsonTests
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            IncludeFields = true
        };

        [Test]
        public void CraftingWorldState_SystemTextJsonRoundtripKeepsValue()
        {
            var state = new CraftingWorldState
            {
                nextOwnerId = 42L,
                knownRecipes = new List<string> { "med_bandage", "weapon_spear" }
            };
            state.bills.Bills.Add(new CraftBill
            {
                BillId = "bill:41",
                OwnerId = 41L,
                RecipeId = "med_bandage",
                StationId = "",
                JobType = "craft",
                Mode = CraftBillMode.Count,
                Count = 3,
                Done = 1,
                ProgressMinutes = 4.5f,
                PositionX = 12.5f,
                PositionZ = -3.25f,
                Closed = false
            });
            state.bills.Ledger.Add(new HeldBillState
            {
                BillId = "bill:41",
                Items = new List<TakenItem> { TakenItem.Create("mat_cloth", 2, 1) }
            });

            var copy = JsonSerializer.Deserialize<CraftingWorldState>(
                JsonSerializer.Serialize(state, Options), Options);

            Assert.That(copy, Is.Not.Null);
            Assert.That(copy.nextOwnerId, Is.EqualTo(42L));
            Assert.That(copy.knownRecipes, Is.EqualTo(new[] { "med_bandage", "weapon_spear" }));
            Assert.That(copy.bills.Bills, Has.Count.EqualTo(1));
            Assert.That(copy.bills.Bills[0].BillId, Is.EqualTo("bill:41"));
            Assert.That(copy.bills.Bills[0].ProgressMinutes, Is.EqualTo(4.5f));
            Assert.That(copy.bills.Bills[0].Mode, Is.EqualTo(CraftBillMode.Count));
            Assert.That(copy.bills.Ledger, Has.Count.EqualTo(1));
            Assert.That(copy.bills.Ledger[0].Items[0].DefId, Is.EqualTo("mat_cloth"));
            Assert.That(copy.bills.Ledger[0].Items[0].Qty, Is.EqualTo(2));
        }

        [Test]
        public void OldSaveWithoutVersionField_IsTreatedAsLegacy()
        {
            var old = JsonSerializer.Deserialize<CraftingSaveData>(
                "{\"queueEntries\":[]}", Options);

            Assert.That(old, Is.Not.Null);
            Assert.That(CraftingSaveData.CurrentVersion, Is.EqualTo(2));
            Assert.That(old.version, Is.EqualTo(0), "version must not have an initializer");
            Assert.That(old.version, Is.LessThan(CraftingSaveData.CurrentVersion));
            Assert.That(old.world, Is.Not.Null, "an absent world field keeps its initial value");
        }

        [Test]
        public void SerializedMidCraftSave_RebindsSameJobAndConsumesInputsOnce()
        {
            var fixtureOne = new CraftBoardFixture();
            var fixtureTwo = new CraftBoardFixture();
            var boardOne = new JobBoard();
            var worldOne = NewWorld(boardOne, fixtureOne.Catalog, fixtureOne.Stores);
            RegisterHandlers(boardOne, worldOne);
            fixtureOne.Seed("cloth", 4);

            var bill = worldOne.Bills.AddBill(
                CraftBoardFixture.BandageRecipe, "", CraftBillMode.Count, 1);
            var workerOne = fixtureOne.NewWorker(boardOne, 1L, "worker-1", 5);
            Assert.That(fixtureOne.Claim(boardOne, workerOne), Is.True);
            fixtureOne.Advance(boardOne, workerOne, 2f);

            JobId savedJobId;
            Assert.That(worldOne.Bills.TryGetJobId(bill.BillId, out savedJobId), Is.True);
            var json = JsonSerializer.Serialize(worldOne.Capture(), Options);
            var restored = JsonSerializer.Deserialize<CraftingWorldState>(json, Options);
            var boardState = boardOne.Capture();

            var boardTwo = new JobBoard();
            var worldTwo = NewWorld(boardTwo, fixtureTwo.Catalog, fixtureTwo.Stores);
            RegisterHandlers(boardTwo, worldTwo);
            boardTwo.Restore(boardState);
            worldTwo.Load(restored);
            worldTwo.Rebind();

            JobId reboundJobId;
            Assert.That(worldTwo.Bills.TryGetJobId(bill.BillId, out reboundJobId), Is.True);
            Assert.That(reboundJobId.Value, Is.EqualTo(savedJobId.Value));
            boardTwo.CancelUnclaimedOwners();
            Assert.That(boardTwo.TryGetJob(reboundJobId, out _), Is.True, "no AwaitingOwner left to cancel");

            fixtureTwo.Seed("cloth", 2);
            var workerTwo = fixtureTwo.NewWorker(boardTwo, 2L, "worker-2", 5);
            Assert.That(fixtureTwo.Claim(boardTwo, workerTwo), Is.True);
            fixtureTwo.Advance(boardTwo, workerTwo, 10f);

            Assert.That(fixtureTwo.Count("med_bandage"), Is.EqualTo(1));
            Assert.That(fixtureTwo.Count("cloth"), Is.EqualTo(2), "held inputs were not taken twice");
        }

        private static CraftingWorld NewWorld(
            JobBoard board,
            RecipeCatalog catalog,
            ICraftStores stores)
        {
            return new CraftingWorld(
                board,
                catalog,
                _ => stores,
                _ => null,
                new FixedRandomSource(0.5f));
        }

        private static void RegisterHandlers(JobBoard board, CraftingWorld world)
        {
            board.RegisterHandler(CraftBillBook.CraftTypeId, world.CraftHandler);
            board.RegisterHandler(CraftBillBook.CookTypeId, world.CookHandler);
        }
    }
}
