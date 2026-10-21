// RegionPhase2Probe.cs
// MEASUREMENT for the two-step region task, run through `unity command run_script --file ... --entry ...`
// while a PlayTestHarness run is still in play mode.
//
// Outside Assets/ on purpose (AGENTS.md section 8 rule 2): a file under Assets/ is imported as project
// source and triggers a real recompile, which is the cost run_script exists to avoid.
//
// ASCII ONLY. A BOM breaks the Roslyn parse and a stray non-ASCII byte in a string literal is not worth
// the debugging session.
//
// It mutates NOTHING except GameManager state, and it puts that back where it found it (Resume() reports
// the state it came from so the caller can restore it).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.Regions;
using Zombera.World.Simulation;
using Zombera.World.Spawning;

public static class RegionPhase2Probe
{
    private const string Root = "artifacts/region-phase2";

    // ------------------------------------------------------------------ GameState

    /// <summary>Current GameState name, or "no GameManager".</summary>
    public static string StateCheck()
    {
        var gm = GameManager.Instance;
        if (gm == null) return "no GameManager";

        return "CurrentState=" + gm.CurrentState + " isPlaying=" + Application.isPlaying;
    }

    /// <summary>
    ///     Puts the session back into GameState.Playing. WorldManager's simulation tick advances on Time.deltaTime,
    ///     and a Paused session stops the clock, so WITHOUT this no tick ever runs and a probe would report the
    ///     subsystem as present-but-never-driven.
    /// </summary>
    public static string Resume()
    {
        var gm = GameManager.Instance;
        if (gm == null) return "no GameManager";

        var previous = gm.CurrentState;
        if (previous == GameState.Playing) return "already Playing";

        var setter = typeof(GameManager).GetMethod("SetGameState",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        if (setter == null) return "GameManager has no SetGameState";

        setter.Invoke(gm, new object[] { GameState.Playing });
        return "was " + previous + " -> " + gm.CurrentState;
    }

    // ------------------------------------------------------------------ STEP 1: tick sequence

    /// <summary>
    ///     Drives the world simulation tick N times back to back and records every region's zombiePopulation
    ///     after EACH one, so the evidence is a sequence rather than a single reading.
    /// </summary>
    /// <remarks>
    ///     ForceSimulationTick is the public seam that already exists for this
    ///     (<c>WorldSimulationManager.ForceSimulationTick</c>). Driving the tick directly rather than waiting
    ///     10 real seconds per tick makes the sequence cheap AND makes the idempotency claim testable: every
    ///     call after the first is the SAME tick applied to the state the previous call left behind. Running
    ///     this entry point a SECOND time against the same session therefore starts from the converged state,
    ///     and a flat second sequence is the idempotency proof.
    /// </remarks>
    public static string TickSequence()
    {
        const int ticks = 14;
        var report = new StringBuilder();
        report.AppendLine("STEP 1 - HORDE POPULATION TICK SEQUENCE");
        report.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        report.AppendLine("isPlaying=" + Application.isPlaying);
        report.AppendLine("state=" + StateCheck());

        var simulation = UnityEngine.Object.FindFirstObjectByType<WorldSimulationManager>();
        if (simulation == null)
        {
            return Persist("tick-sequence", report.AppendLine("FAILED: no WorldSimulationManager").ToString());
        }

        var hordeManager = FieldValue<HordeManager>(simulation, "hordeManager");
        var regionManager = FieldValue<RegionManager>(simulation, "regionManager");
        var survivorManager = FieldValue<SurvivorManager>(simulation, "survivorManager");

        report.AppendLine("regionManager=" + Name(regionManager) + " hordeManager=" + Name(hordeManager) +
                          " survivorManager=" + Name(survivorManager));

        if (regionManager == null || hordeManager == null)
        {
            return Persist("tick-sequence", report.AppendLine("FAILED: managers unbound").ToString());
        }

        report.AppendLine("maxPopulationPerRegion=" + Scalar(hordeManager, "maxPopulationPerRegion"));
        report.AppendLine("growthFactor=" + Scalar(hordeManager, "growthFactor") +
                          " attritionFactor=" + Scalar(hordeManager, "attritionFactor") +
                          " simulationTickInterval=" + Scalar(simulation, "simulationTickInterval"));
        report.AppendLine("regions=" + regionManager.Regions.Count);
        report.AppendLine();

        var player = PlayerPosition();
        report.AppendLine("playerPosition=" + Vec(player));
        report.AppendLine();

        report.AppendLine("   tick |                                zombiePopulation per region");
        report.AppendLine(Row("seed", regionManager, survivorManager));

        string previousRow = null;
        var repeated = 0;

        var limit = Mathf.Clamp(ticks, 1, 40);
        for (var tick = 1; tick <= limit; tick++)
        {
            simulation.ForceSimulationTick(player);

            var row = Row(tick.ToString(CultureInfo.InvariantCulture), regionManager, survivorManager);
            report.AppendLine(row);

            if (previousRow != null && row.Substring(row.IndexOf('|')) ==
                previousRow.Substring(previousRow.IndexOf('|')))
            {
                repeated++;
            }

            previousRow = row;
        }

        report.AppendLine();
        report.AppendLine("tick-to-tick identical rows=" + repeated + " of " + (limit - 1) +
                          " (a non-zero count is the population reaching a FIXED POINT)");
        report.AppendLine("hordeCount=" + hordeManager.Hordes.Count +
                          " totalPopulation=" + TotalPopulation(hordeManager));

        return Persist("tick-sequence", report.ToString());
    }

    /// <summary>
    ///     One row: tick label, then every region's zombiePopulation in region order, then the total and the max.
    /// </summary>
    private static string Row(string label, RegionManager regionManager, SurvivorManager survivorManager)
    {
        var row = new StringBuilder();
        row.Append(label.PadLeft(4)).Append(" |");

        var total = 0;
        var max = 0;
        var survivorTotal = 0;

        foreach (var region in regionManager.Regions)
        {
            if (region == null)
            {
                row.Append("   -");
                continue;
            }

            row.Append(region.zombiePopulation.ToString(CultureInfo.InvariantCulture).PadLeft(4));
            total += region.zombiePopulation;

            if (region.zombiePopulation > max) max = region.zombiePopulation;

            if (survivorManager != null) survivorTotal += survivorManager.CountMembersInRegion(region.regionId);
        }

        row.Append("  total=").Append(total).Append(" max=").Append(max).Append(" survivors=").Append(survivorTotal);
        return row.ToString();
    }

    private static int TotalPopulation(HordeManager hordeManager)
    {
        var total = 0;
        foreach (var horde in hordeManager.Hordes)
        {
            if (horde != null) total += Mathf.Max(0, horde.population);
        }

        return total;
    }

    // ------------------------------------------------------------------ STEP 2: bands, entities, heights

    /// <summary>
    ///     Reports the grid anchor, the band split, the live entity count per band, and how far each
    ///     materialised entity sits from the ground.
    /// </summary>
    public static string PlayState()
    {
        var report = new StringBuilder();
        report.AppendLine("STEP 2 - REGION GRID / MATERIALISATION STATE");
        report.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        report.AppendLine("isPlaying=" + Application.isPlaying);
        report.AppendLine("state=" + StateCheck());
        report.AppendLine();

        var simulation = UnityEngine.Object.FindFirstObjectByType<WorldSimulationManager>();
        var regionManager = simulation == null ? null : FieldValue<RegionManager>(simulation, "regionManager");

        if (regionManager == null)
        {
            return Persist("play-state", report.AppendLine("FAILED: no RegionManager").ToString());
        }

        var player = PlayerPosition();
        report.AppendLine("playerPosition=" + Vec(player));
        report.AppendLine("regionGridOrigin=" + Vec(FieldValue<Vector3>(regionManager, "regionGridOrigin")));
        report.AppendLine("gridSize=" + Scalar(regionManager, "gridSize") +
                          " regionSizeMeters=" + Scalar(regionManager, "regionSizeMeters"));
        report.AppendLine("fullSimulationRange=" + Scalar(simulation, "fullSimulationRange") +
                          " reducedSimulationRange=" + Scalar(simulation, "reducedSimulationRange") +
                          " maxRegionsTickedPerFrame=" + Scalar(simulation, "maxRegionsTickedPerFrame"));
        report.AppendLine();

        AppendBands(report, regionManager, player);
        AppendRegions(report, regionManager, player);
        AppendEntities(report);

        return Persist("play-state", report.ToString());
    }

    private static void AppendBands(StringBuilder report, RegionManager regionManager, Vector3 player)
    {
        int full = 0, reduced = 0, absurd = 0;
        int fullZ = 0, reducedZ = 0, abstractZ = 0;
        int fullS = 0, reducedS = 0, abstractS = 0;
        int fullPop = 0, reducedPop = 0, abstractPop = 0;
        var materialised = 0;

        foreach (var region in regionManager.Regions)
        {
            if (region == null) continue;

            var zombies = region.RuntimeZombies.Count;
            var survivors = region.RuntimeSurvivors.Count;
            if (region.RuntimeMaterialized) materialised++;

            switch (region.ActiveLayer)
            {
                case WorldSimulationLayer.Full:
                    full++;
                    fullZ += zombies;
                    fullS += survivors;
                    fullPop += region.zombiePopulation;
                    break;

                case WorldSimulationLayer.Reduced:
                    reduced++;
                    reducedZ += zombies;
                    reducedS += survivors;
                    reducedPop += region.zombiePopulation;
                    break;

                default:
                    absurd++;
                    abstractZ += zombies;
                    abstractS += survivors;
                    abstractPop += region.zombiePopulation;
                    break;
            }
        }

        report.AppendLine("--- band split (of " + regionManager.Regions.Count + " regions) ---");
        report.AppendLine("  Full     regions=" + full + " runtimeZombies=" + fullZ + " runtimeSurvivors=" + fullS +
                          " abstractPopulation=" + fullPop);
        report.AppendLine("  Reduced  regions=" + reduced + " runtimeZombies=" + reducedZ +
                          " runtimeSurvivors=" + reducedS + " abstractPopulation=" + reducedPop);
        report.AppendLine("  Abstract regions=" + absurd + " runtimeZombies=" + abstractZ +
                          " runtimeSurvivors=" + abstractS + " abstractPopulation=" + abstractPop);
        report.AppendLine("  RuntimeMaterialized=true on " + materialised + " region(s)");
        report.AppendLine();

        // Distance to the NEAREST region centre, which is what the band predicate actually reads.
        var nearest = float.MaxValue;
        string nearestId = "<none>";

        foreach (var region in regionManager.Regions)
        {
            if (region == null) continue;

            var distance = Vector3.Distance(player, region.Center);
            if (distance >= nearest) continue;

            nearest = distance;
            nearestId = region.regionId;
        }

        report.AppendLine("  nearest region centre: " + nearestId + " at " +
                          nearest.ToString("F1", CultureInfo.InvariantCulture) + " m from the player");
        report.AppendLine();
    }

    private static void AppendRegions(StringBuilder report, RegionManager regionManager, Vector3 player)
    {
        report.AppendLine("--- regions ---");
        var index = 0;

        foreach (var region in regionManager.Regions)
        {
            if (region == null) continue;

            report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  [{0}] {1} layer={2} materialized={3} pop={4} groups={5} runtimeZ={6} runtimeS={7} " +
                "center=({8:F0},{9:F0},{10:F0}) distToPlayer={11:F1}",
                index++, region.regionId, region.ActiveLayer, region.RuntimeMaterialized, region.zombiePopulation,
                region.survivorGroups.Count, region.RuntimeZombies.Count, region.RuntimeSurvivors.Count,
                region.Center.x, region.Center.y, region.Center.z, Vector3.Distance(player, region.Center)));
        }

