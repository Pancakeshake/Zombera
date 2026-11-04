// L4 order UX, proven offline: every state transition, every refusal with its distinct reason, cancel from
// every state, no job on refusal/cancel, one job per confirm (double confirm posts once), the live estimate,
// and a full round trip through the REAL pure JobBoard and the L2l LandscapeJobBoardAdapter.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;
using Zombera.World.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class OrderControllerTests
    {
        private sealed class RecordingPostPort : ILandscapeJobPostPort
        {
            public int PostCalls;
            public LandscapeJobPostRequest LastRequest;
            public LandscapeWorkHandler LastHandler;
            public bool Accept = true;

            public bool TryPost(in LandscapeJobPostRequest request, LandscapeWorkHandler handler, out long boardJobId)
            {
                PostCalls++;
                LastRequest = request;
                LastHandler = handler;
                boardJobId = Accept ? 1000L + PostCalls : 0L;
                return boardJobId != 0L;
            }
        }

        private sealed class Fixture
        {
            public FakeTerrainWorld World;
            public LandscapeTestHarness Harness;
            public RecordingPostPort Port;
            public LandscapeOrderController Orders;
        }

        private static Fixture NewFixture(float eased = 0f, int tileX = 1, int tileZ = 1, float height = 10f)
        {
            var world = new FakeTerrainWorld();
            world.Add(tileX, tileZ, height);
            var harness = new LandscapeTestHarness(world);
            harness.Skill.Set(1, eased);
            harness.Skill.Set(2, eased);
            harness.Tools.Set(1, Shovel());
            harness.Tools.Set(2, Shovel());
            var port = new RecordingPostPort();
            harness.Context.Protection = new IProtectionSource[]
            {
                new FakeProtectionSource { Blend = 0f },
            };
            var orders = new LandscapeOrderController(harness.Context, port);
            orders.SetSelectedWorkers(new long[] { 1, 2 });
            return new Fixture { World = world, Harness = harness, Port = port, Orders = orders };
        }

        private static ToolInfo Shovel() => new(true, 1, false, 0, 1);

        private static BrushShape Circle(float x = 1500f, float z = 1500f, float radius = 8f) =>
            BrushShape.Circle(x, z, radius, 2f);

        private static BrushShape Rect(float x = 1500f, float z = 1500f, float width = 8f,
                                       float height = 8f, float yaw = 0f) =>
            BrushShape.Rect(x, z, width, height, yaw, 1f);

        [Test]
        public void Transitions_FollowIdleOpChosenPlacingConfirmPosted()
        {
            Fixture f = NewFixture();
            Assert.AreEqual(LandscapeOrderState.Idle, f.Orders.State);

            Assert.IsTrue(f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 4242L));
            Assert.AreEqual(LandscapeOrderState.OpChosen, f.Orders.State);

            Assert.IsTrue(f.Orders.Place(Circle()));
            Assert.AreEqual(LandscapeOrderState.Placing, f.Orders.State);

            Assert.IsTrue(f.Orders.UpdateBrush(Rect(1500f, 1500f, 10f, 8f, 30f)));
            Assert.IsTrue(f.Orders.MoveBrush(1520f, 1520f));
            Assert.IsTrue(f.Orders.ResizeBrush(12f, 10f));
            Assert.IsTrue(f.Orders.RotateBrush(45f));
            Assert.IsTrue(f.Orders.SetBrushKind(BrushKind.Circle));
            Assert.AreEqual(BrushKind.Circle, f.Orders.Brush.Kind);
            Assert.AreEqual(LandscapeOrderState.Placing, f.Orders.State);

            Assert.IsTrue(f.Orders.RequestConfirm(), f.Orders.RefusalText);
            Assert.AreEqual(LandscapeOrderState.Confirm, f.Orders.State);
            Assert.IsTrue(f.Orders.Confirm());
            Assert.AreEqual(LandscapeOrderState.Posted, f.Orders.State);
        }

        [Test]
        public void RejectedTransitions_DoNotMoveTheState()
        {
            Fixture f = NewFixture();
            Assert.IsFalse(f.Orders.Place(Circle()));
            Assert.IsFalse(f.Orders.RequestConfirm());
            Assert.IsFalse(f.Orders.Confirm());
            Assert.IsFalse(f.Orders.UpdateBrush(Rect()));
            Assert.AreEqual(LandscapeOrderState.Idle, f.Orders.State);

            Assert.IsTrue(f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 4242L));
            Assert.IsFalse(f.Orders.UpdateBrush(Rect()));
            Assert.IsFalse(f.Orders.RequestConfirm());
            Assert.AreEqual(LandscapeOrderState.OpChosen, f.Orders.State);

            Assert.IsTrue(f.Orders.Place(Circle()));
            Assert.IsFalse(f.Orders.SelectOp(LandscapeOp.Raise, OpParams.Raise(0.5f), 9L));
            Assert.IsFalse(f.Orders.RotateBrush(30f), "a circle has no yaw");
            Assert.IsTrue(f.Orders.MoveBrush(1600f, 1600f));
            Assert.AreEqual(LandscapeOrderState.Placing, f.Orders.State);
        }

        [Test]
        public void EveryRefusal_HasADistinctReason_AndPostsNothing()
        {
            var reasons = new List<string>();
            reasons.Add(RefusalFor(LandscapeRefusal.OceanRing, null, 1f, 250f, 250f, 8f, 8f, 1f, 0, 0));
            reasons.Add(RefusalFor(LandscapeRefusal.BrushTooSmall, null, 1f, 1500f, 1500f, 1f, 10f, 1f, 1, 1));
            reasons.Add(RefusalFor(LandscapeRefusal.BrushTooLarge, null, 0f, 1500f, 1500f, 20f, 20f, 1f, 1, 1));
            reasons.Add(RefusalFor(LandscapeRefusal.AllProtected, new FakeProtectionSource { Blend = 1f },
                                   0f, 1500f, 1500f, 8f, 8f, 1f, 1, 1));
            reasons.Add(RefusalFor(LandscapeRefusal.VolumeTooLarge,
                                   new FakeProtectionSource { Blend = 0f },
                                   1f, 1500f, 1500f, 20f, 20f, 3f, 1, 1));
            reasons.Add(RefusalFor(LandscapeRefusal.NoTerrain,
                                   new FakeProtectionSource { Blend = 0f },
                                   1f, 3500f, 3500f, 8f, 8f, 1f, 1, 1));
            for (int i = 0; i < reasons.Count; i++)
            {
                Assert.IsNotEmpty(reasons[i], "refusal " + i + " needs a UI reason");
            }

            var distinct = new HashSet<string>(reasons);
            Assert.AreEqual(reasons.Count, distinct.Count, "each refusal must read differently");
        }

        [Test]
        public void CancelFromEveryState_NeverPosts()
        {
            Fixture f = NewFixture();
            Assert.IsFalse(f.Orders.Cancel());
            Assert.AreEqual(LandscapeOrderState.Idle, f.Orders.State);

            f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 1L);
            f.Orders.Cancel();
            Assert.AreEqual(LandscapeOrderState.Idle, f.Orders.State);

            f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 2L);
            f.Orders.Place(Circle());
            f.Orders.Cancel();
            Assert.AreEqual(LandscapeOrderState.Idle, f.Orders.State);

            f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 3L);
            f.Orders.Place(Circle());
            Assert.IsTrue(f.Orders.RequestConfirm());
            f.Orders.Cancel();
            Assert.AreEqual(LandscapeOrderState.Idle, f.Orders.State);
            Assert.IsFalse(f.Orders.Confirm());
            Assert.AreEqual(0, f.Port.PostCalls, "cancel before posting must post nothing");

            f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 4L);
            f.Orders.Place(Circle());
            f.Orders.RequestConfirm();
            Assert.IsTrue(f.Orders.Confirm());
            f.Orders.Cancel();
            Assert.AreEqual(LandscapeOrderState.Idle, f.Orders.State);
            Assert.AreEqual(1, f.Port.PostCalls, "cancel after posting does not unpost or re-post");
        }

        [Test]
        public void Confirm_PostsOneJobWithPlanFacts_AndDoubleConfirmPostsOnce()
        {
            Fixture f = NewFixture();
            f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 4242L);
            f.Orders.Place(Circle());
            Assert.IsTrue(f.Orders.RequestConfirm());
            LandscapeJob preview = f.Orders.PreviewJob;
            Assert.IsNotNull(preview);

            Assert.IsTrue(f.Orders.TryGetEstimate(out JobTimeEstimate estimate));
            Assert.AreEqual(preview.WorkAmountGameMinutes, estimate.WorkGameMinutes, 0.001f);
            Assert.Greater(estimate.RealMinutes, 0f);

            Assert.IsTrue(f.Orders.Confirm());
            Assert.AreEqual(1, f.Port.PostCalls);
            LandscapeJobPostRequest request = f.Port.LastRequest;
            Assert.AreEqual("landscape", request.TypeId);
            Assert.AreEqual(LandscapeJobPostRequest.BrushOpOwnerKind, request.OwnerKind);
            Assert.AreEqual((byte)OwnerKind.BrushOp, request.OwnerKind);
            Assert.AreEqual(4242L, request.OwnerId);
            Assert.AreEqual(1500f, request.PositionX, 0.001f);
            Assert.AreEqual(1500f, request.PositionZ, 0.001f);
            Assert.AreEqual(8f, request.Radius, 0.001f);
            Assert.AreEqual(preview.WorkAmountGameMinutes, request.WorkAmountGameMinutes, 0.001f);
            Assert.AreEqual(preview.Plan.MaxWorkers, request.MaxWorkers);
            Assert.LessOrEqual(request.MaxWorkers, 8);

            Assert.IsFalse(f.Orders.Confirm(), "a second confirm must not post again");
            Assert.AreEqual(1, f.Port.PostCalls);
        }

        [Test]
        public void FailedPost_StaysOnConfirm_ThenSucceedsOnce()
        {
            Fixture f = NewFixture();
            f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 77L);
            f.Orders.Place(Circle());
            Assert.IsTrue(f.Orders.RequestConfirm());
            f.Port.Accept = false;

            Assert.IsFalse(f.Orders.Confirm());
            Assert.AreEqual(LandscapeOrderState.Confirm, f.Orders.State);
            Assert.IsTrue(f.Orders.PostFailed);
            Assert.IsNotEmpty(f.Orders.PostMessage);

            f.Port.Accept = true;
            Assert.IsTrue(f.Orders.Confirm());
            Assert.AreEqual(2, f.Port.PostCalls);
            Assert.AreEqual(LandscapeOrderState.Posted, f.Orders.State);
        }

        [Test]
        public void RoundTrip_RealJobBoardThroughTheL2lAdapter_CommitsEveryUnit()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(1, 1, 10f);
            var harness = new LandscapeTestHarness(world);
            harness.Tools.Set(1, Shovel());
            harness.Tools.Set(2, Shovel());
            harness.Context.Protection = new IProtectionSource[]
            {
                new FakeProtectionSource { Blend = 0f },
            };
            var adapter = new LandscapeJobBoardAdapter(harness.Context);
            var port = new BoardPostPort(adapter);
            var orders = new LandscapeOrderController(harness.Context, port);
            orders.SetSelectedWorkers(new long[] { 1, 2 });

            orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.125f), 4242L);
            Assert.IsTrue(orders.Place(Rect(1500f, 1500f, 8f, 16f)));
            Assert.IsTrue(orders.RequestConfirm(), orders.RefusalText);
            Assert.IsTrue(orders.Confirm());
            Assert.AreEqual(1, port.PostCalls);

            long boardId = orders.PostedJobId;
            Assert.IsTrue(port.Board.TryGetJob(new JobId(boardId), out JobView view));
            Assert.AreEqual("landscape", view.TypeId);
            Assert.AreEqual(OwnerKind.BrushOp, view.OwnerKind);
            Assert.AreEqual(4242L, view.OwnerId);
            Assert.AreEqual(1500f, view.Position.X, 0.001f);
            Assert.AreEqual(1500f, view.Position.Z, 0.001f);
            Assert.AreEqual(orders.PostedJob.WorkAmountGameMinutes, view.WorkAmount, 0.001f);
            Assert.AreEqual(orders.PostedJob.Plan.MaxWorkers, port.LastRequest.MaxWorkers);

            var roster = new List<TestJobWorker>
            {
                new(1, 1500f, 1500f),
                new(2, 1500f, 1500f),
            };
            Assert.AreEqual(2, ClaimAll(port.Board, new JobId(boardId), roster));
            Assert.IsTrue(Advance(port.Board, new JobId(boardId), roster, 60f, 60, out _));

            LandscapeWorkHandler handler = port.LastHandler;
            Assert.IsNotNull(handler);
            Assert.AreEqual(orders.PostedJob.UnitCount, handler.UnitCommitCount);
            Assert.IsTrue(orders.PostedJob.Completed);
            Assert.IsFalse(port.Board.TryGetJob(new JobId(boardId), out _), "a completed job leaves the board");
            Assert.Greater(surface.WriteCount, 0);
        }

        // ── helpers ───────────────────────────────────────────────────────────────────────────

        private static string RefusalFor(LandscapeRefusal expected, IProtectionSource protection, float eased,
                                         float x, float z, float width, float height, float amount,
                                         int tileX, int tileZ)
        {
            var world = new FakeTerrainWorld();
            world.Add(tileX, tileZ, 10f);
            var harness = new LandscapeTestHarness(world);
            harness.Skill.Set(1, eased);
            harness.Tools.Set(1, Shovel());
            harness.Context.Protection = protection != null
                ? new[] { protection }
                : null;
            var port = new RecordingPostPort();
            var orders = new LandscapeOrderController(harness.Context, port);
            orders.SetSelectedWorkers(new long[] { 1 });
            orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(amount), 5L);
            orders.Place(BrushShape.Rect(x, z, width, height, 0f, 0.5f));

            Assert.IsFalse(orders.RequestConfirm(), "expected refusal " + expected);
            Assert.AreEqual(expected, orders.Refusal);
            Assert.IsFalse(orders.Confirm());
            Assert.AreEqual(0, port.PostCalls, "a refused order must not post");
            return orders.RefusalText;
        }

        private sealed class BoardPostPort : ILandscapeJobPostPort
        {
            public readonly JobBoard Board = new();
            private readonly LandscapeJobBoardAdapter _adapter;

            public BoardPostPort(LandscapeJobBoardAdapter adapter)
            {
                _adapter = adapter;
            }

            public int PostCalls { get; private set; }
            public LandscapeJobPostRequest LastRequest { get; private set; }
            public LandscapeWorkHandler LastHandler { get; private set; }

            public bool TryPost(in LandscapeJobPostRequest request, LandscapeWorkHandler handler, out long boardJobId)
            {
                PostCalls++;
                LastRequest = request;
                LastHandler = handler;
                var spec = new JobSpec
                {
                    TypeId = request.TypeId,
                    ColumnId = request.ColumnId,
                    Position = new JobVec2(request.PositionX, request.PositionZ),
                    RectSize = new JobVec2(request.RectWidth, request.RectHeight),
                    Radius = request.Radius,
                    WorkAmount = request.WorkAmountGameMinutes,
                    SkillKey = request.SkillKey,
                    OwnerKind = request.OwnerKind,
                    OwnerId = request.OwnerId,
                    MaxWorkers = request.MaxWorkers,
                    Outdoor = true,
                    Noise = NoiseClass.Normal,
                };
                JobId id = Board.Post(in spec);
                boardJobId = id.Value;
                if (id.IsNone)
                {
                    return false;
                }

                _adapter.Register(id.Value, handler);
                Board.RegisterHandler(LandscapeJobBoardAdapter.JobTypeId, _adapter);
                return true;
            }
        }

        private static int ClaimAll(JobBoard board, JobId id, List<TestJobWorker> roster)
        {
            var context = new JobPolicyContext { Hour = 12f };
            int claimed = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                MemberJobProfile profile = board.Profiles.GetOrCreate(roster[i].WorkerId, roster[i].SaveKey);
                profile.Priorities[JobColumns.LandscapeIndex] = 2;
                profile.Mode = PriorityMode.Numbers;
                if (board.TryClaimNext(roster[i], in context, out JobClaim claim) && claim.Id == id)
                {
                    claimed++;
                }
            }

            return claimed;
        }

        private static bool Advance(JobBoard board, JobId id, List<TestJobWorker> roster,
                                    float minutesPerStep, int maxSteps, out float endHour)
        {
            float hour = 0f;
            for (int step = 0; step < maxSteps; step++)
            {
                board.AdvanceWork(minutesPerStep, roster);
                hour += minutesPerStep / 60f;
                if (!board.TryGetJob(id, out _))
                {
                    endHour = hour;
                    return true;
                }
            }

            endHour = hour;
            return false;
        }
    }
}
