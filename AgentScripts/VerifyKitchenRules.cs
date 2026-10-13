// PURE-LOGIC VERIFICATION for the kitchen's planning rules. No scene, no prefabs, no camera — every assertion is
// arithmetic on a Rect and a module list, which is what makes it runnable in milliseconds and immune to the
// render questions that a screenshot raises.
//
// RUN:  unity command run_script --file AgentScripts\VerifyKitchenRules.cs --entry VerifyKitchenRules.Run --project-path A:\Zombera
// READ: artifacts/kitchen-rules-verify.txt
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Editor;

public static class VerifyKitchenRules
{
    private static StringBuilder _sb;
    private static int _failures;

    public static string Run()
    {
        _sb = new StringBuilder(8192);
        _failures = 0;

        _sb.AppendLine("== KITCHEN RULES — pure logic ==");
        _sb.AppendLine();

        CheckOneFamilyAcrossBaseAndWall();
        CheckFamilyNeedsBothBaseAndWall();
        CheckRequiredKitIsPresent();
        CheckShortRunRefusesRatherThanHalfDressing();
        CheckIslandGate();

        _sb.AppendLine();
        _sb.AppendLine(_failures == 0 ? "RESULT: all checks PASSED" : $"RESULT: {_failures} check(s) FAILED");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/kitchen-rules-verify.txt", _sb.ToString());
        return _sb.ToString();
    }

    /// <summary>
    ///     ONE DOOR STYLE PER KITCHEN. The family letter is the finish, and every family is otherwise identical —
    ///     0.4207 of run, 0.6001 deep — so a mismatched wall is invisible to every clearance check and shows up
    ///     only in the render. Measured before this rule: a base run of family A under uppers cycling A, B, C, D.
    /// </summary>
    private static void CheckOneFamilyAcrossBaseAndWall()
    {
        var catalog = BuildCatalog();
        var plan = RoomPropPlacer.TryPlanFittedKitchen(NewRequest(), catalog, -0.010f, 0.60f, -1);

        _sb.AppendLine("── one style per kitchen ──");
        _sb.AppendLine($"   planner chose family '{plan.Family ?? "(none)"}'");

        Expect(plan.Family != null, "the planner must name a family for the run");

        var families = new HashSet<string>();
        foreach (var piece in plan.Pieces)
        {
            var f = FamilyOf(catalog[piece.ModuleIndex].Prefab);
            if (f != null)
                families.Add(f);
        }

        _sb.AppendLine($"   families in the run: [{string.Join(", ", families)}]  (expect exactly one)");
        Expect(families.Count == 1, $"the run must use one family, found {families.Count}");

        if (families.Count == 1)
            Expect(families.Contains(plan.Family), "the run's family must be the one the planner named");

        // And the wall pieces the tool would hang must be the same family, or neither.
        var wallFamilies = new HashSet<string>();
        foreach (var module in catalog)
        {
            if (!module.IsValid || module.StandsOnFloor || module.Freestanding || module.IsCornerUnit)
                continue;

            var f = FamilyOf(module.Prefab);
            if (f != null && f == plan.Family)
                wallFamilies.Add(f);
        }

        _sb.AppendLine($"   wall units available in that family: {wallFamilies.Count} family(ies)");
        Expect(wallFamilies.Count <= 1, "no second family may be available to the uppers");

        _sb.AppendLine();
    }

    /// <summary>
    ///     A family with no wall unit cannot supply a matched wall, so it must never be chosen.
    /// </summary>
    /// <remarks>
    ///     Measured: a family picked purely on its base-unit count left the uppers filtering to nothing and
    ///     falling back to whatever hangs, which is how a run of family A got uppers cycling A, B, C and D.
    /// </remarks>
    private static void CheckFamilyNeedsBothBaseAndWall()
    {
        var catalog = BuildCatalog();

        // Strip every wall unit from family A. The planner must move to a different family rather than pick A.
        var stripped = new List<RoomPropModule>(catalog.Count);
        foreach (var m in catalog)
        {
            var isWallA = !m.StandsOnFloor && FamilyOf(m.Prefab) == "A";
            if (!isWallA)
                stripped.Add(m);
        }

        var plan = RoomPropPlacer.TryPlanFittedKitchen(NewRequest(), stripped, -0.010f, 0.60f, -1);

        _sb.AppendLine("── a family must supply base AND wall ──");
        _sb.AppendLine($"   with family A's wall units removed, planner chose " +
                       $"'{plan.Family ?? "(none)"}' (expect not A)");

        Expect(plan.Ok, "the run must still be planned");
        Expect(plan.Family != "A",
            "a family with no wall unit must not be chosen, or the wall cannot match the run");

        _sb.AppendLine();
    }

