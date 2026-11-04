// L4b protection gate: drives the REAL LandscapeOrderController and the REAL pure JobBoard. A player
// order is refused while no Base Building structure source is registered, at validation and again at
// confirm; the registry is read live, so a late registration or a replacement needs no session restart.
using System;
using NUnit.Framework;
using Zombera.Building;
using Zombera.Jobs;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;
using Zombera.World.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class ProtectionGateTests
    {
        private sealed class BoardPostPort : ILandscapeJobPostPort
        {
            public readonly JobBoard Board = new();
            private readonly LandscapeJobBoardAdapter _adapter;

            public BoardPostPort(LandscapeJobBoardAdapter adapter)
            {
                _adapter = adapter;
            }

            public int PostCalls { get; private set; }

            public bool TryPost(in LandscapeJobPostRequest request, LandscapeWorkHandler handler,
                                out long boardJobId)
            {
                PostCalls++;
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

        private sealed class Fixture
        {
            public LandscapeTestHarness Harness;
            public BoardPostPort Port;
            public LandscapeOrderController Orders;
        }

        [SetUp]
        public void ClearRegistryBeforeEach() => LandscapingStructureFootprints.Clear();

        [TearDown]
        public void ClearRegistryAfterEach() => LandscapingStructureFootprints.Clear();

        [TestCase(LandscapeOp.Raise)]
        [TestCase(LandscapeOp.Lower)]
        [TestCase(LandscapeOp.Flatten)]
        [TestCase(LandscapeOp.Smooth)]
        public void PlayerOrder_WithNoStructureSource_RefusesEveryHeightOp_AndPostsNothing(LandscapeOp op)
        {
            Fixture f = NewFixture(null);
            f.Orders.SelectOp(op, ParamsFor(op), 11L);
            Assert.IsTrue(f.Orders.Place(Brush()));

            Assert.IsFalse(f.Orders.RequestConfirm());
            Assert.AreEqual(LandscapeRefusal.ProtectionUnavailable, f.Orders.Refusal);
            Assert.IsNotEmpty(f.Orders.RefusalText);

            Assert.IsFalse(f.Orders.Confirm());
            Assert.AreEqual(0, f.Port.PostCalls, "a refused order must never call the post port");
            Assert.AreEqual(0, f.Port.Board.ActiveJobCount, "a refused order must never reach the board");
        }

        [Test]
        public void SourceRemovedBetweenValidateAndConfirm_RefusesAtConfirm_AndPostsNothing()
        {
            var registry = new StructureRegistryModel();
            LandscapingStructureFootprints.Register(registry);
            Fixture f = NewFixture(new IProtectionSource[]
            {
                StructureProtectionSource.ForCurrentRegistry(),
            });
            f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 12L);
            Assert.IsTrue(f.Orders.Place(Brush()));
            Assert.IsTrue(f.Orders.RequestConfirm(), f.Orders.RefusalText);

            LandscapingStructureFootprints.Unregister(registry);

            Assert.IsFalse(f.Orders.Confirm());
            Assert.AreEqual(LandscapeRefusal.ProtectionUnavailable, f.Orders.Refusal);
            Assert.IsNotEmpty(f.Orders.RefusalText);
            Assert.AreEqual(LandscapeOrderState.Confirm, f.Orders.State);
            Assert.AreEqual(0, f.Port.PostCalls);
            Assert.AreEqual(0, f.Port.Board.ActiveJobCount);
        }

        [Test]
        public void LateRegistration_NextValidationAndConfirmPost_WithoutARestart()
        {
            Fixture f = NewFixture(new IProtectionSource[]
            {
                StructureProtectionSource.ForCurrentRegistry(),
            });
            f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 13L);
            Assert.IsTrue(f.Orders.Place(Brush()));

            Assert.IsFalse(f.Orders.RequestConfirm());
            Assert.AreEqual(LandscapeRefusal.ProtectionUnavailable, f.Orders.Refusal);

            LandscapingStructureFootprints.Register(new StructureRegistryModel());

            Assert.IsTrue(f.Orders.RequestConfirm(), f.Orders.RefusalText);
            Assert.IsTrue(f.Orders.TryGetEstimate(out JobTimeEstimate estimate));
            Assert.Greater(estimate.RealMinutes, 0f);
            Assert.IsTrue(f.Orders.Confirm());
            Assert.AreEqual(1, f.Port.PostCalls);
            Assert.AreEqual(1, f.Port.Board.ActiveJobCount);
        }

        [Test]
        public void Replacement_TheCurrentSourceIsTheOneConsulted()
        {
            var covering = new StructureRegistryModel();
            covering.Add(new StructureId(1), new Vec3(1500f, 0f, 1500f),
                         new Footprint2D(new Vec2(1500f, 1500f), 20f, 20f, 0f));
            LandscapingStructureFootprints.Register(covering);

            IStructureProtectionSource live = StructureProtectionSource.ForCurrentRegistry();
            Assert.IsTrue(live.IsAvailable);
            Assert.AreEqual(1f, StampBlend(live, 1500f, 1500f), "the covering footprint must protect its sample");

            Fixture f = NewFixture(new IProtectionSource[] { live });
            f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 14L);
            Assert.IsTrue(f.Orders.Place(Brush()));
            Assert.IsFalse(f.Orders.RequestConfirm());
            Assert.AreEqual(LandscapeRefusal.AllProtected, f.Orders.Refusal);

            LandscapingStructureFootprints.Register(new StructureRegistryModel());
            Assert.IsTrue(live.IsAvailable, "the replacement is still a registered structure source");
            Assert.AreEqual(0f, StampBlend(live, 1500f, 1500f), "the replacement must be the one consulted");
            Assert.IsTrue(f.Orders.RequestConfirm(), f.Orders.RefusalText);
        }

        [Test]
        public void Unregister_CurrentStaleAndNullInstances()
        {
            var first = new StructureRegistryModel();
            var second = new StructureRegistryModel();
            LandscapingStructureFootprints.Register(first);
            LandscapingStructureFootprints.Register(first);
            Assert.AreSame(first, LandscapingStructureFootprints.Current, "repeat Register is tolerated");

            LandscapingStructureFootprints.Unregister(first);
            Assert.IsNull(LandscapingStructureFootprints.Current, "the current instance clears the registry");
            LandscapingStructureFootprints.Unregister(first);
            Assert.IsNull(LandscapingStructureFootprints.Current, "a stale teardown does nothing");

            LandscapingStructureFootprints.Register(first);
            LandscapingStructureFootprints.Register(second);
            Assert.AreSame(second, LandscapingStructureFootprints.Current, "a later Register replaces");
            LandscapingStructureFootprints.Unregister(first);
            Assert.AreSame(second, LandscapingStructureFootprints.Current,
                          "a stale teardown must not drop the next session's registry");
            LandscapingStructureFootprints.Unregister(null);
            Assert.AreSame(second, LandscapingStructureFootprints.Current, "Unregister(null) does nothing");
        }

        [Test]
        public void RealFootprint_FullyCoveredBrushRefused_AndPartlyCoveredStampsOnlyItsOwnSamples()
        {
            var covering = new StructureRegistryModel();
            covering.Add(new StructureId(1), new Vec3(1500f, 0f, 1500f),
                         new Footprint2D(new Vec2(1500f, 1500f), 20f, 20f, 0f));
            Fixture full = NewFixture(new IProtectionSource[] { new StructureProtectionSource(covering) });
            full.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 15L);
            Assert.IsTrue(full.Orders.Place(Brush()));
            Assert.IsFalse(full.Orders.RequestConfirm());
            Assert.AreEqual(LandscapeRefusal.AllProtected, full.Orders.Refusal);
            Assert.AreEqual(0, full.Port.PostCalls);

            var partial = new StructureRegistryModel();
            partial.Add(new StructureId(2), new Vec3(1500f, 0f, 1500f),
                        new Footprint2D(new Vec2(1500f, 1500f), 1f, 1f, 0f));
            var source = new StructureProtectionSource(partial);
            Fixture part = NewFixture(new IProtectionSource[] { source });
            part.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 16L);
            Assert.IsTrue(part.Orders.Place(Brush()));
            Assert.IsTrue(part.Orders.RequestConfirm(), part.Orders.RefusalText);

            int originX = WorldSampleGrid.SampleFromMetres(1490f);
            int originZ = WorldSampleGrid.SampleFromMetres(1490f);
            const int width = 12;
            const int height = 12;
            var mask = new ProtectionMask(originX, originZ, width, height);
            source.Stamp(mask, new HeightPatch(originX, originZ, width, height));
            Assert.AreEqual(1f, BlendAt(mask, 1500f, 1500f), "its own sample is protected");
            Assert.AreEqual(0f, BlendAt(mask, 1505f, 1505f), "a sample outside the footprint stays free");

            int protectedCount = 0;
            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (mask.GetBlend(x, z) > 0f)
                    {
                        protectedCount++;
                    }
                }
            }

            Assert.Greater(protectedCount, 0);
            Assert.Less(protectedCount, width * height, "only the footprint's own samples are stamped");
        }

        [Test]
        public void EmptyCrew_RequestConfirmAndEstimate_DoNotThrowOrDivideByZero()
        {
            Fixture f = NewFixture(new IProtectionSource[]
            {
                new StructureProtectionSource(new StructureRegistryModel()),
            });
            f.Orders.SetSelectedWorkers(Array.Empty<long>());
            f.Orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), 17L);
            Assert.IsTrue(f.Orders.Place(Brush()));

            Assert.IsTrue(f.Orders.RequestConfirm(), f.Orders.RefusalText);
            Assert.IsTrue(f.Orders.TryGetEstimate(out JobTimeEstimate estimate));
            Assert.Greater(estimate.WorkGameMinutes, 0f);
            Assert.AreEqual(0f, estimate.WallGameHours, 1e-6f);
            Assert.AreEqual(0f, estimate.RealMinutes, 1e-6f);
            Assert.IsTrue(f.Orders.Confirm());
            Assert.AreEqual(1, f.Port.PostCalls);
        }

        // ── helpers ───────────────────────────────────────────────────────────────────────────

        private static Fixture NewFixture(IProtectionSource[] protection)
        {
            var world = new FakeTerrainWorld();
            world.Add(1, 1, 10f);
            var harness = new LandscapeTestHarness(world);
            harness.Skill.Set(1, 0f);
            harness.Tools.Set(1, new ToolInfo(true, 1, false, 0, 1));
            harness.Context.Protection = protection;
            var adapter = new LandscapeJobBoardAdapter(harness.Context);
            var port = new BoardPostPort(adapter);
            var orders = new LandscapeOrderController(harness.Context, port);
            orders.SetSelectedWorkers(new long[] { 1 });
            return new Fixture { Harness = harness, Port = port, Orders = orders };
        }

        private static BrushShape Brush() => BrushShape.Rect(1500f, 1500f, 8f, 8f, 0f, 1f);

        private static OpParams ParamsFor(LandscapeOp op)
        {
            switch (op)
            {
                case LandscapeOp.Raise:
                    return OpParams.Raise(0.5f);
                case LandscapeOp.Lower:
                    return OpParams.Lower(0.5f);
                case LandscapeOp.Flatten:
                    return OpParams.FlattenAuto();
                default:
                    return OpParams.Smooth(1f);
            }
        }

        private static float StampBlend(IProtectionSource source, float worldX, float worldZ)
        {
            int originX = WorldSampleGrid.SampleFromMetres(worldX - 10f);
            int originZ = WorldSampleGrid.SampleFromMetres(worldZ - 10f);
            const int width = 12;
            const int height = 12;
            var mask = new ProtectionMask(originX, originZ, width, height);
            source.Stamp(mask, new HeightPatch(originX, originZ, width, height));
            return BlendAt(mask, worldX, worldZ);
        }

        private static float BlendAt(ProtectionMask mask, float worldX, float worldZ)
        {
            int x = WorldSampleGrid.NearestSampleFromMetres(worldX) - mask.OriginX;
            int z = WorldSampleGrid.NearestSampleFromMetres(worldZ) - mask.OriginZ;
            return mask.GetBlend(x, z);
        }
    }
}
