// PLAN.md §6: squad knowledge, starter/level unlocks, experiment probability, hints and save state.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class RecipeBookTests
    {
        private static RecipeCatalog Catalog()
        {
            List<string> errors;
            return RecipeCatalog.Parse(
                CatalogTestData.Catalog(
                    CatalogTestData.Recipe(id: "starter", discovery: "Starter"),
                    CatalogTestData.Recipe(id: "book", discovery: "Book:book_metalwork"),
                    CatalogTestData.Recipe(id: "teach", discovery: "Teach:blacksmith"),
                    CatalogTestData.Recipe(id: "experiment", discovery: "Experiment"),
                    CatalogTestData.Recipe(id: "level10", discovery: "Level", minLevel: "10"),
                    CatalogTestData.Recipe(id: "level50", discovery: "Level", minLevel: "50")),
                out errors);
        }

        private static RecipeDef Get(RecipeCatalog catalog, string id)
        {
            RecipeDef recipe;
            catalog.TryGet(id, out recipe);
            return recipe;
        }

        [Test]
        public void LearnAndIsKnown()
        {
            var book = new RecipeBook();
            Assert.That(book.IsKnown("starter"), Is.False);
            Assert.That(book.Learn("starter", "Starter"), Is.True);
            Assert.That(book.Learn("starter", "Starter"), Is.False);
            Assert.That(book.IsKnown("starter"), Is.True);
            Assert.That(book.Count, Is.EqualTo(1));
        }

        [Test]
        public void LearnRecordsSource()
        {
            var book = new RecipeBook();
            book.Learn("book", "Book:book_metalwork");
            Assert.That(book.SourceOf("book"), Is.EqualTo("Book:book_metalwork"));
        }

        [Test]
        public void LearnStartersOnlyLearnsStarterRows()
        {
            var book = new RecipeBook();
            var learned = book.LearnStarters(Catalog());
            Assert.That(learned, Is.EqualTo(1));
            Assert.That(book.IsKnown("starter"), Is.True);
            Assert.That(book.IsKnown("book"), Is.False);
        }

        [Test]
        public void LevelUnlocksAtTen()
        {
            var book = new RecipeBook();
            Assert.That(book.LevelUnlocks(Catalog(), 10f), Is.EqualTo(1));
            Assert.That(book.IsKnown("level10"), Is.True);
            Assert.That(book.IsKnown("level50"), Is.False);
        }

        [Test]
        public void LevelUnlocksAtFifty()
        {
            var book = new RecipeBook();
            Assert.That(book.LevelUnlocks(Catalog(), 50f), Is.EqualTo(2));
        }

        [Test]
        public void LevelUnlocksBelowRequirementLearnsNothing()
        {
            var book = new RecipeBook();
            Assert.That(book.LevelUnlocks(Catalog(), 9f), Is.EqualTo(0));
        }

        [Test]
        public void ExperimentSucceedsBelowTheLevelOneChance()
        {
            var book = new RecipeBook();
            Assert.That(book.TryExperimentReveal(Catalog(), "experiment", 1f, new FixedRandomSource(0.149f)), Is.True);
            Assert.That(book.IsKnown("experiment"), Is.True);
        }

        [Test]
        public void ExperimentFailsAtTheLevelOneChance()
        {
            var book = new RecipeBook();
            Assert.That(book.TryExperimentReveal(Catalog(), "experiment", 1f, new FixedRandomSource(0.15f)), Is.False);
            Assert.That(book.IsKnown("experiment"), Is.False);
        }

        [Test]
        public void ExperimentChanceAtLevelHundredIsHalf()
        {
            var book = new RecipeBook();
            Assert.That(book.TryExperimentReveal(Catalog(), "experiment", 100f, new FixedRandomSource(0.499f)), Is.True);
        }

        [Test]
        public void AlreadyKnownRecipeDoesNotRoll()
        {
            var book = new RecipeBook();
            book.Learn("experiment", "Experiment");
            var random = new FixedRandomSource(0f);
            Assert.That(book.TryExperimentReveal(Catalog(), "experiment", 100f, random), Is.False);
            Assert.That(random.DrawCount, Is.EqualTo(0));
        }

        [Test]
        public void UnknownRecipeDoesNotReveal()
        {
            var book = new RecipeBook();
            Assert.That(book.TryExperimentReveal(Catalog(), "missing", 100f, new FixedRandomSource(0f)), Is.False);
        }

        [Test]
        public void LockedHintsMatchDiscoverySource()
        {
            var catalog = Catalog();
            var book = new RecipeBook();
            Assert.That(book.LockedHint(Get(catalog, "book")), Is.EqualTo("Book: book_metalwork"));
            Assert.That(book.LockedHint(Get(catalog, "teach")), Is.EqualTo("Teach: blacksmith"));
            Assert.That(book.LockedHint(Get(catalog, "experiment")), Is.EqualTo("Experiment"));
            Assert.That(book.LockedHint(Get(catalog, "level10")), Is.EqualTo("Level 10"));
        }

        [Test]
        public void KnownRecipeHasNoLockedHint()
        {
            var catalog = Catalog();
            var book = new RecipeBook();
            book.Learn("book", "Book:book_metalwork");
            Assert.That(book.LockedHint(Get(catalog, "book")), Is.Null);
        }

        [Test]
        public void SaveStateIsSortedAndStable()
        {
            var book = new RecipeBook();
            book.Learn("zeta", "Starter");
            book.Learn("alpha", "Starter");
            book.Learn("mike", "Starter");
            var state = book.ToSaveState();
            Assert.That(state, Is.EqualTo(new List<string> { "alpha", "mike", "zeta" }));
        }

        [Test]
        public void LoadStateReplacesTheKnownSet()
        {
            var book = new RecipeBook();
            book.Learn("old", "Starter");
            book.LoadState(new[] { "one", "two" });
            Assert.That(book.IsKnown("old"), Is.False);
            Assert.That(book.IsKnown("one"), Is.True);
            Assert.That(book.IsKnown("two"), Is.True);
        }
    }
}
