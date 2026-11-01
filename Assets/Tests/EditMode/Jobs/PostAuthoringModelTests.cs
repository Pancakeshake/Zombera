// Authoring model: modes, the 1-point guard, 2..12 patrol waypoints, the refused 13th, cancel and undo.
using NUnit.Framework;
using Zombera.Jobs.Handlers;
using Zombera.Jobs.Presentation;

namespace Zombera.Tests.Jobs
{
    public sealed class PostAuthoringModelTests
    {
        [Test]
        public void BeginSelectsTheModeAndCancelLeavesNothing()
        {
            var model = new PostAuthoringModel();
            Assert.AreEqual(PostAuthoringMode.None, model.Mode);
            Assert.IsFalse(model.IsAuthoring);

            Assert.IsTrue(model.Begin(PostAuthoringMode.PlacingGuard));
            Assert.AreEqual(PostAuthoringMode.PlacingGuard, model.Mode);
            Assert.IsTrue(model.IsAuthoring);
            Assert.IsTrue(model.AddPoint(3f, 4f));

            model.Cancel();

            Assert.AreEqual(PostAuthoringMode.None, model.Mode);
            Assert.AreEqual(0, model.PointCount);
            Assert.IsFalse(model.CanFinish);
        }

        [Test]
        public void GuardFinishesFromExactlyOnePoint()
        {
            var model = new PostAuthoringModel();
            model.Begin(PostAuthoringMode.PlacingGuard);

            Assert.IsFalse(model.CanFinish);
            Assert.IsTrue(model.AddPoint(10f, 20f));
            Assert.IsFalse(model.AddPoint(11f, 21f));
            Assert.AreEqual(1, model.PointCount);
            Assert.IsTrue(model.CanFinish);

            Assert.IsTrue(model.TryFinishGuard(7L, out var post));

            Assert.AreEqual(7L, post.Id);
            Assert.AreEqual(10f, post.Point.X);
            Assert.AreEqual(20f, post.Point.Z);
            Assert.AreEqual(PostAuthoringModel.DefaultGuardRadiusMeters, post.Radius);
            Assert.AreEqual(PostAuthoringModel.DefaultGuardFacingDegrees, post.Facing);
            Assert.AreEqual(PostAuthoringModel.DefaultGuardMaxWorkers, post.MaxWorkers);
            Assert.AreEqual(PostAuthoringMode.None, model.Mode);
        }

        [Test]
        public void PatrolAcceptsTwoAndTwelveWaypoints()
        {
            var two = PatrolOf(2);
            Assert.IsTrue(two.TryFinishPatrol(3L, out var shortRoute));
            Assert.AreEqual(2, shortRoute.WaypointCount);
            Assert.AreEqual(PostAuthoringModel.DefaultPatrolDwellMinutes,
                shortRoute.WaypointAt(0).DwellMinutes);
            Assert.AreEqual(PostAuthoringModel.DefaultPatrolMaxWorkers, shortRoute.MaxWorkers);

            var twelve = PatrolOf(12);
            Assert.IsTrue(twelve.CanFinish);
            Assert.IsTrue(twelve.TryFinishPatrol(4L, out var longRoute));
            Assert.AreEqual(12, longRoute.WaypointCount);
        }

        [Test]
        public void PatrolRefusesOneAndThirteenWaypoints()
        {
            var one = PatrolOf(1);
            Assert.IsFalse(one.CanFinish);
            Assert.IsFalse(one.TryFinishPatrol(1L, out _));
            Assert.AreEqual(1, one.PointCount);

            var twelve = PatrolOf(12);
            Assert.IsFalse(twelve.AddPoint(13f, 13f));
            Assert.AreEqual(12, twelve.PointCount);
            Assert.IsTrue(twelve.TryFinishPatrol(2L, out _));
        }

        [Test]
        public void UndoRemovesTheLastPointAndCanBlockFinish()
        {
            var model = new PostAuthoringModel();
            model.Begin(PostAuthoringMode.DrawingPatrol);
            model.AddPoint(0f, 0f);
            model.AddPoint(5f, 0f);

            Assert.IsTrue(model.UndoLast());
            Assert.AreEqual(1, model.PointCount);
            Assert.IsFalse(model.CanFinish);
            Assert.IsTrue(model.UndoLast());
            Assert.AreEqual(0, model.PointCount);
            Assert.IsFalse(model.UndoLast());
        }

        [Test]
        public void FinishRefusesANonPositiveIdAndKeepsThePoints()
        {
            var model = new PostAuthoringModel();
            model.Begin(PostAuthoringMode.PlacingGuard);
            model.AddPoint(1f, 2f);

            Assert.IsFalse(model.TryFinishGuard(0L, out var post));
            Assert.AreEqual(default(GuardPost), post);
            Assert.AreEqual(1, model.PointCount);
            Assert.AreEqual(PostAuthoringMode.PlacingGuard, model.Mode);
        }

        [Test]
        public void AddPointIsRefusedOutsideAnAuthoringMode()
        {
            var model = new PostAuthoringModel();

            Assert.IsFalse(model.AddPoint(1f, 1f));
            Assert.AreEqual(0, model.PointCount);
            Assert.IsFalse(model.Begin(PostAuthoringMode.None));
            Assert.AreEqual(PostAuthoringMode.None, model.Mode);
        }

        private static PostAuthoringModel PatrolOf(int waypoints)
        {
            var model = new PostAuthoringModel();
            model.Begin(PostAuthoringMode.DrawingPatrol);
            for (var i = 0; i < waypoints; i++)
            {
                model.AddPoint(i * 2f, i * 3f);
            }

            return model;
        }
    }
}