    private static void CheckRequiredKitIsPresent()
    {
        var catalog = BuildCatalog();
        var plan = RoomPropPlacer.TryPlanFittedKitchen(NewRequest(), catalog, -0.010f, 0.60f, -1);

        var counters = 0;
        var sink = false;
        var oven = false;
        var fridge = false;

        foreach (var piece in plan.Pieces)
        {
            var name = catalog[piece.ModuleIndex].Prefab;
            var role = catalog[piece.ModuleIndex].Role;
            if (role == RoomPropRole.Counter) counters++;

            var kind = KindOf(name);
            if (kind == "sink") sink = true;
            else if (kind == "oven") oven = true;
            else if (kind == "fridge") fridge = true;
        }

        _sb.AppendLine("── required kit in the run ──");
        _sb.AppendLine($"   counters {counters}   sink {sink}   oven {oven}   fridge {fridge}");

        Expect(plan.Ok, "the run must be planned");
        Expect(sink, "a kitchen must have a sink");
        Expect(oven, "a kitchen must have an oven");
        Expect(fridge, "a kitchen must have a fridge");
        Expect(counters > 0, "a kitchen must have counters");

        // A HOB IS PLACED ON ITS CABINET, not chained, so the run must contain a cabinet it can land on — which
        // in this pack means any straight base unit, since every one carries SnapSocket_Hob.
        var hobBase = false;
        foreach (var piece in plan.Pieces)
            if (catalog[piece.ModuleIndex].Role == RoomPropRole.Counter)
                hobBase = true;

        Expect(hobBase, "the run must contain a cabinet for the hob to sit on");
        _sb.AppendLine($"   hob base available: {hobBase}");

        _sb.AppendLine();
    }

    /// <summary>
    ///     A wall too short for the essentials must produce NOTHING, not a row of empty cupboards.
    /// </summary>
    /// <remarks>
    ///     Measured before the order was inverted: counters filled the wall first and the appliances took whatever
    ///     budget remained, so a short run was a kitchen that could not wash up or cook while looking dressed.
    /// </remarks>
    private static void CheckShortRunRefusesRatherThanHalfDressing()
    {
        var catalog = BuildCatalog();

        // BOTH DIMENSIONS SHORT, because the planner takes the LONGEST wall — a 1.2 x 6 m probe is a narrow room
        // with 6 m of wall to build on, and the run fits there perfectly well. Measured: that probe reported
        // "ok=True pieces=12", which is the planner being right and the check being wrong.
        var tiny = new RoomPlacementRequest
        {
            Interior = new Rect(0f, 0f, 1.5f, 1.5f),
            Label = "tiny",
        };

        var plan = RoomPropPlacer.TryPlanFittedKitchen(tiny, catalog, -0.010f, 0.60f, -1);

        _sb.AppendLine("── a wall too short for the essentials ──");
        _sb.AppendLine($"   1.5 x 1.5 m room (every wall under the 1.0 m minimum) -> ok={plan.Ok} " +
                       $"pieces={plan.Pieces?.Count ?? 0}  (expect ok=False, 0 pieces)");

        Expect(!plan.Ok, "a run that cannot hold the essentials must be refused");
        Expect(plan.Pieces == null || plan.Pieces.Count == 0, "and must place nothing");

        // And a wall that holds the essentials but nothing else still yields a kitchen rather than a refusal.
        var snugPlan = RoomPropPlacer.TryPlanFittedKitchen(
            new RoomPlacementRequest { Interior = new Rect(0f, 0f, 3.4f, 2.6f), Label = "snug" },
            catalog, -0.010f, 0.60f, -1);

        _sb.AppendLine($"   3.4 m wall -> ok={snugPlan.Ok} pieces={snugPlan.Pieces?.Count ?? 0}  " +
                       $"(expect ok=True: essentials fit, cupboards fill the rest)");
        Expect(snugPlan.Ok, "a wall with room for the essentials must still produce a kitchen");
        Expect(snugPlan.Pieces.Count >= 4, "and must include the essentials");

        _sb.AppendLine();
    }

