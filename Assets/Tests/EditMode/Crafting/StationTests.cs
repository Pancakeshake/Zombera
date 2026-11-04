// C4 station proof: tier gate -> SetTier, unregister/re-register around an open bill, one registry shared
// by two worlds with no orphan, a save/Rebind that keeps the station id, the pure lit tracker, and the
// nearest-station picker. No UnityEngine here: the offline NUnit host links this folder.
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class StationTests
    {
        [Test]
        public void TierGateThroughCanStart_ThenSetTierLetsTheWaitingBillStart()
        {
            var fixture = new CraftBoardFixture();
            fixture.Stations.Register("bench", StationTypes.Workbench, 1, At(0f), "");
            fixture.Seed("wood", 1);
            var bill = fixture.AddBill(CraftBoardFixture.GearRecipe, "bench", CraftBillMode.Count, 1);
            var worker = fixture.NewWorker(1L, "mara", 1);
            var view = ViewOf(fixture, bill);

            Assert.That(fixture.Craft.CanStart(worker, view), Is.False);
            Assert.That(fixture.Craft.LastBlockReason, Is.EqualTo(CraftBlockReason.StationTierTooLow));

            Assert.That(fixture.Stations.SetTier("bench", 2), Is.True);
            Assert.That(fixture.Craft.CanStart(worker, view), Is.True, "the waiting bill starts at tier 2");

            Assert.That(fixture.Claim(worker), Is.True);
            fixture.Advance(worker, 5f);
            Assert.That(fixture.Count("gear"), Is.EqualTo(1));
        }

        [Test]
        public void UnregisterWhileOpen_BlocksThenReRegisterResumes()
        {
            var fixture = new CraftBoardFixture();
            fixture.Stations.Register("bench", StationTypes.Workbench, 2, At(3f), "");
            fixture.Seed("wood", 2);
            var bill = fixture.AddBill(CraftBoardFixture.GearRecipe, "bench", CraftBillMode.Count, 1);
            var worker = fixture.NewWorker(1L, "mara", 1);
            Assert.That(fixture.Claim(worker), Is.True);
            fixture.Advance(worker, 2f);
            Assert.That(bill.ProgressMinutes, Is.EqualTo(2f).Within(1e-4f));

            fixture.Stations.Unregister("bench");
            Assert.DoesNotThrow(() => fixture.Advance(worker, 2f));
            Assert.That(bill.ProgressMinutes, Is.EqualTo(2f).Within(1e-4f), "no progress without a station");
            Assert.That(fixture.Craft.LastBlockReason, Is.EqualTo(CraftBlockReason.StationRequired),
                "Tick returned Blocked, not an exception");

            var view = ViewOf(fixture, bill);
            Assert.That(fixture.Craft.CanStart(worker, view), Is.False);
            Assert.That(fixture.Craft.LastBlockReason, Is.EqualTo(CraftBlockReason.StationRequired));

            fixture.Stations.Register("bench", StationTypes.Workbench, 2, At(3f), "");
            Assert.That(fixture.Craft.CanStart(worker, view), Is.True, "re-register resumes the same bill");

            fixture.Advance(worker, 3f);
            Assert.That(fixture.Count("gear"), Is.EqualTo(1));
            Assert.That(bill.Closed, Is.True);
        }

        [Test]
        public void OneRegistryIsSharedByASecondWorld_WithNoOrphan()
        {
            var fixture = new CraftBoardFixture();
            var registry = new StationRegistry();
            var boardOne = new JobBoard();
            var boardTwo = new JobBoard();
            var worldOne = NewWorld(boardOne, fixture, registry);
            var worldTwo = NewWorld(boardTwo, fixture, registry);

            Assert.That(worldOne.Stations, Is.SameAs(registry));
            Assert.That(worldTwo.Stations, Is.SameAs(registry));

            registry.Register("found:house_7:3", StationTypes.CookingStove, 1, At(2f), null);
            Assert.That(worldOne.Stations.Count, Is.EqualTo(1));
            Assert.That(worldTwo.Stations.Count, Is.EqualTo(1));

            worldTwo.Rebind();
            Assert.That(worldOne.Stations.Count, Is.EqualTo(1), "Rebind must not duplicate the entry");

            registry.Unregister("found:house_7:3");
            Assert.That(worldOne.Stations.Count, Is.EqualTo(0));
            Assert.That(worldTwo.Stations.Count, Is.EqualTo(0), "no orphan entry survives in the second world");
        }

        [Test]
        public void SaveRebind_KeepsTheStationIdAndWorkPoint()
        {
            var fixture = new CraftBoardFixture();
            var registry = new StationRegistry();
            var boardOne = new JobBoard();
            var worldOne = NewWorld(boardOne, fixture, registry);
            RegisterHandlers(boardOne, worldOne);
            registry.Register("bench", StationTypes.Workbench, 2, At(10f, 20f), "77");
            fixture.Seed("wood", 1);

            var bill = worldOne.Bills.AddBill(CraftBoardFixture.GearRecipe, "bench", CraftBillMode.Count, 1);
            Assert.That(bill, Is.Not.Null);
            JobId savedJobId;
            Assert.That(worldOne.Bills.TryGetJobId(bill.BillId, out savedJobId), Is.True);
            var worldState = worldOne.Capture();
            var boardState = boardOne.Capture();

            var boardTwo = new JobBoard();
            var worldTwo = NewWorld(boardTwo, fixture, registry);
            RegisterHandlers(boardTwo, worldTwo);
            boardTwo.Restore(boardState);
            worldTwo.Load(worldState);
            worldTwo.Rebind();

            CraftBill restored;
            Assert.That(worldTwo.Bills.TryGetBill(bill.BillId, out restored), Is.True);
            Assert.That(restored.StationId, Is.EqualTo("bench"), "the station id travels with the bill");

            JobId reboundJobId;
            Assert.That(worldTwo.Bills.TryGetJobId(bill.BillId, out reboundJobId), Is.True);
            Assert.That(reboundJobId.Value, Is.EqualTo(savedJobId.Value));

            JobView view;
            Assert.That(boardTwo.TryGetJob(reboundJobId, out view), Is.True);
            var worker = fixture.NewWorker(boardTwo, 2L, "mara", 1);
            JobVec2 point;
            float radius;
            Assert.That(worldTwo.CraftHandler.TryGetWorkPoint(worker, view, out point, out radius), Is.True);
            Assert.That(point.X, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(point.Z, Is.EqualTo(20f).Within(1e-4f));
            Assert.That(radius, Is.EqualTo(CraftBillBook.WorkRadius));
        }

        [Test]
        public void StationLitTracker_LightsOnWorkAndExpiresAfterTheHold()
        {
            var tracker = new StationLitTracker(2f);
            var changes = new List<StationLitChange>();

            Assert.That(tracker.NoteWork("stove", StationTypes.CookingStove, 10f), Is.True);
            Assert.That(tracker.IsLit("stove"), Is.True);
            Assert.That(tracker.NextExpiryAt, Is.EqualTo(12f).Within(1e-4f));

            Assert.That(tracker.NoteWork("stove", StationTypes.CookingStove, 11f), Is.False,
                "a repeat tick is not a new transition");
            Assert.That(tracker.Expire(12.5f, changes), Is.EqualTo(0), "the hold was pushed out to 13");

            Assert.That(tracker.Expire(13f, changes), Is.EqualTo(1));
            Assert.That(changes[0].StationId, Is.EqualTo("stove"));
            Assert.That(changes[0].Lit, Is.False);
            Assert.That(tracker.IsLit("stove"), Is.False);
            Assert.That(tracker.NextExpiryAt, Is.EqualTo(float.PositiveInfinity));
        }

        [Test]
        public void StationLitTracker_OnlyThreeStationTypesCanBeLit()
        {
            var tracker = new StationLitTracker(2f);
            var changes = new List<StationLitChange>();

            Assert.That(tracker.NoteWork("bench", StationTypes.Workbench, 0f), Is.False);
            Assert.That(tracker.NoteWork("press", StationTypes.AmmoPress, 0f), Is.False);
            Assert.That(tracker.Count, Is.EqualTo(0));
            Assert.That(tracker.NoteWork("fire", StationTypes.Campfire, 0f), Is.True);
            Assert.That(tracker.NoteWork("forge", StationTypes.Forge, 0f), Is.True);
            Assert.That(tracker.Expire(2f, changes), Is.EqualTo(2));
            Assert.That(tracker.Unregister("fire"), Is.False, "expired stations are no longer lit");
            Assert.That(tracker.NoteWork("forge", StationTypes.Forge, 3f), Is.True);
            Assert.That(tracker.Unregister("forge"), Is.True);
            Assert.That(tracker.Count, Is.EqualTo(0));
        }

        [Test]
        public void StationLitTracker_LightIdsAreNegativeAndStable()
        {
            var first = StationLitTracker.LightIdFor(StationRegistry.FoundStationId("house_7", 3));
            var again = StationLitTracker.LightIdFor(StationRegistry.FoundStationId("house_7", 3));
            var other = StationLitTracker.LightIdFor(StationRegistry.FoundStationId("house_7", 4));

            Assert.That(first, Is.LessThan(0), "Base Building's StructurePointLight ids are positive");
            Assert.That(first, Is.EqualTo(again));
            Assert.That(first, Is.Not.EqualTo(other));
            Assert.That(StationLitTracker.LightIdFor(""), Is.EqualTo(0));
        }

        [Test]
        public void StationPicker_TakesTheNearestStationThatMeetsTheTier()
        {
            var registry = new StationRegistry();
            registry.Register("low", StationTypes.Workbench, 1, At(1f), "");
            registry.Register("high", StationTypes.Workbench, 3, At(5f), "");
            registry.Register("far", StationTypes.Workbench, 3, At(30f), "");
            var buffer = new StationInfo[StationPicker.DefaultBufferSize];

            StationInfo station;
            Assert.That(
                StationPicker.TryFindNearest(registry, Vector3.Zero, 40f, StationTypes.Workbench, 2, buffer, out station),
                Is.True);
            Assert.That(station.StationId, Is.EqualTo("high"), "the tier-1 bench is skipped");

            Assert.That(
                StationPicker.TryFindNearest(registry, Vector3.Zero, 40f, StationTypes.Workbench, 1, buffer, out station),
                Is.True);
            Assert.That(station.StationId, Is.EqualTo("low"));

            Assert.That(
                StationPicker.TryFindNearest(registry, Vector3.Zero, 40f, StationTypes.Workbench, 4, buffer, out station),
                Is.False);
            Assert.That(
                StationPicker.TryFindNearest(registry, Vector3.Zero, 2f, StationTypes.Workbench, 1, buffer, out station),
                Is.True);
            Assert.That(station.StationId, Is.EqualTo("low"));
        }

        [Test]
        public void BuiltStationId_IsStableAcrossSaveAndUniquePerPiece()
        {
            var first = StationRegistry.BuiltStationId(7L);
            Assert.That(first, Is.EqualTo(StationRegistry.BuiltStationId(7L)));
            Assert.That(first, Is.Not.EqualTo(StationRegistry.BuiltStationId(8L)));
            Assert.That(first, Does.StartWith("built:"));
        }

        private static JobView ViewOf(CraftBoardFixture fixture, CraftBill bill)
        {
            JobView view;
            Assert.That(fixture.TryView(bill, out view), Is.True, "the bill has a posted job");
            return view;
        }

        private static CraftingWorld NewWorld(JobBoard board, CraftBoardFixture fixture, StationRegistry registry)
        {
            return new CraftingWorld(
                board,
                fixture.Catalog,
                _ => fixture.Stores,
                _ => null,
                new FixedRandomSource(0.5f),
                null,
                null,
                registry);
        }

        private static void RegisterHandlers(JobBoard board, CraftingWorld world)
        {
            board.RegisterHandler(CraftBillBook.CraftTypeId, world.CraftHandler);
            board.RegisterHandler(CraftBillBook.CookTypeId, world.CookHandler);
        }

        private static Vector3 At(float x)
        {
            return new Vector3(x, 0f, 0f);
        }

        private static Vector3 At(float x, float z)
        {
            return new Vector3(x, 0f, z);
        }
    }
}
