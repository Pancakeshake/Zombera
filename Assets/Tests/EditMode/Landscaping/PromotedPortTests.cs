// L2b promoted adapters: drives the REAL LandscapeWorkHandler and the REAL pure Zombera.Jobs.JobBoard
// through LandscapeJobBoardAdapter, plus the pure structure-protection and tool-mapping adapters.
// Unity shells (witness/perception, HouseRegistry, equipment) stay compile-checked by the live overlay;
// their behaviour is exercised here through the ports the handler sees.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Building;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;
using Zombera.World.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class PromotedPortTests
    {
        [Test]
        public void JobBoardAdapter_DrivesTheRealBoard_AndCommitsEveryUnit()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);
            LandscapeJob job = harness.StartJob(Order(8f, 16f, 0.125f), 0f, new long[] { 1, 2 });
            Assert.Greater(job.UnitCount, 1, "the order must contain more than one work unit");

            var board = new JobBoard();
            var adapter = new LandscapeJobBoardAdapter(harness.Context);
            JobId id = Post(board, job, 2);
            adapter.Register(id.Value, harness.Handler);
            board.RegisterHandler(LandscapeJobBoardAdapter.JobTypeId, adapter);

            var roster = Roster(2);
            Assert.AreEqual(2, ClaimAll(board, id, roster));
            Assert.IsTrue(Advance(board, id, roster, 60f, 40, out _), "the board job did not finish");

            Assert.AreEqual(job.UnitCount, harness.Handler.UnitCommitCount);
            Assert.IsTrue(job.Completed);
            Assert.IsFalse(board.TryGetJob(id, out _), "a completed job must leave the board");
            Assert.Greater(surface.WriteCount, 0);
        }

        [Test]
        public void JobBoardAdapter_NoHandler_RefusesWithoutClaimingOrThrowing()
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);
            LandscapeJob job = harness.StartJob(Order(4f, 4f, 0.125f), 0f, new long[] { 1 });
            var board = new JobBoard();
            var adapter = new LandscapeJobBoardAdapter(harness.Context);
            JobId id = Post(board, job, 1);
            board.RegisterHandler(LandscapeJobBoardAdapter.JobTypeId, adapter);
            var roster = Roster(1);

            Assert.AreEqual(0, ClaimAll(board, id, roster));
            Assert.IsTrue(board.TryGetJob(id, out JobView view));
            Assert.AreEqual(WorkResult.Blocked, adapter.Tick(roster[0], in view, 60f));
            Assert.AreEqual(0, harness.Handler.UnitCommitCount);
        }

        [Test]
        public void AllPortsNull_DigStillCommits_StoneRefusesCleanly()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var registry = new LandscapeTileRegistry(world, 1);
            var queue = new TerrainEditQueue(world);
            var context = new LandscapeHandlerContext
            {
                Surfaces = world,
                Queue = queue,
                Registry = registry,
            };

            Assert.DoesNotThrow(() =>
            {
                LandscapeJob dig = LandscapeJob.Create(11, Order(4f, 4f, 0.125f), Limits(), world);
                var handler = new LandscapeWorkHandler(dig, context);
                var board = new JobBoard();
                var adapter = new LandscapeJobBoardAdapter(context);
                JobId id = Post(board, dig, 1);
                adapter.Register(id.Value, handler);
                board.RegisterHandler(LandscapeJobBoardAdapter.JobTypeId, adapter);
                var roster = Roster(1);
                Assert.AreEqual(1, ClaimAll(board, id, roster));
                Assert.IsTrue(Advance(board, id, roster, 60f, 20, out _));
                Assert.AreEqual(dig.UnitCount, handler.UnitCommitCount);
            });

            int writesBeforeStone = surface.WriteCount;
            Assert.DoesNotThrow(() =>
            {
                LandscapeJob stone = LandscapeJob.Create(12, StoneOrder(), Limits(), world);
                var handler = new LandscapeWorkHandler(stone, context);
                var board = new JobBoard();
                var adapter = new LandscapeJobBoardAdapter(context);
                JobId id = Post(board, stone, 1);
                adapter.Register(id.Value, handler);
                board.RegisterHandler(LandscapeJobBoardAdapter.JobTypeId, adapter);
                var roster = Roster(1);
                Assert.AreEqual(1, ClaimAll(board, id, roster));
                Assert.IsFalse(Advance(board, id, roster, 60f, 20, out _), "stone without a break tool must not finish");
                Assert.AreEqual(0, handler.UnitCommitCount);
            });

            Assert.AreEqual(writesBeforeStone, surface.WriteCount, "a refused stone job must not write");
        }

        [Test]
        public void Dig_DepositsOncePerCommit_AndCountsOverflowAsSpoil()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);
            var capped = new CappedMaterialPort { Capacity = 50 };
            harness.Context.Material = capped;
            LandscapeJob job = harness.StartJob(Order(8f, 16f, 0.125f), 0f, new long[] { 1, 2 });

            var board = new JobBoard();
            var adapter = new LandscapeJobBoardAdapter(harness.Context);
            JobId id = Post(board, job, 2);
            adapter.Register(id.Value, harness.Handler);
            board.RegisterHandler(LandscapeJobBoardAdapter.JobTypeId, adapter);
            var roster = Roster(2);
            ClaimAll(board, id, roster);
            Assert.IsTrue(Advance(board, id, roster, 60f, 40, out _));

            Assert.AreEqual(harness.Handler.UnitCommitCount, capped.DepositCalls,
                            "one TryAdd pass per committed unit");
            Assert.AreEqual(capped.Accepted + job.SpoilUnits, job.Yield.DirtUnits,
                            "every yielded unit is either stored or counted as spoil");
            Assert.Greater(job.SpoilUnits, 0);
            Assert.Greater(surface.WriteCount, 0);
        }

        [Test]
        public void Raise_NoDirt_PausesWithNoPartialWrite_ThenResumes()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);
            harness.Material.DirtStock = 0;
            LandscapeJob job = harness.StartJob(RaiseOrder(8f, 8f, 0.25f), 0f, new long[] { 1 });

            var board = new JobBoard();
            var adapter = new LandscapeJobBoardAdapter(harness.Context);
            JobId id = Post(board, job, 1);
            adapter.Register(id.Value, harness.Handler);
            board.RegisterHandler(LandscapeJobBoardAdapter.JobTypeId, adapter);
            var roster = Roster(1);
            ClaimAll(board, id, roster);

            Assert.IsFalse(Advance(board, id, roster, 60f, 4, out _), "a dirt-starved raise must not finish");
            Assert.IsTrue(board.TryGetJob(id, out JobView blocked), "the parked job still exists");
            Assert.AreEqual(JobState.Blocked, blocked.State, "no progress for 2 game-hours parks the job");
            Assert.AreEqual(0, surface.WriteCount);
            Assert.AreEqual(0, harness.Handler.UnitCommitCount);
            Assert.Greater(harness.Material.TakeAttempts.Count, 0);
            Assert.AreEqual(0, harness.Material.TotalTaken(), "a short take must not leave negative stock");

            harness.Material.DirtStock = 5000;
            Assert.IsTrue(board.Unblock(id), "unblock accepted");
            Assert.AreEqual(1, ClaimAll(board, id, roster), "the worker reclaims the parked job");
            Assert.IsTrue(Advance(board, id, roster, 60f, 40, out _),
                          "resumed raise finished; done=" + harness.Handler.DoneCount +
                          " commits=" + harness.Handler.UnitCommitCount +
                          " taken=" + job.DirtTakenUnits +
                          " attempts=" + harness.Material.TakeAttempts.Count +
                          " state=" + StateOf(board, id));
            Assert.AreEqual(job.UnitCount, harness.Handler.UnitCommitCount);
            Assert.Greater(surface.WriteCount, 0);
        }

        [Test]
        public void Witness_OnePerCommitOnForeignLot_NoneOnPlayerLot()
        {
            Assert.AreEqual(CommitsWithWitness(false), ReportsWithWitness(false));
            Assert.AreEqual(0, ReportsWithWitness(true));
        }

        [Test]
        public void StructureProtection_StampsFootprint_AndExcludesItsOwnPad()
        {
            var registry = new StructureRegistryModel();
            registry.Add(new StructureId(7), new Vec3(500f, 0f, 500f),
                         new Footprint2D(new Vec2(500f, 500f), 3f, 3f, 0f));
            registry.Add(new StructureId(8), new Vec3(512f, 0f, 500f),
                         new Footprint2D(new Vec2(512f, 500f), 3f, 3f, 0f));
            var rect = new HeightPatch(256, 256, 8, 1);

            var mask = new ProtectionMask(256, 256, 8, 1);
            new StructureProtectionSource(registry).Stamp(mask, rect);
            Assert.AreEqual(1f, mask.GetBlend(0, 0), "the first structure's footprint is protected");
            Assert.AreEqual(1f, mask.GetBlend(6, 0), "the second structure's footprint is protected");
            Assert.AreEqual(0f, mask.GetBlend(4, 0), "the gap between the structures stays free");

            var ownPad = new ProtectionMask(256, 256, 8, 1);
            new StructureProtectionSource(registry, new StructureId(7)).Stamp(ownPad, rect);
            Assert.AreEqual(0f, ownPad.GetBlend(0, 0), "the piece being placed is excluded for its own pad");
            Assert.AreEqual(1f, ownPad.GetBlend(6, 0), "other structures are still protected");
        }

        [Test]
        public void ToolMapping_UsesTagsAndTier_NeverDefId()
        {
            ItemDef shovel = Def("tool_shovel_steel", 2, "tool_dig");
            ToolInfo dig = ToolQueryMapping.FromDef(shovel, 3);
            Assert.IsTrue(dig.HasDig);
            Assert.AreEqual(2, dig.DigTier);
            Assert.IsFalse(dig.HasBreak);
            Assert.AreEqual(3, dig.Quality);

            ItemDef pick = Def("tool_pickaxe", 1, "tool_break");
            ToolInfo breaking = ToolQueryMapping.FromDef(pick, 0);
            Assert.IsTrue(breaking.HasBreak);
            Assert.AreEqual(1, breaking.BreakTier);
            Assert.IsFalse(breaking.HasDig);

            ToolInfo material = ToolQueryMapping.FromDef(Def("mat_dirt", 0, "material"), 0);
            Assert.IsFalse(material.HasDig);
            Assert.IsFalse(material.HasBreak);
            Assert.AreEqual(ToolInfo.Hands.DigTier, material.DigTier);
        }

        [Test]
        public void ToolRate_TierSelectsTheRate_NoToolIsHands()
        {
            Assert.AreEqual(0, CommitsAt(ToolInfo.Hands, 1.01f));
            Assert.AreEqual(0, CommitsAt(new ToolInfo(true, 0, false, 0, 1), 1.01f));
            Assert.AreEqual(1, CommitsAt(new ToolInfo(true, 1, false, 0, 1), 1.01f));
            Assert.AreEqual(1, CommitsAt(new ToolInfo(true, 2, false, 0, 1), 0.9f));
        }

        [Test]
        public void Xp_FlowsThroughSink_AndAntiFarmScalesTheSecondJob()
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);

            float first = RunXpJob(harness, 0f);
            Assert.Greater(first, 0f);
            float second = RunXpJob(harness, 5f);
            Assert.Greater(second, 0f);
            Assert.Less(second, first, "a second job on the same cell within 24 h pays the next falloff");
            Assert.That(second / first, Is.InRange(0.55f, 0.65f), "the first revisit pays 60%");
        }

        [Test]
        public void Wear_ConsumesOneUsePerWorkedGameHour()
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            harness.Tools.Set(1, new ToolInfo(true, 1, false, 0, 1));
            harness.StartJob(Order(8f, 16f, 0.125f), 0f, new long[] { 1 });
            Assert.IsTrue(harness.Handler.TryGetWorkPoint(1, out _, out _, out _));
            for (int i = 0; i < 3; i++)
            {
                harness.Handler.Tick(1, 60f, 0.1f, 0f, 0f);
            }

            Assert.AreEqual(3, harness.Tools.Wears.Count);
            Assert.AreEqual(1, harness.Tools.Wears[0].Uses);
            Assert.AreEqual(1L, harness.Tools.Wears[0].WorkerId);
        }

        // ── helpers ───────────────────────────────────────────────────────────────────────────

        private static LandscapeOrder Order(float width, float height, float depth)
        {
            return new LandscapeOrder(0, 0, LandscapeOp.Lower,
                                      BrushShape.Rect(500f, 500f, width, height, 0f, 0.5f),
                                      OpParams.Lower(depth));
        }

        private static LandscapeOrder RaiseOrder(float width, float height, float amount)
        {
            return new LandscapeOrder(0, 0, LandscapeOp.Raise,
                                      BrushShape.Rect(500f, 500f, width, height, 0f, 0.5f),
                                      OpParams.Raise(amount));
        }

        private static LandscapeOrder StoneOrder()
        {
            return new LandscapeOrder(0, 0, LandscapeOp.Lower,
                                      BrushShape.Rect(500f, 500f, 4f, 4f, 0f, 0.5f),
                                      OpParams.Lower(0.5f), true, SurfaceFamily.Rock);
        }

        private static LandscapeLimits Limits() => LandscapeLimits.FromEased(0f);

        private static void SetupShovels(LandscapeTestHarness harness)
        {
            for (long worker = 1; worker <= 4; worker++)
            {
                harness.Tools.Set(worker, new ToolInfo(true, 1, false, 0, 1));
            }
        }

        private static List<TestJobWorker> Roster(int count)
        {
            var roster = new List<TestJobWorker>(count);
            for (int i = 1; i <= count; i++)
            {
                roster.Add(new TestJobWorker(i, 500f, 500f));
            }

            return roster;
        }

        private static JobId Post(JobBoard board, LandscapeJob job, int maxWorkers)
        {
            var spec = new JobSpec
            {
                TypeId = LandscapeJobBoardAdapter.JobTypeId,
                ColumnId = JobColumns.Landscape,
                Position = new JobVec2(job.Brush.CentreX, job.Brush.CentreZ),
                Radius = 8f,
                WorkAmount = job.WorkAmountGameMinutes,
                SkillKey = JobColumns.SkillKeyOf(JobColumns.Landscape),
                MaxWorkers = maxWorkers,
                Outdoor = true,
                Noise = NoiseClass.Normal,
            };
            return board.Post(in spec);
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
                                    float minutesPerStep, int maxSteps, out float endHour)        {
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

        private static string StateOf(JobBoard board, JobId id)
        {
            return board.TryGetJob(id, out JobView view) ? view.State + "/" + view.Progress01 : "gone";
        }

        private static int CommitsAt(ToolInfo tool, float factor)
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            harness.Tools.Set(1, tool);
            LandscapeJob job = harness.StartJob(Order(4f, 4f, 0.125f), 0f, new long[] { 1 });
            Assert.IsTrue(harness.Handler.TryGetWorkPoint(1, out _, out _, out _));
            int unit = harness.Handler.GetClaimedUnit(1);
            VolumeResult volume = job.Plan.MeasureUnit(unit);
            float required = WorkRates.WorkAmountGameMinutes(volume.CutM3, volume.FillM3,
                                                             LandscapeOp.Lower, 0f);
            harness.Handler.Tick(1, required * factor, 0.1f, 0f, 0f);
            return harness.Handler.UnitCommitCount;
        }

        private static int ReportsWithWitness(bool playerOwned)
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);
            var lot = new PlayerAwareLandQuery();
            lot.SetLot(0f, 1000f, 0f, 1000f, playerOwned);
            harness.Context.ForeignLand = lot;
            LandscapeJob job = harness.StartJob(Order(8f, 16f, 0.125f), 0f, new long[] { 1, 2 });
            var board = new JobBoard();
            var adapter = new LandscapeJobBoardAdapter(harness.Context);
            JobId id = Post(board, job, 2);
            adapter.Register(id.Value, harness.Handler);
            board.RegisterHandler(LandscapeJobBoardAdapter.JobTypeId, adapter);
            var roster = Roster(2);
            ClaimAll(board, id, roster);
            Assert.IsTrue(Advance(board, id, roster, 60f, 40, out _));
            return harness.Witness.Reports.Count;
        }

        private static int CommitsWithWitness(bool playerOwned)
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);
            var lot = new PlayerAwareLandQuery();
            lot.SetLot(0f, 1000f, 0f, 1000f, playerOwned);
            harness.Context.ForeignLand = lot;
            LandscapeJob job = harness.StartJob(Order(8f, 16f, 0.125f), 0f, new long[] { 1, 2 });
            var board = new JobBoard();
            var adapter = new LandscapeJobBoardAdapter(harness.Context);
            JobId id = Post(board, job, 2);
            adapter.Register(id.Value, harness.Handler);
            board.RegisterHandler(LandscapeJobBoardAdapter.JobTypeId, adapter);
            var roster = Roster(2);
            ClaimAll(board, id, roster);
            Assert.IsTrue(Advance(board, id, roster, 60f, 40, out _));
            return harness.Handler.UnitCommitCount;
        }

        private static float RunXpJob(LandscapeTestHarness harness, float startHour)
        {
            LandscapeJob job = harness.StartJob(Order(8f, 16f, 0.125f), 0f, new long[] { 1 });
            float hour = startHour;
            float sinkBefore = harness.Xp.Total();
            var board = new JobBoard();
            var adapter = new LandscapeJobBoardAdapter(harness.Context, () => 0f, () => hour, () => 0.1f);
            JobId id = Post(board, job, 1);
            adapter.Register(id.Value, harness.Handler);
            board.RegisterHandler(LandscapeJobBoardAdapter.JobTypeId, adapter);
            var roster = Roster(1);
            ClaimAll(board, id, roster);
            Assert.IsTrue(Advance(board, id, roster, 60f, 40, out hour));
            Assert.Greater(harness.Xp.Grants.Count, 0);
            Assert.AreEqual(job.TotalXp, harness.Xp.Total() - sinkBefore, 0.001f,
                            "every ledger grant reaches the sink");
            return job.TotalXp;
        }

        private static ItemDef Def(string id, int tier, string tag)
        {
            return new ItemDef(id, id, ItemCategory.Material, new[] { tag }, 1f, 1f, false, 1, 100, tier,
                               1, string.Empty, string.Empty, 0f, EquipSlotHint.Tool);
        }
    }
}