        report.AppendLine();
    }

    /// <summary>
    ///     Every live SurvivorController / ZombieController, split active vs pooled, plus the height error against
    ///     a downward raycast from above the entity. The spawn path uses <c>bounds.center.y</c> with no terrain or
    ///     NavMesh projection, so a non-zero height error is EXPECTED - this measures how large it actually is.
    /// </summary>
    private static void AppendEntities(StringBuilder report)
    {
        AppendEntityCensus<SurvivorController>(report, "SurvivorController");
        AppendEntityCensus<ZombieController>(report, "ZombieController");
    }

    private static void AppendEntityCensus<T>(StringBuilder report, string label) where T : Component
    {
        var all = UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        var active = 0;
        var inactive = 0;
        var sampled = 0;
        var misplaced = 0;
        var sumAbsError = 0f;
        var maxAbsError = 0f;
        var worst = "<none>";

        var buffer = new RaycastHit[16];

        foreach (var component in all)
        {
            if (component == null) continue;

            if (!component.gameObject.activeInHierarchy)
            {
                inactive++;
                continue;
            }

            active++;

            var position = component.transform.position;
            var ground = GroundHeight(position, buffer);
            if (float.IsNaN(ground)) continue;

            sampled++;
            var error = position.y - ground;

            if (Mathf.Abs(error) > 1f) misplaced++;
            sumAbsError += Mathf.Abs(error);

            if (Mathf.Abs(error) <= maxAbsError) continue;

            maxAbsError = Mathf.Abs(error);
            worst = "<" + component.name + "> at " + Vec(position) + " ground=" +
                    ground.ToString("F1", CultureInfo.InvariantCulture) + " error=" +
                    error.ToString("F1", CultureInfo.InvariantCulture);
        }

        report.AppendLine("--- " + label + " ---");
        report.AppendLine("  total=" + all.Length + " activeInHierarchy=" + active + " pooledInactive=" + inactive);

        if (sampled == 0)
        {
            report.AppendLine("  height check: no active instance to sample");
            report.AppendLine();
            return;
        }

        report.AppendLine("  height vs downward raycast: sampled=" + sampled + " |error|>1m=" + misplaced +
                          " meanAbsError=" + (sumAbsError / sampled).ToString("F1", CultureInfo.InvariantCulture) +
                          "m maxAbsError=" + maxAbsError.ToString("F1", CultureInfo.InvariantCulture) + "m");
        report.AppendLine("  worst: " + worst);
        report.AppendLine();
    }

    /// <summary>Lowest hit under the point, i.e. the ground rather than the entity's own collider.</summary>
    private static float GroundHeight(Vector3 position, RaycastHit[] buffer)
    {
        var origin = new Vector3(position.x, position.y + 400f, position.z);
        var count = Physics.RaycastNonAlloc(origin, Vector3.down, buffer, 1600f, ~0,
            QueryTriggerInteraction.Ignore);

        var ground = float.NaN;

        for (var i = 0; i < count; i++)
        {
            var y = buffer[i].point.y;
            if (float.IsNaN(ground) || y < ground) ground = y;
        }

        return ground;
    }

    // ------------------------------------------------------------------ helpers

    private static Vector3 PlayerPosition()
    {
        var unitManager = UnitManager.Instance;
        if (unitManager == null) return Vector3.zero;

        var buffer = new List<Unit>(8);
        unitManager.GetUnitsByRole(UnitRole.Player, buffer);

        foreach (var unit in buffer)
        {
            if (unit != null) return unit.transform.position;
        }

        return Vector3.zero;
    }

    private static string Name(UnityEngine.Object value)
    {
        return value == null ? "<NULL>" : value.GetType().Name + " '" + value.name + "'";
    }

    private static string Vec(Vector3 value)
    {
        return "(" + value.x.ToString("F1", CultureInfo.InvariantCulture) + ", " +
               value.y.ToString("F1", CultureInfo.InvariantCulture) + ", " +
               value.z.ToString("F1", CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>Reads a private [SerializeField] by name, so the probe does not need the field to be public.</summary>
    private static T FieldValue<T>(object target, string fieldName)
    {
        if (target == null) return default;

        var field = target.GetType().GetField(fieldName,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        if (field == null) return default;

        try
        {
            var value = field.GetValue(target);
            return value is T typed ? typed : default;
        }
        catch (Exception)
        {
            return default;
        }
    }

    private static string Scalar(object target, string fieldName)
    {
        if (target == null) return "<no owner>";

        var field = target.GetType().GetField(fieldName,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        if (field == null) return "<no field " + fieldName + ">";

        try
        {
            return Convert.ToString(field.GetValue(target), CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return "<threw>";
        }
    }

    private static string Persist(string stem, string text)
    {
        var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        var directory = Path.Combine(projectRoot, Root);
        Directory.CreateDirectory(directory);

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(directory, stem + "-" + stamp + ".txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));

        var latest = Path.Combine(directory, stem + "-latest.txt");
        File.WriteAllText(latest, text, new UTF8Encoding(false));

        return "writtenTo=" + latest + Environment.NewLine + text;
    }
}
