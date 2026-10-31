// Output-definition gate: a recipe with any missing output is hidden, refused and never posted.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class CraftOutputGuardTests
    {
        [Test]
        public void HasAllOutputs_RequiresEveryOutputDefinition()
        {
            var catalog = Catalog(out _);
            RecipeDef twoOutputs;
            Assert.That(catalog.TryGet("two_outputs", out twoOutputs), Is.True);

            Assert.That(CraftOutputGuard.HasAllOutputs(twoOutputs, id => id == "a"), Is.False);
            Assert.That(CraftOutputGuard.HasAllOutputs(twoOutputs, id => id == "a" || id == "b"), Is.True);
        }

        [Test]
        public void HasAllOutputs_WithoutACheckerIsUnchecked()
        {
            var catalog = Catalog(out _);
            RecipeDef recipe;
            catalog.TryGet("two_outputs", out recipe);
            Assert.That(CraftOutputGuard.HasAllOutputs(recipe, null), Is.True);
            Assert.That(CraftOutputGuard.HasAllOutputs(null, _ => true), Is.False);
        }

        [Test]
        public void MissingOutputRecipes_ReportsOnlyRecipesWithAMissingDefinition()
        {
            var catalog = Catalog(out _);
            var missing = CraftOutputGuard.MissingOutputRecipes(catalog, id => id == "a");

            Assert.That(missing.Count, Is.EqualTo(1));
            Assert.That(missing[0], Does.Contain("two_outputs"));
            Assert.That(missing[0], Does.Contain("b"));
            Assert.That(missing[0], Does.Not.Contain("single_output"));
        }

        [Test]
        public void RepairRecipeWithNoOutputsIsAlwaysAllowed()
        {
            var catalog = Catalog(out _);
            RecipeDef repair;
            catalog.TryGet("repair_row", out repair);
            Assert.That(CraftOutputGuard.HasAllOutputs(repair, _ => false), Is.True);
        }

        [Test]
        public void AddBillRefusesARecipeWithAMissingOutput()
        {
            List<string> errors;
            var catalog = Catalog(out errors);
            var board = new JobBoard();
            var book = new CraftBillBook(
                catalog, new BillLedger(), new StationRegistry(), board, id => id == "a");

            Assert.That(book.AddBill("two_outputs", "", CraftBillMode.Count, 1), Is.Null,
                "any missing output refuses the bill");
            Assert.That(book.AddBill("single_output", "", CraftBillMode.Count, 1), Is.Not.Null);
            Assert.That(board.Capture().jobs.Count, Is.EqualTo(1), "only the complete recipe was posted");
        }

        [Test]
        public void RestoredBillWithAMissingOutputStaysOpenAndPostsNoJob()
        {
            List<string> errors;
            var catalog = Catalog(out errors);
            var state = new CraftBillBookState();
            state.Bills.Add(new CraftBill
            {
                BillId = "bill:1",
                OwnerId = 1L,
                RecipeId = "two_outputs",
                Mode = CraftBillMode.Count,
                Count = 1
            });

            var board = new JobBoard();
            var book = new CraftBillBook(
                catalog, new BillLedger(), new StationRegistry(), board, id => id == "a");
            book.LoadState(state);
            book.Rebind(board);

            CraftBill restored;
            Assert.That(book.TryGetBill("bill:1", out restored), Is.True);
            Assert.That(restored.Closed, Is.False, "the bill stays open");
            JobId ignored;
            Assert.That(book.TryGetJobId("bill:1", out ignored), Is.False, "no job can start it");
            Assert.DoesNotThrow(board.CancelUnclaimedOwners);
        }

        private static RecipeCatalog Catalog(out List<string> errors)
        {
            var json = CatalogTestData.Catalog(
                CatalogTestData.Recipe(
                    id: "two_outputs",
                    outputs: "[{\"defId\":\"a\",\"qty\":1},{\"defId\":\"b\",\"qty\":1}]"),
                CatalogTestData.Recipe(
                    id: "single_output",
                    outputs: "[{\"defId\":\"a\",\"qty\":1}]"),
                CatalogTestData.Recipe(
                    id: "repair_row",
                    category: "Misc",
                    outputs: "[]",
                    qualityMode: "None",
                    extra: ",\"repairOf\":\"blade\""));
            var catalog = RecipeCatalog.Parse(json, out errors);
            Assert.That(errors, Is.Empty, "test catalog must parse");
            return catalog;
        }
    }
}
