// C3b: one skill per recipe. The gate, the quality/XP path and the posted JobSpec all use the
// recipe's own key; a second skill must never leak into the formula.
using System.Numerics;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class RecipeSkillTests
    {
        private CraftBoardFixture _fx;

        [SetUp]
        public void SetUp()
        {
            _fx = new CraftBoardFixture();
        }

        private static CraftBill CountBill(CraftBoardFixture fx, string recipe, int count, string stationId = "")
        {
            return fx.AddBill(recipe, stationId, CraftBillMode.Count, count);
        }

        [Test]
        public void MechanicsRecipe_GatesOnMechanicsLevelOnly()
        {
            _fx.Seed("wood", 2);
            var bill = CountBill(_fx, CraftBoardFixture.MechanicsRecipe, 1);
            JobView view;
            Assert.That(_fx.TryView(bill, out view), Is.True);

            var craftingHigh = _fx.NewWorker(1L, "smith", 100).WithLevel("mechanics", 0);
            Assert.That(_fx.Craft.CanStart(craftingHigh, view), Is.False,
                "Crafting 100 must not satisfy a Mechanics recipe");
            Assert.That(_fx.Craft.LastBlockReason, Is.EqualTo(CraftBlockReason.LevelTooLow));

            var mechanicsHigh = _fx.NewWorker(2L, "mechanic", 0).WithLevel("mechanics", 100);
            Assert.That(_fx.Craft.CanStart(mechanicsHigh, view), Is.True,
                "Mechanics 100 satisfies it with Crafting 0");
        }

        [Test]
        public void MechanicsRecipe_ReportsMechanicsXpExactlyOnce()
        {
            _fx.Seed("wood", 1);
            var awarded = _fx.Awards();
            CountBill(_fx, CraftBoardFixture.MechanicsRecipe, 1);
            var worker = _fx.NewWorker(1L, "mechanic", 0).WithLevel("mechanics", 20);
            Assert.That(_fx.Claim(worker), Is.True);

            _fx.Advance(worker, 5f);

            Assert.That(awarded.Count, Is.EqualTo(1), "exactly one report per completion");
            Assert.That(awarded[0].SkillKey, Is.EqualTo("mechanics"));
            Assert.That(_fx.Craft.XpReportCount, Is.EqualTo(1));
            Assert.That(_fx.Count("gear"), Is.EqualTo(1));
        }

        [Test]
        public void CookRecipe_ReportsCookingXpExactlyOnce()
        {
            _fx.Stations.Register("fire", StationTypes.Campfire, 1, Vector3.Zero, "");
            _fx.Seed("meat", 1);
            var awarded = _fx.Awards();
            CountBill(_fx, CraftBoardFixture.StewRecipe, 1, "fire");
            var worker = _fx.NewWorker(1L, "cook", 0).WithLevel("cooking", 1);
            Assert.That(_fx.Claim(worker), Is.True);

            _fx.Advance(worker, 6f);

            Assert.That(awarded.Count, Is.EqualTo(1));
            Assert.That(awarded[0].SkillKey, Is.EqualTo("cooking"));
            Assert.That(_fx.Cook.XpReportCount, Is.EqualTo(1));
        }

        [Test]
        public void SkillKeySurvivesSaveAndRebind()
        {
            _fx.Seed("wood", 1);
            var bill = CountBill(_fx, CraftBoardFixture.MechanicsRecipe, 1);
            var jobId = _fx.IdOf(bill);
            var boardState = _fx.Board.Capture();
            var bookState = _fx.Book.Capture();

            var board2 = new JobBoard();
            var book2 = new CraftBillBook(_fx.Catalog, new BillLedger(), _fx.Stations, board2);
            var craft2 = new CraftBoardHandler(
                CraftBillBook.CraftTypeId, book2, _fx.Stores, null, new FixedRandomSource(0.5f));
            board2.RegisterHandler(CraftBillBook.CraftTypeId, craft2);
            board2.Restore(boardState);
            book2.LoadState(bookState);
            book2.Rebind(board2);

            var entry = _fx.SaveEntryFor(board2.Capture(), jobId);
            Assert.That(entry.skillKey, Is.EqualTo("mechanics"), "JobSpec.SkillKey is the recipe's key");
        }
    }
}