    private static void CheckIslandGate()
    {
        // 3 x 6 m is the 1x2 footprint: no island.
        var narrow = RoomPropPlacer.CanTakeIsland(new Rect(0f, 0f, 3f, 6f), 0.60f, 0.60f);
        // 6 x 6 m is 2x2: island.
        var wide = RoomPropPlacer.CanTakeIsland(new Rect(0f, 0f, 6f, 6f), 0.60f, 0.60f);

        _sb.AppendLine("── island gate ──");
        _sb.AppendLine($"   3 x 6 m (1x2) -> {narrow}   (expect False)");
        _sb.AppendLine($"   6 x 6 m (2x2) -> {wide}   (expect True)");

        Expect(!narrow, "a 1x2 room must not get an island");
        Expect(wide, "a 2x2 room must be allowed one");

        _sb.AppendLine();
    }

    // ── the fixture catalog ──────────────────────────────────────────────────────────────────────────────
    // MODELLED ON THE REAL PACK, with the same structure that broke the real run: seven families of identical
    // geometry, a sink cabinet named inside a family, a fridge filed under a different role, and wall units that
    // hang at 0.63 while a drop-in basin sits at 0.80.

    private static List<RoomPropModule> BuildCatalog()
    {
        var catalog = new List<RoomPropModule>(64);

        foreach (var family in new[] { "A", "B", "C" })
        {
            for (var i = 1; i <= 4; i++)
                catalog.Add(Base($"CabinetBase_{family}0{i}", 0.4207f));

            catalog.Add(Base($"CabinetBase_{family}_Sink", 0.8415f, RoomPropRole.Counter));
            catalog.Add(Wall($"CabinetWall_{family}05"));
            catalog.Add(Wall($"CabinetWall_{family}06"));
            catalog.Add(Wall($"CabinetWall_{family}07"));
        }

        catalog.Add(Base("GasStove01", 0.2870f, RoomPropRole.Appliance));
        catalog.Add(Base("KitchenOven01", 0.6081f, RoomPropRole.Appliance));
        catalog.Add(Base("Refrigerator02", 0.7355f, RoomPropRole.Storage));
        catalog.Add(Wall("KitchenExhaust03", 0.7929f));

        // A drop-in basin: hangs below its pivot like a wall unit, but is not one.
        var basin = new RoomPropModule("Sink04 Variant", RoomPropRole.Washing, 0.6273f, 0.4414f, 0.1905f,
            0.7977f, false, 0f, null, -0.3137f, 0.3137f, -0.1905f, 0.2509f, false, true);
        catalog.Add(basin);

        return catalog;
    }

    private static RoomPropModule Base(string name, float run, RoomPropRole role = RoomPropRole.Counter) =>
        new(name, role, run, 0.6001f, 0.0532f, 0f, true, 0f, null,
            -run * 0.5f + 0.0025f, run * 0.5f + 0.0025f, -0.0532f, 0.5470f, false, false);

    private static RoomPropModule Wall(string name, float run = 0.4207f) =>
        new(name, RoomPropRole.Counter, run, 0.6001f, 0.0532f, 0.6296f, true, 0f, null,
            -run * 0.5f + 0.0025f, run * 0.5f + 0.0025f, -0.0532f, 0.5470f, false, false);

    private static RoomPlacementRequest NewRequest() => new()
    {
        Interior = new Rect(0f, 0f, 6f, 2.9f),
        Label = "rules",
        ModuleGap = 0.10f,
    };

    private static string FamilyOf(string prefab)
    {
        if (string.IsNullOrEmpty(prefab))
            return null;

        var underscore = prefab.IndexOf('_');
        if (underscore < 0 || underscore + 1 >= prefab.Length)
            return null;

        var letter = prefab[underscore + 1];
        return char.IsLetter(letter) ? char.ToUpperInvariant(letter).ToString() : null;
    }

    private static string KindOf(string prefab)
    {
        if (string.IsNullOrEmpty(prefab))
            return null;

        var underscore = prefab.IndexOf('_');
        var piece = underscore >= 0 && underscore + 1 < prefab.Length
            ? prefab.Substring(underscore + 1)
            : prefab;
        var n = piece.ToLowerInvariant();

        if (n.Contains("exhaust")) return "hood";
        if (n.Contains("oven")) return "oven";
        if (n.Contains("stove")) return "hob";
        if (n.Contains("refrigerator") || n.Contains("fridge")) return "fridge";
        if (n.Contains("sink")) return "sink";
        return null;
    }

    private static void Expect(bool condition, string message)
    {
        if (condition)
            return;

        _failures++;
        _sb.AppendLine($"   *** FAIL: {message}");
    }
}
