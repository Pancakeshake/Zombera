using System;
using System.Linq;
using Xunit;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace ZomberaOrchHub.Tests;

public sealed class ElevationCombatArenaTests
{
    [Fact]
    public void ProneMarksmanFiring_CompressedHurtboxTightSpreadGroundClearanceAndStandUp()
    {
        var traces = SwingTraceSet.CreateDefaultFallback();
        var sim = new CombatArenaSim("prone_marksman_firing", 20261128UL, traces);
        var rep = sim.RunToCompletion(2700);
        var repRepeat = new CombatArenaSim("prone_marksman_firing", 20261128UL, traces).RunToCompletion(2700);

        Assert.Equal(rep.DeterministicHash, repRepeat.DeterministicHash);
        Assert.Equal("Survivor", rep.Winner);
        Assert.True(rep.ProneHits >= 6, $"Expected >= 6 prone hits, got {rep.ProneHits}");
        Assert.Equal(0, rep.GroundClipShots);
        Assert.Equal(0, rep.ParapetClipShots);
        Assert.Equal(0, rep.FriendlyBladeHits);
        Assert.Equal(0, rep.AllyOverlapTicks);
        Assert.Equal(0, rep.PhantomHits);
        Assert.Equal(0, rep.VisualGhosts);
        Assert.Equal(0, rep.ReactionLagViolations);
        Assert.Equal(0, rep.OutOfBoundsCount);
        Assert.Equal(0, rep.NaNCount);

        var proneMarksmen = sim.Fighters.Where(f => f.Faction == CombatFaction.Survivor).ToArray();
        Assert.Equal(3, proneMarksmen.Length);
        foreach (var m in proneMarksmen)
        {
            Assert.True(m.MuzzleClearanceM >= ElevationCombatRules.ProneMinMuzzleClearanceM,
                $"Expected MuzzleClearanceM >= 0.18m on {m.Name}, got {m.MuzzleClearanceM:F2}");
            Assert.True(m.HitsLanded >= 1, $"Expected {m.Name} to land >= 1 hit");
        }

        // Verify compressed prone hurtbox (<= 0.60m vs standing 1.75m) and prone spread beats standing baseline.
        Assert.True(ElevationCombatRules.GetHurtboxHeightM(CombatStance.Prone) <= 0.60f);
        Assert.True(ElevationCombatRules.GetHurtboxHeightM(CombatStance.Prone) <
                    ElevationCombatRules.GetHurtboxHeightM(CombatStance.Standing));

        var proneSpread = ElevationCombatRules.ComputeDispersionRad(CombatStance.Prone, 75f);
        var standingSpread = ElevationCombatRules.ComputeDispersionRad(CombatStance.Standing, 75f);
        Assert.True(proneSpread < standingSpread * 0.5f,
            $"Expected prone spread ({proneSpread:F4}) to cleanly beat standing ({standingSpread:F4})");

        // Verify compressed prone projectile hurtbox avoids high standing-chest shots (y = 1.15m misses prone target).
        var pronePos = new SimVec3(0f, 0f, 0f);
        var highShot = BodyZoneContact.TestProjectileSegment(
            new SimVec3(0f, 1.15f, -3f), new SimVec3(0f, 1.15f, 3f), pronePos, true, 0f, 0.06f);
        var lowShot = BodyZoneContact.TestProjectileSegment(
            new SimVec3(0f, 0.24f, -3f), new SimVec3(0f, 0.24f, 3f), pronePos, true, 0f, 0.06f);
        Assert.False(highShot.Hit);
        Assert.True(lowShot.Hit);
    }

    [Fact]
    public void RooftopDownwardDefense_RifleBowGrenadeAndPolearmClearParapetWithSteepDownwardPitch()
    {
        var traces = SwingTraceSet.CreateDefaultFallback();
        var sim = new CombatArenaSim("rooftop_downward_defense", 20261128UL, traces);
        var rep = sim.RunToCompletion(2700);
        var repRepeat = new CombatArenaSim("rooftop_downward_defense", 20261128UL, traces).RunToCompletion(2700);

        Assert.Equal(rep.DeterministicHash, repRepeat.DeterministicHash);
        Assert.Equal("Survivor", rep.Winner);
        Assert.True(rep.RooftopDownwardHits >= 8, $"Expected >= 8 rooftop downward hits, got {rep.RooftopDownwardHits}");
        Assert.True(rep.SteepestDownwardPitchDeg <= -25f,
            $"Expected SteepestDownwardPitchDeg <= -25 deg, got {rep.SteepestDownwardPitchDeg:F1}");
        Assert.Equal(0, rep.ParapetClipShots);
        Assert.Equal(0, rep.GroundClipShots);
        Assert.Equal(0, rep.FriendlyBladeHits);
        Assert.Equal(0, rep.AllyOverlapTicks);
        Assert.Equal(0, rep.PhantomHits);
        Assert.Equal(0, rep.VisualGhosts);
        Assert.Equal(0, rep.ReactionLagViolations);
        Assert.Equal(0, rep.OutOfBoundsCount);
        Assert.Equal(0, rep.NaNCount);
        Assert.True(rep.TotalGrenadeBlasts >= 1, "Expected >= 1 rooftop grenade drop blast");

        var rifle = sim.Fighters.First(f => f.Name == "Roof_Rifle");
        var bow = sim.Fighters.First(f => f.Name == "Roof_Bow");
        var grenadier = sim.Fighters.First(f => f.Name == "Roof_Grenadier");
        var polearm = sim.Fighters.First(f => f.Name == "Roof_Polearm");

        Assert.True(rifle.HitsLanded >= 1, "Expected Roof_Rifle to land >= 1 downward hit");
        Assert.True(bow.HitsLanded >= 1, "Expected Roof_Bow to land >= 1 downward arrow hit");
        Assert.True(grenadier.HitsLanded >= 1, "Expected Roof_Grenadier to land >= 1 rooftop grenade hit");
        Assert.True(polearm.HitsLanded >= 1, "Expected Roof_Polearm to land >= 1 downward thrust hit");
        Assert.True(sim.Platforms.Count == 1 && sim.Platforms[0].TopY >= 5.0f);

        // Verify parapet-clip oracle detects an invalid shot aimed directly through the parapet wall.
        var roof = sim.Platforms[0];
        var badLowOrigin = new SimVec3(0f, roof.TopY + 0.35f, roof.ParapetEdgeZ - 0.65f);
        var badLowEnd = new SimVec3(0f, roof.TopY + 0.35f, roof.ParapetEdgeZ + 0.65f);
        Assert.True(ElevationCombatRules.TestShotClipsParapet(badLowOrigin, badLowEnd, in roof));
    }
}
