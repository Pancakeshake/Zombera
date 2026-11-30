using System;
using System.Linq;
using Xunit;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace ZomberaOrchHub.Tests;

public sealed class MountedCombatArenaTests
{
    [Fact]
    public void MountedCouchedLancePass_AllThreeMountTypesLandVelocityScaledHitsWithZeroCabinClips()
    {
        var traces = SwingTraceSet.CreateDefaultFallback();
        var sim = new CombatArenaSim("mounted_couched_lance_pass", 20261128UL, traces);
        var rep = sim.RunToCompletion(2700);
        var repRepeat = new CombatArenaSim("mounted_couched_lance_pass", 20261128UL, traces).RunToCompletion(2700);

        Assert.Equal(rep.DeterministicHash, repRepeat.DeterministicHash);
        Assert.Equal("Survivor", rep.Winner);
        Assert.True(rep.CouchedLanceHits >= 3, $"Expected >= 3 couched lance hits, got {rep.CouchedLanceHits}");
        Assert.Equal(0, rep.CabinSelfClipHits);
        Assert.Equal(0, rep.FriendlyBladeHits);
        Assert.Equal(0, rep.AllyOverlapTicks);
        Assert.Equal(0, rep.PhantomHits);
        Assert.Equal(0, rep.VisualGhosts);
        Assert.Equal(0, rep.ReactionLagViolations);
        Assert.Equal(0, rep.OutOfBoundsCount);
        Assert.Equal(0, rep.NaNCount);

        var horseRider = sim.Fighters.First(f => f.MountKind == MountKind.Horse);
        var motoRider = sim.Fighters.First(f => f.MountKind == MountKind.Motorcycle);
        var carLancer = sim.Fighters.First(f => f.MountKind == MountKind.CarPassengerRight);
        var carDriver = sim.Fighters.First(f => f.MountKind == MountKind.CarDriver);

        Assert.True(horseRider.HitsLanded >= 1, "Expected Horseback Lancer to land >= 1 hit");
        Assert.True(motoRider.HitsLanded >= 1, "Expected Motorcycle Lancer to land >= 1 hit");
        Assert.True(carLancer.HitsLanded >= 1, "Expected Car Passenger Lancer to land >= 1 hit");
        Assert.Equal(0f, carDriver.DamageTaken);

        // Velocity-scaled couched lance damage proof: v = 14 m/s strictly > v = 7 m/s in live sim and formula.
        var slowSim = CombatArenaSim.CreateCouchedLanceSpeedTrial(7.0f, 42UL, traces);
        var slowRep = slowSim.RunToCompletion(600);
        var fastSim = CombatArenaSim.CreateCouchedLanceSpeedTrial(14.0f, 42UL, traces);
        var fastRep = fastSim.RunToCompletion(600);

        Assert.True(slowRep.CouchedLanceHits >= 1);
        Assert.True(fastRep.CouchedLanceHits >= 1);
        Assert.Equal(0, slowRep.CabinSelfClipHits);
        Assert.Equal(0, fastRep.CabinSelfClipHits);

        var slowFirstHit = slowSim.Events.First(e => e.Kind == CombatEventKind.TraceHit).Damage;
        var fastFirstHit = fastSim.Events.First(e => e.Kind == CombatEventKind.TraceHit).Damage;
        Assert.True(fastFirstHit > slowFirstHit * 1.5f,
            $"Expected v=14m/s hit ({fastFirstHit:F1}) to strongly exceed v=7m/s hit ({slowFirstHit:F1})");
        Assert.True(MountedCombatRules.ComputeCouchedLanceDamage(22f, 14f) >
                    MountedCombatRules.ComputeCouchedLanceDamage(22f, 7f));
    }

