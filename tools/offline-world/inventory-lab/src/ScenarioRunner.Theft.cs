using System;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal static partial class ScenarioRunner
    {
        private static ScenarioResult Run5(LabData data, int[] seeds)
        {
            var owner = ItemOwner.Household("house-theft");
            var fixture = LabFixtures.Create(
                data,
                "house:theft:1",
                ContainerKind.Crate,
                owner,
                (uint)seeds[0],
                new WorldPoint(3f, 0f, 4f),
                "Storage",
                "Loot",
                "lab");
            LabFixtures.Add(fixture, "food_canned", 2);
            LabFixtures.Add(fixture, "med_bandage", 1);
            LabFixtures.Add(fixture, "currency_cash", 50);
            var reporter = new CountingTheftReporter();
            var bag = LabFixtures.NewBag(data, "hauler", ItemOwner.Player, 500f, fixture.Ids);

            var food = Take(fixture, bag, "food_canned", 2, owner, false, reporter);
            var medical = Take(fixture, bag, "med_bandage", 1, owner, false, reporter);
            var cash = Take(fixture, bag, "currency_cash", 50, owner, false, reporter);
            if (food != ItemTransactionResult.Ok ||
                medical != ItemTransactionResult.Ok ||
                cash != ItemTransactionResult.Ok)
            {
                return Fail("S5", "Theft marking", "owned take succeeds", "transaction failed");
            }

            var stolenFood = Find(bag, "food_canned");
            var stolenMedical = Find(bag, "med_bandage");
            var cleanCash = Find(bag, "currency_cash");
            if (stolenFood == null || stolenMedical == null || cleanCash == null ||
                stolenFood.StolenFromOwnerKey != owner.StolenKey ||
                stolenMedical.StolenFromOwnerKey != owner.StolenKey ||
                cleanCash.StolenFromOwnerKey != 0L ||
                reporter.Count != 3)
            {
                return Fail("S5", "Theft marking", "non-cash marked, cash clean, one report per take",
                    "reports=" + reporter.Count);
            }

            var unownedFixture = LabFixtures.Create(
                data,
                "house:theft:unowned",
                ContainerKind.Crate,
                ItemOwner.None,
                (uint)seeds[0],
                new WorldPoint(4f, 0f, 4f),
                "Storage",
                "Loot",
                "lab");
            LabFixtures.Add(unownedFixture, "food_canned", 1);
            var unownedBag = LabFixtures.NewBag(data, "hauler2", ItemOwner.Player, 500f, unownedFixture.Ids);
            var reportsBefore = reporter.Count;
            Take(unownedFixture, unownedBag, "food_canned", 1, ItemOwner.None, false, reporter);
            var unownedItem = Find(unownedBag, "food_canned");
            if (reporter.Count != reportsBefore || unownedItem == null ||
                unownedItem.StolenFromOwnerKey != 0L)
            {
                return Fail("S5", "Theft marking", "unowned take is clean",
                    "reports=" + reporter.Count);
            }

            return Pass("S5", "Theft marking", "only non-cash gets the owner key",
                "3 owned takes -> 3 reports, cash key 0, unowned clean");
        }

        private static ScenarioResult Run6(LabData data, int[] seeds, string residentsPath)
        {
            if (!string.IsNullOrEmpty(residentsPath))
            {
                return Run6Sandbox(data, seeds, residentsPath);
            }

            return Run6Hand(data, seeds);
        }

        private static ScenarioResult Run6Hand(LabData data, int[] seeds)
        {
            var residents = new FakeResidency(new[] { 101, 102 }, true, 2);
            var allDead = residents.AllResidentsDeadOrTurned("house-d4");
            var owner = ItemOwner.Household("house-d4");
            var deadFixture = LabFixtures.Create(
                data,
                "house:d4:dead",
                ContainerKind.Fridge,
                owner,
                (uint)seeds[0],
                new WorldPoint(6f, 0f, 6f),
                "Kitchen",
                "Food",
                "lab");
            LabFixtures.Add(deadFixture, "food_canned", 1);
            var deadBag = LabFixtures.NewBag(data, "looter", ItemOwner.Player, 200f, deadFixture.Ids);
            var reporter = new CountingTheftReporter();
            Take(deadFixture, deadBag, "food_canned", 1, owner, allDead, reporter);
            var deadItem = Find(deadBag, "food_canned");
            if (!allDead || reporter.Count != 0 || deadItem == null ||
                deadItem.StolenFromOwnerKey != 0L)
            {
                return Fail("S6", "D4 lapse", "all residents dead -> no theft",
                    "reports=" + reporter.Count);
            }

            residents.AllDeadOrTurned = false;
            var oneAlive = residents.AllResidentsDeadOrTurned("house-d4");
            var aliveFixture = LabFixtures.Create(
                data,
                "house:d4:alive",
                ContainerKind.Fridge,
                owner,
                (uint)seeds[0],
                new WorldPoint(7f, 0f, 7f),
                "Kitchen",
                "Food",
                "lab");
            LabFixtures.Add(aliveFixture, "food_canned", 1);
            var aliveBag = LabFixtures.NewBag(data, "looter2", ItemOwner.Player, 200f, aliveFixture.Ids);
            Take(aliveFixture, aliveBag, "food_canned", 1, owner, oneAlive, reporter);
            var aliveItem = Find(aliveBag, "food_canned");
            if (oneAlive || reporter.Count != 1 || aliveItem == null ||
                aliveItem.StolenFromOwnerKey != owner.StolenKey)
            {
                return Fail("S6", "D4 lapse", "one alive -> theft",
                    "reports=" + reporter.Count);
            }

            return Pass("S6", "D4 lapse", "dead house lapses to None; one alive keeps ownership",
                "hand fixture (pass --residents <ndjson> for sandbox data)");
        }

        private static ScenarioResult Run7(LabData data, int[] seeds)
        {
            var source = LabFixtures.NewBag(data, "suspect", ItemOwner.Household("h"), 500f,
                new ItemInstanceIdAllocator());
            var evidence = LabFixtures.Create(
                data,
                "evidence:station",
                ContainerKind.Evidence,
                ItemOwner.Faction("law.police"),
                (uint)seeds[0],
                new WorldPoint(1f, 0f, 1f),
                "Office",
                "Evidence",
                "police");
            source.TryAdd(
                new ItemStackKey("med_bandage", (byte)ItemQuality.Common, 42L),
                2);
            source.TryAdd("food_canned", 1);
            source.TryAdd("currency_cash", 3);

            var moved = ItemStoreOps.ConfiscateStolen(source, evidence.Container);
            var seized = Find(evidence.Container, "med_bandage");
            if (moved != 1 || source.Count("med_bandage") != 0 ||
                source.Count("food_canned") != 1 || source.Count("currency_cash") != 3 ||
                evidence.Container.CountStolen("med_bandage") != 2 || seized == null ||
                (seized.Flags & ItemFlags.Confiscated) == 0)
            {
                return Fail("S7", "Confiscation", "move stolen only, flag it",
                    "moved=" + moved);
            }

            var playerBag = LabFixtures.NewBag(data, "player", ItemOwner.Player, 500f,
                evidence.Ids);
            var reporter = new CountingTheftReporter();
            var taken = Take(
                evidence,
                playerBag,
                "med_bandage",
                2,
                evidence.Record.Owner,
                false,
                reporter);
            var returned = Find(playerBag, "med_bandage");
            if (taken != ItemTransactionResult.Ok || reporter.Count != 1 ||
                returned == null || returned.StolenFromOwnerKey != evidence.Record.Owner.StolenKey)
            {
                return Fail("S7", "Confiscation", "taking from evidence is theft",
                    "reports=" + reporter.Count);
            }

            return Pass("S7", "Confiscation", "counts and evidence locker theft",
                "moved=1 instance, cash/clean stayed, evidence take reported once");
        }

        private static ItemTransactionResult Take(
            LabContainer fixture,
            ItemContainer to,
            string defId,
            int quantity,
            ItemOwner owner,
            bool allDead,
            CountingTheftReporter reporter)
        {
            return ContainerTheft.Take(
                fixture.Container,
                to,
                defId,
                quantity,
                owner,
                allDead,
                reporter,
                "taker",
                fixture.Record.Position,
                out _);
        }

        private static ItemInstance Find(ItemContainer container, string defId)
        {
            var contents = container.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (contents[i].DefId == defId)
                {
                    return contents[i];
                }
            }

            return null;
        }
    }
}
