using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;
using Zombera.World.Population;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class CombatArenaTests
{
    [Fact]
    public void DeterministicHashParity_IdenticalSeedsProduceBitExactReports()
    {
        var traces = SwingTraceSet.CreateDefaultFallback();
        var scenarios = new[] { "1v1_katana_vs_zombie", "1v1_human_duel", "1v10_crowd_lv100", "combined_arms_choke" };

        foreach (var sc in scenarios)
        {
            var rA = new CombatArenaSim(sc, 4242UL, traces).RunToCompletion(2400);
            var rB = new CombatArenaSim(sc, 4242UL, traces).RunToCompletion(2400);

            Assert.Equal(rA.DeterministicHash, rB.DeterministicHash);
            Assert.Equal(rA.TicksSimulated, rB.TicksSimulated);
            Assert.Equal(rA.TotalHits, rB.TotalHits);
            Assert.Equal(rA.TotalBlocks, rB.TotalBlocks);
            Assert.Equal(rA.TotalParries, rB.TotalParries);
            Assert.Equal(rA.Winner, rB.Winner);
            Assert.Equal(rA.SurvivorHpRemainingPct, rB.SurvivorHpRemainingPct);
        }
    }

    [Fact]
    public void SwingTraceEvaluateWorld_MatchesExactGltfYawRotation()
    {
        var traces = new SwingTraceSet();
        traces.AddOrReplace(new SwingTraceClip
        {
            ClipName = "Test_Swing",
            WeaponKind = CombatWeaponKind.Katana,
            Direction = SwingDirection.Right,
            Duration = 1.0f,
            ReleaseStart = 0.25f,
            ReleaseEnd = 0.75f,
            Samples = new[]
            {
                new SwingTraceSample(0f, 0.2f, 1.1f, 0.5f, 0.4f, 1.2f, 1.5f, 0f, 0f),
                new SwingTraceSample(1f, 0.2f, 1.1f, 0.5f, 0.4f, 1.2f, 1.5f, 0f, 0.4f)
            }
        });

        var root = new SimVec3(3f, 0f, -2f);
        foreach (var yaw in new[] { 0f, 90f, 180f, -90f, 37f })
        {
            var ok = traces.EvaluateWorld("Test_Swing", 0.5f, root, yaw, out var baseW, out var tipW, out _, out var rootVel);
            Assert.True(ok);

            var rad = yaw * SimMath.Deg2Rad;
            var sinY = SimMath.Sin(rad);
            var cosY = SimMath.Cos(rad);
            var expectedTipX = root.x + 0.4f * cosY + 1.5f * sinY;
            var expectedTipZ = root.z - 0.4f * sinY + 1.5f * cosY;

            Assert.InRange(MathF.Abs(tipW.x - expectedTipX), 0f, 1e-4f);
            Assert.InRange(MathF.Abs(tipW.y - 1.2f), 0f, 1e-4f);
            Assert.InRange(MathF.Abs(tipW.z - expectedTipZ), 0f, 1e-4f);
            Assert.InRange(MathF.Abs(baseW.y - 1.1f), 0f, 1e-4f);
            Assert.True(rootVel.Magnitude > 0.35f);
        }
    }

    [Fact]
    public void SweptCapsuleContact_DetectsHeadTorsoLegsGrazeAndWallBounce()
    {
        var defRoot = new SimVec3(0f, 0f, 1.2f);

        // Head direct hit
        var headRes = BodyZoneContact.TestSweptWeaponAgainstDefender(
            SimVec3.Zero, SimVec3.Zero,
            new SimVec3(-0.6f, 1.58f, 1.2f), new SimVec3(0.6f, 1.58f, 1.2f),
            false, defRoot, false);
        Assert.True(headRes.Hit);
        Assert.Equal(BodyZone.Head, headRes.Zone);
        Assert.True(headRes.DistanceToSurfaceM <= 0f);

        // Fast swept blade skipping across torso between prev & cur tick
        var sweptTorso = BodyZoneContact.TestSweptWeaponAgainstDefender(
            new SimVec3(-0.7f, 1.15f, 0.5f), new SimVec3(-0.7f, 1.15f, 1.6f),
            new SimVec3(0.7f, 1.15f, 0.5f), new SimVec3(0.7f, 1.15f, 1.6f),
            true, defRoot, false);
        Assert.True(sweptTorso.Hit);
        Assert.Equal(BodyZone.Torso, sweptTorso.Zone);

        // Leg hit
        var legRes = BodyZoneContact.TestSweptWeaponAgainstDefender(
            SimVec3.Zero, SimVec3.Zero,
            new SimVec3(-0.5f, 0.40f, 1.2f), new SimVec3(0.5f, 0.40f, 1.2f),
            false, defRoot, false);
        Assert.True(legRes.Hit);
        Assert.Equal(BodyZone.Legs, legRes.Zone);

        // Edge graze (torso radius 0.26 -> offset 0.30 is 0.04m outside surface <= 0.08m graze band)
        var grazeRes = BodyZoneContact.TestSweptWeaponAgainstDefender(
            SimVec3.Zero, SimVec3.Zero,
            new SimVec3(0.30f, 1.15f, 0.4f), new SimVec3(0.30f, 1.15f, 1.8f),
            false, defRoot, false);
        Assert.False(grazeRes.Hit);
        Assert.True(grazeRes.Graze);
        Assert.InRange(grazeRes.DistanceToSurfaceM, 0.01f, BodyZoneContact.GrazeBandMeters);

        // Prone defender avoids high head swing
        var proneHighMiss = BodyZoneContact.TestSweptWeaponAgainstDefender(
            SimVec3.Zero, SimVec3.Zero,
            new SimVec3(-0.6f, 1.55f, 1.2f), new SimVec3(0.6f, 1.55f, 1.2f),
            false, defRoot, true);
        Assert.False(proneHighMiss.Hit);
        Assert.False(proneHighMiss.Graze);

        // Wall intersection
        var wall = new ArenaWall(1.5f, -0.5f, 6.0f, 0.5f, 2.5f);
        Assert.True(BodyZoneContact.TestSegmentAgainstWall(
            new SimVec3(0.8f, 1.1f, 0f), new SimVec3(2.0f, 1.1f, 0f), in wall, out var hitPt));
        Assert.InRange(hitPt.x, 1.49f, 1.51f);
    }

    [Fact]
    public void MeleeStateMachine_ParryBlockGuardBreakStaggerAndGrabTransitions()
    {
        var events = new List<CombatTraceEvent>();
        var rng = new DeterministicRng(77UL);
        var atk = MeleeActionRules.CreateFighter(1, "Attacker", CombatFaction.HostileHuman, "male", CombatWeaponKind.Katana, 60f, 60f, 60f, new SimVec3(0f, 0f, 0f), 0f);
        var def = MeleeActionRules.CreateFighter(2, "Defender", CombatFaction.Survivor, "male", CombatWeaponKind.Katana, 80f, 80f, 80f, new SimVec3(0f, 0f, 1.2f), 180f);
        var contact = new BodyZoneContactResult(true, false, BodyZone.Torso, new SimVec3(0f, 1.15f, 1.1f), -0.05f, 0.21f);

        // 1. Parry within parry window -> attacker StaggerLight + defender Riposte
        atk.SwingDir = SwingDirection.Right;
        MeleeActionRules.StartGuard(def, SwingDirection.Right, nowSec: 1.0f);
        MeleeActionRules.ResolveMeleeHit(atk, def, in contact, 6.0f, 0, nowSec: 1.08f, tick: 33, rng, events);
        Assert.Equal(MeleePhase.Parry, def.Phase);
        Assert.True(def.RiposteReadyUntil > 1.08f);
        Assert.Equal(MeleePhase.StaggerLight, atk.Phase);
        Assert.Contains(events, e => e.Kind == CombatEventKind.Parried);

        // 2. Guard break when defender stamina is depleted
        events.Clear();
        atk.Phase = MeleePhase.Release;
        def.Phase = MeleePhase.Guard;
        def.GuardRaisedAt = 0.0f;
        def.Stamina = 1f;
        MeleeActionRules.ResolveMeleeHit(atk, def, in contact, 6.0f, 0, nowSec: 2.0f, tick: 60, rng, events);
        Assert.Equal(MeleePhase.GuardBroken, def.Phase);
        Assert.Contains(events, e => e.Kind == CombatEventKind.GuardBroken);

        // 3. Heavy knockdown -> Down -> GettingUp -> Ready
        events.Clear();
        MeleeActionRules.ApplyStaggerOrKnockdown(def, MeleePhase.Down, 0.30f, SimVec2.Zero, BodyZone.Head, 3.0f, 90, events, atk.Id);
        Assert.Equal(MeleePhase.Down, def.Phase);
        MeleeActionRules.AdvancePhase(def, 0.35f, 3.35f, 100, events);
        Assert.Equal(MeleePhase.GettingUp, def.Phase);
        MeleeActionRules.AdvancePhase(def, 0.90f, 4.25f, 127, events);
        Assert.Equal(MeleePhase.Ready, def.Phase);

        // 4. Zombie grab + squadmate rescue
        events.Clear();
        var zombie = MeleeActionRules.CreateFighter(3, "Zed", CombatFaction.Zombie, "female", CombatWeaponKind.ZombieLunge, 25f, 25f, 25f, new SimVec3(0f, 0f, 0.7f), 0f);
        var victim = MeleeActionRules.CreateFighter(4, "Victim", CombatFaction.Survivor, "male", CombatWeaponKind.Sword1H, 40f, 40f, 40f, new SimVec3(0f, 0f, 1.2f), 180f);
        var rescuer = MeleeActionRules.CreateFighter(5, "Rescuer", CombatFaction.Survivor, "female", CombatWeaponKind.Katana, 60f, 60f, 60f, new SimVec3(1f, 0f, 0.7f), -90f);
        var roster = new List<ArenaFighterState> { zombie, victim, rescuer };

        Assert.True(MeleeActionRules.TryStartGrab(zombie, victim, roster, 5.0f, 150, events));
        Assert.Equal(MeleePhase.Grabbing, zombie.Phase);
        Assert.Equal(MeleePhase.Grabbed, victim.Phase);
        Assert.False(MeleeActionRules.TryStartGrab(zombie, victim, roster, 5.1f, 153, events)); // D8 one-grabber rule

        MeleeActionRules.TryRescueGrabbed(rescuer, zombie, roster, 5.4f, 162, events);
        Assert.Equal(MeleePhase.Ready, victim.Phase);
        Assert.Contains(events, e => e.Kind == CombatEventKind.GrabRescue);
    }

    [Fact]
    public void AllEightScenarios_RunCleanlyWithZeroPhantomHitsZeroGhostsZeroNaN()
    {
        var traces = SwingTraceSet.CreateDefaultFallback();
        foreach (var name in CombatArenaSim.BuiltInScenarioNames)
        {
            var sim = new CombatArenaSim(name, 20261128UL, traces);
            var report = sim.RunToCompletion(2700);
            Console.WriteLine(
                $"  SCENARIO {name,-22} winner={report.Winner,-12} t={report.DurationSec,4:F1}s exch={report.TotalExchanges,3} " +
                $"hits={report.TotalHits,3} blk={report.TotalBlocks,2} par={report.TotalParries,2} grb={report.TotalGrabs} " +
                $"rsc={report.TotalRescues} wb={report.TotalWallBounces} proj={report.TotalProjectileHits} grn={report.TotalGrenadeBlasts} hash={report.DeterministicHash}");

            Assert.Equal(0, report.PhantomHits);
            Assert.Equal(0, report.VisualGhosts);
            Assert.Equal(0, report.ReactionLagViolations);
            Assert.Equal(0, report.OutOfBoundsCount);
            Assert.Equal(0, report.NaNCount);
            Assert.False(string.IsNullOrEmpty(report.DeterministicHash));

            if (name == "clip_audit")
            {
                Assert.Equal("Audit", report.Winner);
                Assert.True(report.TicksSimulated >= traces.Count * 10);
            }
            else
            {
                Assert.True(report.TotalExchanges > 0, $"Expected exchanges in {name}");
            }

            if (name == "combined_arms_choke")
            {
                Assert.True(report.TotalProjectileHits > 0, "Expected ranged hits in combined_arms_choke");
                Assert.True(report.TotalGrenadeBlasts > 0, "Expected grenade blasts in combined_arms_choke");
                Assert.Equal("Survivor", report.Winner);
            }

            if (name == "1v1_human_duel")
            {
                Assert.True(report.TotalBlocks + report.TotalParries > 0, "Expected blocks/parries in human duel");
            }
        }
    }

    [Fact]
    public void KenshiSkillMatrix_Lv1UnderperformsLv50AndLv100DominatesCrowds()
    {
        var traces = SwingTraceSet.CreateDefaultFallback();
        var matrix = CombatArenaSim.RunKenshiMatrix(traces, seedsPerCell: 20);

        Assert.Equal(0, matrix.TotalPhantomHits);
        Assert.Equal(0, matrix.TotalVisualGhosts);
        Assert.Equal(0, matrix.TotalNaNs);

        float Win(int lv, int z) => matrix.Cells.First(c => c.SkillLevel == lv && c.ZombieCount == z).WinPct;

        Console.WriteLine("KENSHI_MATRIX (Win% over 20 seeds):");
        foreach (var lv in new[] { 1, 30, 50, 100 })
        {
            var row = string.Join(" | ", new[] { 1, 3, 5, 10, 20 }.Select(z =>
            {
                var c = matrix.Cells.First(x => x.SkillLevel == lv && x.ZombieCount == z);
                return $"{z}z:{c.WinPct:F0}%({c.MedianDurationSec:F1}s)";
            }));
            Console.WriteLine($"  Lv{lv,3}: {row}");
        }

        // Kenshi skill progression guarantees aligned with docs/squad-melee-design.md §6.1:
        Assert.InRange(Win(1, 1), 15f, 80f);       // Lv1 vs 1 zombie is rough / coin-flip
        Assert.True(Win(1, 3) <= 20f, $"Expected Lv1 to lose to 3 zombies, got {Win(1, 3)}%");
        Assert.True(Win(30, 1) >= 75f, $"Expected Lv30 to beat 1 zombie, got {Win(30, 1)}%");
        Assert.True(Win(50, 3) >= 60f, $"Expected Lv50 to reliably beat 3 zombies, got {Win(50, 3)}%");
        Assert.True(Win(100, 10) >= 85f, $"Expected Lv100 to beat 10 zombies, got {Win(100, 10)}%");
        Assert.True(Win(100, 20) >= 70f, $"Expected Lv100 to defeat 20 zombies, got {Win(100, 20)}%");

        var avgLv1 = matrix.Cells.Where(c => c.SkillLevel == 1).Average(c => c.WinPct);
        var avgLv50 = matrix.Cells.Where(c => c.SkillLevel == 50).Average(c => c.WinPct);
        var avgLv100 = matrix.Cells.Where(c => c.SkillLevel == 100).Average(c => c.WinPct);
        Assert.True(avgLv1 < avgLv50 && avgLv50 < avgLv100,
            $"Expected monotonic skill curve Lv1({avgLv1:F1}) < Lv50({avgLv50:F1}) < Lv100({avgLv100:F1})");
    }

    [Fact]
    public void SwingTraceJsonLoader_ParsesRealSchemaAndMergesWithFallback()
    {
        const string sampleJson = """
        {
          "version": 1,
          "source": "blender-provisional",
          "sampleRateHz": 30,
          "clips": {
            "UAL_Sword_Light_A": {
              "id": "UAL_Sword_Light_A",
              "pack": "ual_combat",
              "category": "attack",
              "weaponKind": "Katana",
              "loop": false,
              "duration": 0.667,
              "releaseStart": 0.25,
              "releaseEnd": 0.65,
              "direction": "Right",
              "peakHandSpeed": 8.4,
              "reachM": 1.62,
              "rootLungeZ": 0.18,
              "uprightOk": true,
              "samples": [
                { "t": 0.0, "bx": -0.2, "by": 1.1, "bz": 0.3, "tx": -0.6, "ty": 1.2, "tz": 0.6, "rx": 0.0, "rz": 0.0 },
                { "t": 0.5, "bx": 0.0, "by": 1.15, "bz": 0.6, "tx": 0.0, "ty": 1.15, "tz": 1.62, "rx": 0.0, "rz": 0.18 },
                { "t": 1.0, "bx": 0.3, "by": 1.05, "bz": 0.3, "tx": 0.7, "ty": 1.0, "tz": 0.5, "rx": 0.0, "rz": 0.18 }
              ]
            }
          }
        }
        """;

        var merged = SwingTraceJsonLoader.LoadFromJson(sampleJson, mergeWithFallback: true);
        Assert.True(merged.Count > 20);
        Assert.True(merged.TryGet("UAL_Sword_Light_A", out var clip));
        Assert.Equal(3, clip.Samples.Length);
        Assert.InRange(clip.PeakHandSpeed, 8.3f, 8.5f);
        Assert.Equal(SwingDirection.Right, clip.Direction);

        var fallback = SwingTraceJsonLoader.LoadOrFallback(@"A:\Zombera\nonexistent-swing-traces.json");
        Assert.True(fallback.Count > 20);
    }

    [Fact]
    public void SquadFormationScenarios_ZeroFriendlyFireZeroOverlapWithSecondRankAndFlanks()
    {
        var traces = SwingTraceSet.CreateDefaultFallback();
        var scenarios = new[] { "squad_phalanx_vs_horde", "squad_circle_surrounded", "squad_4v4_raider_brawl" };

        foreach (var sc in scenarios)
        {
            var r = new CombatArenaSim(sc, 20261128UL, traces).RunToCompletion(2700);
            var rRepeat = new CombatArenaSim(sc, 20261128UL, traces).RunToCompletion(2700);

            Assert.Equal(r.DeterministicHash, rRepeat.DeterministicHash);
            Assert.Equal(0, r.FriendlyBladeHits);
            Assert.Equal(0, r.AllyOverlapTicks);
            Assert.True(r.MinAllySepM >= 0.72f, $"Expected MinAllySepM >= 0.72m in {sc}, got {r.MinAllySepM:F2}");
            Assert.Equal(0, r.PhantomHits);
            Assert.Equal(0, r.VisualGhosts);
            Assert.Equal(0, r.ReactionLagViolations);
            Assert.Equal(0, r.OutOfBoundsCount);
            Assert.Equal(0, r.NaNCount);
            Assert.True(r.TotalExchanges > 0, $"Expected melee exchanges in {sc}");

            if (sc == "squad_phalanx_vs_horde")
            {
                Assert.True(r.SecondRankPolearmHits >= 2, $"Expected >= 2 second-rank polearm hits in {sc}, got {r.SecondRankPolearmHits}");
                Assert.True(r.FormationRmsDriftM <= 0.35f, $"Expected tight phalanx FormationRmsDriftM <= 0.35m in {sc}, got {r.FormationRmsDriftM:F2}");

                var midSim = new CombatArenaSim(sc, 42UL, traces);
                for (var t = 0; t < 128 && !midSim.IsFinished; t++) midSim.Step();
                var midRep = midSim.BuildReport();
                Assert.True(midRep.FormationRmsDriftM <= 0.28f, $"Expected SPW F128 sustained-contact RMS <= 0.28m, got {midRep.FormationRmsDriftM:F3}");
                Assert.True(midRep.SecondRankPolearmHits >= 2, $"Expected SPW F128 second-rank polearm hits >= 2, got {midRep.SecondRankPolearmHits}");
            }
            else if (sc == "squad_circle_surrounded")
            {
                Assert.True(r.FormationRmsDriftM <= 1.25f, $"Expected FormationRmsDriftM <= 1.25m in {sc}, got {r.FormationRmsDriftM:F2}");
            }
            else if (sc == "squad_4v4_raider_brawl")
            {
                Assert.True(r.FlankHits >= 1, $"Expected flank hits in {sc}, got {r.FlankHits}");
                Assert.True(r.TotalBlocks + r.TotalParries >= 1, $"Expected blocks/parries in {sc}");
                Assert.True(r.FormationRmsDriftM <= 0.75f, $"Expected advancing wedge FormationRmsDriftM <= 0.75m in {sc}, got {r.FormationRmsDriftM:F2}");
            }
        }
    }

    [Fact]
    public void FormationTacticalAdvantage_PhalanxAndCircleOutperformScatteredOverFiveSeeds()
    {
        var traces = SwingTraceSet.CreateDefaultFallback();
        var seeds = new ulong[] { 42UL, 101UL, 202UL, 303UL, 404UL };

        AssertFormationOutperformsUnformed("squad_phalanx_vs_horde", seeds, traces, requireSecondRankPolearm: true);
        AssertFormationOutperformsUnformed("squad_circle_surrounded", seeds, traces, requireSecondRankPolearm: false);
    }

    private static void AssertFormationOutperformsUnformed(
        string scenario,
        ulong[] seeds,
        SwingTraceSet traces,
        bool requireSecondRankPolearm)
    {
        var formedSurv = 0f;
        var formedHp = 0f;
        var formedRms = 0f;
        var unformedSurv = 0f;
        var unformedHp = 0f;
        var secondRankHits = 0;

        foreach (var seed in seeds)
        {
            var rf = new CombatArenaSim(scenario, seed, traces).RunToCompletion(2700);
            var ru = CombatArenaSim.CreateUnformedSquadTrial(scenario, seed, traces).RunToCompletion(2700);

            Assert.Equal(0, rf.FriendlyBladeHits);
            Assert.Equal(0, rf.AllyOverlapTicks);
            Assert.Equal(0, rf.PhantomHits);
            Assert.Equal(0, rf.VisualGhosts);
            Assert.Equal(0, rf.NaNCount);
            Assert.True(rf.FormationRmsDriftM <= 1.25f, $"{scenario} seed={seed} rms={rf.FormationRmsDriftM:F2}");

            formedSurv += rf.SurvivorSurvivalPct;
            formedHp += rf.SurvivorHpRemainingPct;
            formedRms += rf.FormationRmsDriftM;
            secondRankHits += rf.SecondRankPolearmHits;
            unformedSurv += ru.SurvivorSurvivalPct;
            unformedHp += ru.SurvivorHpRemainingPct;
        }

        var n = (float)seeds.Length;
        var avgFormedSurv = formedSurv / n;
        var avgFormedHp = formedHp / n;
        var avgUnformedSurv = unformedSurv / n;
        var avgUnformedHp = unformedHp / n;

        Console.WriteLine(
            $"  TACTICAL {scenario,-24} FORMED surv={avgFormedSurv:F1}% hp={avgFormedHp:F1}% rms={formedRms / n:F2}m r2Pole={secondRankHits} " +
            $"| UNFORMED surv={avgUnformedSurv:F1}% hp={avgUnformedHp:F1}%");

        Assert.True(avgFormedSurv > avgUnformedSurv,
            $"{scenario}: expected formed avgSurv({avgFormedSurv:F1}%) > unformed({avgUnformedSurv:F1}%)");
        Assert.True(avgFormedHp > avgUnformedHp,
            $"{scenario}: expected formed avgHp({avgFormedHp:F1}%) > unformed({avgUnformedHp:F1}%)");
        if (requireSecondRankPolearm)
        {
            Assert.True(secondRankHits >= seeds.Length, $"Expected >= {seeds.Length} second-rank polearm hits, got {secondRankHits}");
        }
    }

    [Fact]
    public void DeadFightersAdvanceDeathClipToFloorAndPerSexTracesEvaluateCleanly()
    {
        var events = new List<CombatTraceEvent>();
        var victim = MeleeActionRules.CreateFighter(1, "Fallen", CombatFaction.Survivor, "female",
            CombatWeaponKind.Katana, 60f, 60f, 60f, SimVec3.Zero, 0f);
        MeleeActionRules.MarkDead(victim, null, 2.0f, 60, events);
        Assert.Equal(MeleePhase.Dead, victim.Phase);
        Assert.Equal("KI_Death_1", victim.ActiveClip);
        Assert.Equal(0f, victim.ClipNormTime);

        for (var i = 0; i < 45; i++)
        {
            MeleeActionRules.AdvancePhase(victim, CombatArenaSim.FixedDt, 2.0f + (i + 1) * CombatArenaSim.FixedDt, 61 + i, events);
        }

        Assert.Equal(MeleePhase.Dead, victim.Phase);
        Assert.Equal(1f, victim.ClipNormTime);
        Assert.Equal(1f, victim.DownProgress01);

        var traces = new SwingTraceSet();
        traces.AddOrReplace(new SwingTraceClip
        {
            ClipName = "KI_Pole_Attack_1",
            WeaponKind = CombatWeaponKind.Polearm,
            Duration = 1.0f,
            Samples = new[] { new SwingTraceSample(0f, 0f, 1.0f, 0f, 0f, 1.0f, 1.5f, 0f, 0f) },
            FemaleSamples = new[] { new SwingTraceSample(0f, 0f, 0.92f, 0f, 0f, 0.92f, 1.45f, 0f, 0f) }
        });
        traces.EvaluateWorldForSex("KI_Pole_Attack_1", "male", 0.5f, SimVec3.Zero, 0f, out _, out var mTip, out _, out _);
        traces.EvaluateWorldForSex("KI_Pole_Attack_1", "female", 0.5f, SimVec3.Zero, 0f, out _, out var fTip, out _, out _);
        Assert.InRange(MathF.Abs(mTip.y - 1.0f), 0f, 1e-4f);
        Assert.InRange(MathF.Abs(fTip.y - 0.92f), 0f, 1e-4f);
    }
}