    [Fact]
    public void CarWindowMeleeDriveBy_PassengerLeansOutAndSlicesWithoutCabinOrDriverClips()
    {
        var traces = SwingTraceSet.CreateDefaultFallback();
        var sim = new CombatArenaSim("car_window_melee_driveby", 20261128UL, traces);
        var maxActiveSlashLean = 0f;

        while (!sim.IsFinished && sim.Tick < 2700)
        {
            sim.Step();
            var passenger = sim.Fighters.First(f => f.MountKind == MountKind.CarPassengerRight);
            if (passenger.Phase == MeleePhase.Release && passenger.LeanOutRatio > maxActiveSlashLean)
            {
                maxActiveSlashLean = passenger.LeanOutRatio;
            }
        }

        var rep = sim.BuildReport();
        var driver = sim.Fighters.First(f => f.MountKind == MountKind.CarDriver);
        var meleePass = sim.Fighters.First(f => f.MountKind == MountKind.CarPassengerRight);

        Assert.Equal("Survivor", rep.Winner);
        Assert.True(rep.WindowMeleeHits >= 2, $"Expected >= 2 window melee hits, got {rep.WindowMeleeHits}");
        Assert.True(maxActiveSlashLean >= 0.85f, $"Expected active slash LeanOutRatio >= 0.85, got {maxActiveSlashLean:F2}");
        Assert.True(meleePass.PeakLeanOutRatio >= 0.85f);
        Assert.Equal(0, rep.CabinSelfClipHits);
        Assert.Equal(0, rep.FriendlyBladeHits);
        Assert.Equal(0f, driver.DamageTaken);
        Assert.Equal(0, rep.AllyOverlapTicks);
        Assert.Equal(0, rep.PhantomHits);
        Assert.Equal(0, rep.VisualGhosts);
        Assert.Equal(0, rep.ReactionLagViolations);
        Assert.Equal(0, rep.OutOfBoundsCount);
        Assert.Equal(0, rep.NaNCount);
    }

    [Fact]
    public void PassengerBowAndGunDriveBy_VelocityLeadArrowsAndFirearmsHitWithoutRoofOrDriverClips()
    {
        var traces = SwingTraceSet.CreateDefaultFallback();
        var sim = new CombatArenaSim("passenger_bow_and_gun_driveby", 20261128UL, traces);
        var rep = sim.RunToCompletion(2700);

        var driver = sim.Fighters.First(f => f.MountKind == MountKind.CarDriver);
        var bowArcher = sim.Fighters.First(f => f.MountedAttackMode == MountedAttackMode.PassengerBow);
        var gunner = sim.Fighters.First(f => f.MountedAttackMode == MountedAttackMode.PassengerFirearm);

        Assert.Equal("Survivor", rep.Winner);
        Assert.True(rep.DriveByProjectileHits >= 3, $"Expected >= 3 drive-by projectile hits, got {rep.DriveByProjectileHits}");
        Assert.True(bowArcher.HitsLanded >= 1, $"Expected Bow passenger to land >= 1 velocity-led arrow hit, got {bowArcher.HitsLanded}");
        Assert.True(gunner.HitsLanded >= 1, $"Expected Firearm passenger to land >= 1 hit, got {gunner.HitsLanded}");
        Assert.Equal(0, rep.CabinSelfClipHits);
        Assert.Equal(0, rep.FriendlyBladeHits);
        Assert.Equal(0f, driver.DamageTaken);
        Assert.Equal(0, rep.AllyOverlapTicks);
        Assert.Equal(0, rep.PhantomHits);
        Assert.Equal(0, rep.VisualGhosts);
        Assert.Equal(0, rep.ReactionLagViolations);
        Assert.Equal(0, rep.OutOfBoundsCount);
        Assert.Equal(0, rep.NaNCount);

        // Verify right-side firing hemisphere rejects driver-side targets and accepts right-flank targets.
        var carrier = sim.Carriers[0];
        var rightTarget = carrier.LocalToWorld(4.0f, 1.0f, 0.5f);
        var driverSideTarget = carrier.LocalToWorld(-4.0f, 1.0f, 0.5f);
        Assert.True(MountedCombatRules.IsTargetInPassengerFiringArc(bowArcher, carrier, rightTarget));
        Assert.False(MountedCombatRules.IsTargetInPassengerFiringArc(bowArcher, carrier, driverSideTarget));
    }
}
