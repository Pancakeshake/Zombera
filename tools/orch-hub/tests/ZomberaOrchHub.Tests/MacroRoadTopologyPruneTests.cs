using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class MacroRoadTopologyPruneTests
{
    private static readonly Lazy<LoadedWorldSimScene?> Seed1Cache = new(() => LoadCachedSeed(1));
    private static readonly Lazy<LoadedWorldSimScene?> Seed2Cache = new(() => LoadCachedSeed(2));

    [Fact]
    public void UnservedDeadEndSpurs_OmitsEmptySpursAndTrimsLongUnservedTailsWhilePreservingServedFrontage()
    {
        var terrain = FlatTerrain();
        var raw = new List<RoadPolyline>
        {
            // Main connected city grid loop (nonLeafDeg >= 2 at every spur junction)
            new() { id = 1, roadClass = RoadClass.Arterial, widthMeters = 10f, pointsXZ = new() { new(300, 140), new(300, 260), new(300, 400) }, profileY = new() },
            new() { id = 2, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(300, 140), new(420, 140), new(420, 260), new(420, 400), new(300, 400) }, profileY = new() },
            new() { id = 6, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(300, 260), new(420, 260) }, profileY = new() },
            // Empty 135m Arterial dead-end spur shooting west into empty field (mirrors seed-2 #3 rd#9690)
            new() { id = 3, roadClass = RoadClass.Arterial, widthMeters = 10f, pointsXZ = new() { new(165, 260), new(300, 260) }, profileY = new() },
            // Empty 65m Local dead-end spur shooting west (mirrors shorter spur above #3)
            new() { id = 4, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(235, 360), new(300, 360) }, profileY = new() },
            // Partially served 120m Local spur with one house at x=455 -> should trim tail past ~469, NOT omit!
            new() { id = 5, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(420, 320), new(540, 320) }, profileY = new() }
        };
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 455f, Y = 45f, Z = 332f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" }
        };

        var cond = RoadNetworkConditioner.Condition(raw, terrain, buildings);
        Assert.False(AnyPointInBox(cond, 160f, 285f, 255f, 265f), "Expected empty 135m Arterial dead-end spur omitted");
        Assert.False(AnyPointInBox(cond, 230f, 288f, 355f, 365f), "Expected empty 65m Local dead-end spur omitted");
        Assert.True(AnyPointInBox(cond, 445f, 465f, 315f, 325f), "Expected served section of Local spur kept for house frontage");
        Assert.False(AnyPointInBox(cond, 490f, 545f, 315f, 325f), "Expected unserved tail beyond last house trimmed");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(9080f, 9500f, 260f);
            Assert.False(AnyPointInBox(near, 8990f, 9115f, 9572f, 9588f), "Expected seed-2 #3 west Arterial spur rd#9690 omitted");
            Assert.False(AnyPointInBox(near, 9065f, 9112f, 9362f, 9374f), "Expected seed-2 #3 shorter west Local spur rd#21683 omitted");
        }
    }

    [Fact]
    public void RedundantLensBypass_PrunesEmptyTwoHopBypassAndKeepsSingleThroughAlignment()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #5: 9m through street with local T-branch in the middle + empty 6m lens bypass arc
        var raw = new List<RoadPolyline>
        {
            new() { id = 10, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(100, 200), new(180, 200), new(280, 200), new(360, 200) }, profileY = new() },
            new() { id = 11, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(220, 120), new(220, 200) }, profileY = new() },
            new() { id = 12, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(180, 200), new(230, 222), new(280, 200) }, profileY = new() }
        };
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 115f, Y = 45f, Z = 186f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 230f, Y = 45f, Z = 186f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 3, X = 345f, Y = 45f, Z = 186f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" }
        };

        var cond = RoadNetworkConditioner.Condition(raw, terrain, buildings);
        Assert.False(AnyPointInBox(cond, 215f, 245f, 214f, 228f), "Expected empty 2-hop lens bypass arc pruned");
        Assert.True(AnyPointInBox(cond, 215f, 245f, 196f, 204f), "Expected main 9m through street preserved");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1350f, 9910f, 140f);
            Assert.False(AnyPointInBox(near, 1330f, 1365f, 9915f, 9932f), "Expected seed-1 #5 lens bypass rd#25304 pruned");
            Assert.True(AnyPointInBox(near, 1345f, 1375f, 9892f, 9906f), "Expected seed-1 #5 main through street preserved");
        }
    }

    [Fact]
    public void RedundantParallelInteriorConnector_PrunesDuplicateSliverConnectorAndPreservesBlockPerimeterAndScc()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #2: triangular perimeter with N-S Arterial + duplicate parallel 7m Local 16m east
        var raw = new List<RoadPolyline>
        {
            new() { id = 20, roadClass = RoadClass.Arterial, widthMeters = 10f, pointsXZ = new() { new(200, 140), new(200, 200), new(200, 260) }, profileY = new() },
            new() { id = 21, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(200, 140), new(218, 144), new(258, 164), new(216, 202), new(200, 200) }, profileY = new() },
            new() { id = 22, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(200, 140), new(170, 175), new(200, 200) }, profileY = new() },
            new() { id = 23, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(218, 144), new(216, 202) }, profileY = new() }
        };
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 155f, Y = 45f, Z = 175f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" }
        };

        var cond = RoadNetworkConditioner.Condition(raw, terrain, buildings);
        Assert.False(AnyPointInBox(cond, 211f, 224f, 160f, 186f), "Expected duplicate parallel interior connector pruned");
        Assert.True(AnyPointInBox(cond, 196f, 204f, 160f, 186f), "Expected main Arterial connector preserved");
        Assert.True(AnyPointInBox(cond, 212f, 240f, 140f, 158f), "Expected outer triangular block perimeter preserved");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1595f, 10155f, 120f);
            Assert.False(AnyPointInBox(near, 1592f, 1608f, 10142f, 10168f), "Expected seed-1 #2 duplicate connector rd#28627 pruned");
            Assert.False(AnyPointInBox(near, 1580f, 1587f, 10144f, 10168f), "Expected seed-1 #2 unfronted wedge chord rd#15258 pruned");
            Assert.True(AnyPointInBox(near, 1595f, 1625f, 10155f, 10180f), "Expected seed-1 #2 surviving SE perimeter rd#28909 preserved after iter44 #7 pruned vacant bypass rd#30561");
        }
    }

    [Fact]
    public void AcuteOvershootHairpin_RewritesPointedDeg2ElbowIntoWideDrivableCurve()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-2 #1: 9m N-S loop overshoots 14m south past junction J=(230,264) and hairpins back via 6m connector
        var raw = new List<RoadPolyline>
        {
            new() { id = 30, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(257, 160), new(257, 230), new(257, 278) }, profileY = new() },
            new() { id = 31, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(257, 278), new(230, 264) }, profileY = new() },
            new() { id = 32, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(170, 200), new(230, 264) }, profileY = new() },
            new() { id = 33, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(230, 264), new(228, 340) }, profileY = new() }
        };
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 212f, Y = 45f, Z = 290f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" }
        };

        var cond = RoadNetworkConditioner.Condition(raw, terrain, buildings);
        Assert.False(AnyPointInBox(cond, 250f, 262f, 271f, 282f), "Expected sharp pointed hairpin overshoot apex removed");
        Assert.True(AnyPointInBox(cond, 238f, 256f, 245f, 266f), "Expected smooth wide-radius sweep into junction");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(9400f, 9520f, 180f);
            Assert.False(AnyPointInBox(near, 9405f, 9464f, 9435f, 9584f), "Expected seed-2 #1 empty coastal nested loops pruned");
            Assert.True(AnyPointInBox(near, 9470f, 9490f, 9470f, 9560f), "Expected outer coastal through street preserved");
            Assert.True(AnyPointInBox(near, 9340f, 9366f, 9505f, 9598f), "Expected house-serving inner street preserved");
        }
    }

    [Fact]
    public void TightUReturnAndShortWestTStub_PruneEmptyLoopsAndStubsWhilePreservingServedFrontage()
    {
        var terrain = FlatTerrain();
        // Synthetic single-edge 180-deg U-return + inner U-hook hanging off straight cross street + short unserved T-stub
        var raw = new List<RoadPolyline>
        {
            // Closed city perimeter loop + straight cross street so every junction has real deg >= 3
            new() { id = 40, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(100, 200), new(180, 200), new(200, 200), new(222, 200), new(320, 200) }, profileY = new() },
            new() { id = 47, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(100, 200), new(100, 140), new(180, 140), new(200, 140), new(320, 140), new(320, 200) }, profileY = new() },
            new() { id = 41, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(180, 140), new(180, 200), new(156, 250) }, profileY = new() },
            new() { id = 42, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(200, 140), new(200, 200) }, profileY = new() },
            // 180-deg U-return from (180,200) looping south to (202,248) and back to (222,200)
            new() { id = 43, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(180, 200), new(188, 234), new(202, 248), new(218, 234), new(222, 200) }, profileY = new() },
            // Dead-end U-hook inside the U-return (kept >9m clear of outer U-return leg so it stays a true dead-end hook)
            new() { id = 44, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(200, 200), new(199, 224), new(207, 228), new(209, 214) }, profileY = new() },
            // Served vertical T-leg + unserved 36m east T-stub at (320,200) -> (356,200)
            new() { id = 45, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(320, 200), new(320, 226) }, profileY = new() },
            new() { id = 46, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(320, 200), new(356, 200) }, profileY = new() }
        };
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 152f, Y = 45f, Z = 232f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 310f, Y = 45f, Z = 220f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" }
        };

        var cond = RoadNetworkConditioner.Condition(raw, terrain, buildings);
        Assert.False(AnyPointInBox(cond, 190f, 218f, 220f, 250f), "Expected 180-deg U-return and inner U-hook pruned");
        Assert.True(AnyPointInBox(cond, 192f, 212f, 196f, 204f), "Expected straight cross street preserved");
        Assert.False(AnyPointInBox(cond, 330f, 360f, 195f, 205f), "Expected short unserved T-extension stub pruned");
        Assert.True(AnyPointInBox(cond, 316f, 324f, 212f, 228f), "Expected served residential T-leg preserved");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(8665f, 9355f, 120f);
            Assert.False(AnyPointInBox(near, 8646f, 8676f, 9346f, 9384f), "Expected seed-2 #3 U-return rd#21018 and U-hook rd#15001 pruned");
        }
        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1270f, 10180f, 100f);
            Assert.False(AnyPointInBox(near, 1240f, 1275f, 10170f, 10184f), "Expected seed-1 #7 unserved west T-stub rd#28334 pruned");
            Assert.True(AnyPointInBox(near, 1278f, 1288f, 10185f, 10202f), "Expected seed-1 served north leg rd#3899 preserved");
        }
    }

    [Fact]
    public void SlopedTJunctionCornerLanding_HarmonizesAdjacentSidewalkHeightsWithZeroStepAndCleanFillet()
    {
        // Mirrors seed-1 #8: sloped hillside T-junction where meeting sidewalks must share one exact landing height
        var heights = new float[44 * 44];
        for (var z = 0; z < 44; z++)
        for (var x = 0; x < 44; x++)
            heights[z * 44 + x] = 45f + (x - 20) * 0.45f + (z - 20) * 0.30f;
        var terrain = new WorldTerrainSampler(heights, 44, 44, 15f, 0f, 0f);
        var roads = new List<RoadPolyline>
        {
            new() { id = 50, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(180, 260), new(260, 260), new(340, 260) }, profileY = new() },
            new() { id = 51, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(260, 260), new(260, 340) }, profileY = new() }
        };
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 274f, Y = 45f, Z = 305f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(roads, terrain, buildings);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var p = new object?[] { cond, terrain, null, null, null };
        typeof(RoadMeshStreamBuilder).GetMethod("PlanRoadNetwork", flags)!.Invoke(null, p);
        var juncs = (System.Collections.IList)p[2]!;
        Assert.NotEmpty(juncs);
        var jp = juncs[0]!;
        var arms = (System.Collections.IList)jp.GetType().GetField("Arms")!.GetValue(jp)!;
        var fillets = (System.Collections.IList)jp.GetType().GetField("Fillets")!.GetValue(jp)!;
        var checkedMeetingCorner = 0;
        for (var fi = 0; fi < fillets.Count; fi++)
        {
            var fl = fillets[fi]!;
            if ((bool)fl.GetType().GetField("Skip")!.GetValue(fl)!) continue;
            var a = arms[(int)fl.GetType().GetField("ArmA")!.GetValue(fl)!]!;
            var b = arms[(int)fl.GetType().GetField("ArmB")!.GetValue(fl)!]!;
            var sA = (Vector2)a.GetType().GetProperty("SideCCW")!.GetValue(a)!;
            var sB = (Vector2)b.GetType().GetProperty("SideCW")!.GetValue(b)!;
            if (Vector2.Distance(sA, sB) > 8.5f) continue;
            checkedMeetingCorner++;
            var yA = (float)a.GetType().GetProperty("YSideCCW")!.GetValue(a)!;
            var yB = (float)b.GetType().GetProperty("YSideCW")!.GetValue(b)!;
            Assert.True(MathF.Abs(yA - yB) <= 0.015f, $"Expected harmonized corner sidewalk heights, got {yA:F3} vs {yB:F3}");
        }
        Assert.True(checkedMeetingCorner >= 2, "Expected both 90-deg T-junction meeting corners checked");

        if (Seed1Cache.Value is { } s1)
        {
            var near02 = s1.QueryPolylinesNear(1583f, 10248f, 120f);
            var p2 = new object?[] { near02, s1.Terrain, null, null, null };
            typeof(RoadMeshStreamBuilder).GetMethod("PlanRoadNetwork", flags)!.Invoke(null, p2);
            var s1Juncs = (System.Collections.IList)p2[2]!;
            var foundBoulevardT = false;
            for (var ji = 0; ji < s1Juncs.Count; ji++)
            {
                var j = s1Juncs[ji]!;
                var c = (Vector2)j.GetType().GetField("Centre")!.GetValue(j)!;
                if (Vector2.Distance(c, new(1562.4f, 10229.1f)) > 5f) continue;
                foundBoulevardT = true;
                var jArms = (System.Collections.IList)j.GetType().GetField("Arms")!.GetValue(j)!;
                var jFillets = (System.Collections.IList)j.GetType().GetField("Fillets")!.GetValue(j)!;
                for (var fi = 0; fi < jFillets.Count; fi++)
                {
                    var fl = jFillets[fi]!;
                    if ((bool)fl.GetType().GetField("Skip")!.GetValue(fl)!) continue;
                    var a = jArms[(int)fl.GetType().GetField("ArmA")!.GetValue(fl)!]!;
                    var b = jArms[(int)fl.GetType().GetField("ArmB")!.GetValue(fl)!]!;
                    var sA = (Vector2)a.GetType().GetProperty("SideCCW")!.GetValue(a)!;
                    var sB = (Vector2)b.GetType().GetProperty("SideCW")!.GetValue(b)!;
                    if (Vector2.Distance(sA, sB) > 8.5f) continue;
                    var yA = (float)a.GetType().GetProperty("YSideCCW")!.GetValue(a)!;
                    var yB = (float)b.GetType().GetProperty("YSideCW")!.GetValue(b)!;
                    Assert.True(MathF.Abs(yA - yB) <= 0.015f, $"seed-1 #8 corner step {yA:F3} vs {yB:F3}");
                }
            }
            Assert.True(foundBoulevardT, "Expected seed-1 Shot 02 boulevard T-junction at (1583, 10237)");
        }
    }

    [Fact]
    public void GuardrailRunTerminal_SlopesFlushIntoShoulderWithoutExposedBluntEndCap()
    {
        // Mirrors seed-1 #9: guardrail run terminal must slope to shoulder grade (<= +0.06m at tip, no blunt 0.62m wall)
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var verts = new List<float>();
        var args = new object[] { verts, new Vector2(0f, 0f), new Vector2(12f, 0f), 10f, 10f, true, true, 0f, 0.5f, 0 };
        typeof(RoadMeshStreamBuilder).GetMethod("EmitGuardrailRunSpan", flags)!.Invoke(null, args);
        Assert.True(verts.Count > 0, "Expected guardrail span vertices emitted");
        float maxYNearTip = float.MinValue;
        for (var i = 0; i < verts.Count; i += 9)
        {
            var x = verts[i]; var y = verts[i + 1];
            if (x <= 0.15f || x >= 11.85f) maxYNearTip = MathF.Max(maxYNearTip, y);
        }
        Assert.True(maxYNearTip <= 10.08f, $"Expected tapered guardrail terminal flush at shoulder (~10.04m), got {maxYNearTip:F3}m");
    }

    [Fact]
    public void AcuteHairpinDetourAndTwinDiagonalYConnectors_PruneRedundantLoopsAndPinchedIslands()
    {
        var terrain = FlatTerrain();
        // Synthetic mirror of iter41 #1 (acute triangular grass loop) + #3 (twin diagonal Y-connectors onto 9m arterial)
        var raw = new List<RoadPolyline>
        {
            // Main 9m corridor along z=150 (with N-S street joining at x=240 via twin diagonals to x=205 and x=282)
            new() { id = 60, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(120, 150), new(205, 150), new(242, 150), new(282, 150), new(360, 150) }, profileY = new() },
            new() { id = 61, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(242, 90), new(242, 150) }, profileY = new() },
            new() { id = 62, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(240, 230), new(240, 174) }, profileY = new() },
            new() { id = 63, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(240, 174), new(205, 150) }, profileY = new() }, // wider angle (~34 deg, shorter 42m)
            new() { id = 64, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(240, 174), new(282, 150) }, profileY = new() }, // more acute grazing (longer 48m)
            // Closed west loop with acute eastern triangle detour (id=67) hanging off (120,150) and (145,250)
            new() { id = 65, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(120, 150), new(80, 170), new(115, 225), new(145, 250), new(240, 230), new(360, 230), new(360, 150) }, profileY = new() },
            new() { id = 66, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(120, 150), new(125, 165), new(215, 168), new(145, 250) }, profileY = new() }
        };
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 104f, Y = 45f, Z = 182f, Width = 14f, Depth = 8f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 256f, Y = 45f, Z = 196f, Width = 12f, Depth = 12f, Height = 4f, Use = "store" },
            new() { BuildingIdx = 3, X = 256f, Y = 45f, Z = 112f, Width = 10f, Depth = 12f, Height = 4f, Use = "house" }
        };

        var cond = RoadNetworkConditioner.Condition(raw, terrain, buildings);
        Assert.False(AnyPointInBox(cond, 188f, 220f, 160f, 192f), "Expected acute eastern triangle detour loop pruned");
        Assert.False(AnyPointInBox(cond, 254f, 276f, 154f, 170f), "Expected more acute grazing twin diagonal pruned");
        Assert.True(AnyPointInBox(cond, 212f, 234f, 154f, 170f), "Expected wider-angle twin diagonal preserved");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1645f, 9990f, 120f);
            Assert.False(AnyPointInBox(near, 1650f, 1678f, 9978f, 10002f), "Expected seed-1 #3 acute grazing diagonal rd#25823 pruned");
            Assert.True(AnyPointInBox(near, 1615f, 1635f, 9992f, 10006f), "Expected seed-1 #3 wider diagonal rd#25822 preserved");
        }
        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(8780f, 9365f, 140f);
            Assert.False(AnyPointInBox(near, 8785f, 8845f, 9335f, 9405f), "Expected seed-2 #1 acute triangle loop rd#3021 pruned");
        }
    }

    [Fact]
    public void BackToBackReverseSHook_SmoothsIntoContinuousBendAndFiltersOrphanPowerlines()
    {
        var terrain = FlatTerrain();
        // Synthetic mirror of iter41 #4: deg-2 6m->9m chain with tight back-to-back reverse S-hook
        var raw = new List<RoadPolyline>
        {
            new() { id = 70, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(140, 140), new(200, 140), new(200, 90) }, profileY = new() },
            new() { id = 71, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(200, 140), new(216, 160) }, profileY = new() },
            new() { id = 72, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(216, 160), new(220, 174), new(204, 171), new(186, 198), new(218, 210), new(252, 228) }, profileY = new() },
            new() { id = 73, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(140, 140), new(140, 228), new(252, 228), new(290, 228) }, profileY = new() },
            new() { id = 74, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(140, 140), new(140, 90), new(200, 90), new(290, 90), new(290, 228) }, profileY = new() }
        };
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 182f, Y = 45f, Z = 158f, Width = 6f, Depth = 6f, Height = 4f, Use = "house" }
        };

        var cond = RoadNetworkConditioner.Condition(raw, terrain, buildings);
        Assert.False(AnyPointInBox(cond, 214f, 226f, 168f, 178f), "Expected tight eastward S-hook jog eliminated");
        Assert.False(AnyPointInBox(cond, 180f, 192f, 190f, 206f), "Expected tight westward S-hook counter-loop eliminated");
        Assert.True(AnyPointInBox(cond, 196f, 220f, 170f, 204f), "Expected smooth continuous curve connecting junction endpoints");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(9280f, 9435f, 110f);
            Assert.False(AnyPointInBox(near, 9282f, 9295f, 9415f, 9428f), "Expected seed-2 #4 east S-hook jog eliminated");
            Assert.False(AnyPointInBox(near, 9250f, 9261f, 9432f, 9452f), "Expected seed-2 #4 west S-hook counter-loop eliminated");
            Assert.True(AnyPointInBox(near, 9266f, 9286f, 9420f, 9452f), "Expected seed-2 #4 single smooth continuous bend");
        }
    }

    [Fact]
    public void BaselineDressingPowerFilter_DropsOrphanPowerlinesOverPrunedGrassAndKeepsRoadsideSpans()
    {
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var tPacker = typeof(ZomberaOrchHub.Services.WorldScenePacker);
        var keptRoads = new List<RoadPolyline>
        {
            new() { id = 1, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(100, 100), new(220, 100) }, profileY = new() }
        };
        var scene = new LoadedWorldSimScene { Polylines = keptRoads, RoadGrid = new() { [0L] = new() { 0 } } };
        var grid = tPacker.GetMethod("BuildLocalRoadFilterGrid", flags)!.Invoke(null, new object[] { scene, 160f, 100f, 200f })!;
        var polyCheck = tPacker.GetMethod("IsPowerPolyNearConditionedRoad", flags)!;
        var roadsideSpan = new float[] { 120f, 10f, 108f, 155f, 10f, 108f };
        var orphanSpan = new float[] { 120f, 10f, 165f, 155f, 10f, 175f };
        Assert.True((bool)polyCheck.Invoke(null, new object[] { roadsideSpan, grid })!, "Expected roadside powerline span kept");
        Assert.False((bool)polyCheck.Invoke(null, new object[] { orphanSpan, grid })!, "Expected orphan powerline span over pruned grass dropped");
    }

    [Fact]
    public void AcuteNeedleTriangleAndSplitBlockDiagonal_PruneSliverChordsWhilePreservingFrontage()
    {
        var terrain = FlatTerrain();
        // Mirrors iter42 #2 (acute needle triangle) and #4 (interior diagonal splitting small triangular block)
        var raw = new List<RoadPolyline>
        {
            new() { id = 80, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(40, 134), new(133, 134), new(260, 134), new(300, 134), new(340, 134), new(340, 260), new(260, 260), new(146, 260), new(40, 260), new(40, 210), new(40, 134) }, profileY = new() },
            new() { id = 81, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(40, 210), new(105, 160), new(133, 134) }, profileY = new() },
            new() { id = 82, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(105, 160), new(146, 196), new(260, 196) }, profileY = new() },
            new() { id = 83, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(146, 196), new(146, 260) }, profileY = new() },
            new() { id = 84, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(260, 134), new(260, 179), new(260, 196), new(260, 260) }, profileY = new() },
            // #2: acute needle chord (133,134)->(146,196) meeting (105,160)->(146,196) at ~36 deg
            new() { id = 85, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(133, 134), new(143, 165), new(146, 196) }, profileY = new() },
            // #4: interior diagonal (260,179)->(300,134) splitting small triangular corner block
            new() { id = 86, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(260, 179), new(300, 134) }, profileY = new() }
        };
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 124f, Y = 45f, Z = 152f, Width = 8f, Depth = 8f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 132f, Y = 45f, Z = 174f, Width = 6f, Depth = 6f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 3, X = 195f, Y = 45f, Z = 208f, Width = 8f, Depth = 8f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 4, X = 158f, Y = 45f, Z = 230f, Width = 8f, Depth = 8f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 5, X = 75f, Y = 45f, Z = 195f, Width = 8f, Depth = 8f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 6, X = 272f, Y = 45f, Z = 148f, Width = 8f, Depth = 8f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 7, X = 274f, Y = 45f, Z = 225f, Width = 8f, Depth = 8f, Height = 4f, Use = "house" }
        };

        var cond = RoadNetworkConditioner.Condition(raw, terrain, buildings);
        Assert.False(AnyPointInBox(cond, 136f, 148f, 152f, 180f), "Expected acute needle-triangle chord pruned");
        Assert.True(AnyPointInBox(cond, 114f, 136f, 168f, 188f), "Expected primary SE frontage street preserved");
        Assert.False(AnyPointInBox(cond, 272f, 290f, 148f, 168f), "Expected split-block interior diagonal pruned");
        Assert.True(AnyPointInBox(cond, 256f, 264f, 148f, 168f), "Expected outer corner perimeter street preserved");

        if (Seed1Cache.Value is { } s1)
        {
            var near1 = s1.QueryPolylinesNear(1495f, 10085f, 100f);
            Assert.False(AnyPointInBox(near1, 1497f, 1512f, 10072f, 10104f), "Expected seed-1 #2 needle chord rd#3215 pruned");
        }
        if (Seed2Cache.Value is { } s2)
        {
            var near2 = s2.QueryPolylinesNear(9720f, 9265f, 100f);
            Assert.False(AnyPointInBox(near2, 9704f, 9726f, 9254f, 9278f), "Expected seed-2 #4 interior diagonal rd#19052 pruned");
            Assert.True(AnyPointInBox(near2, 9686f, 9695f, 9268f, 9286f), "Expected seed-2 #4 outer west perimeter preserved");
        }
    }

    [Fact]
    public void WigglyOpenGrassConnector_SimplifiesIntoSingleCleanStraightConnector()
    {
        var terrain = FlatTerrain();
        // Mirrors iter42 #3: unfronted 150m sinusoidal connector with 3 inflection reversals across empty grass
        var raw = new List<RoadPolyline>
        {
            new() { id = 90, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(100, 120), new(100, 200), new(100, 280), new(240, 280), new(240, 200), new(240, 120), new(100, 120) }, profileY = new() },
            new() { id = 91, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(100, 200), new(130, 186), new(168, 214), new(208, 187), new(240, 200) }, profileY = new() }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, new List<WorldSimBuildingMeta>());
        var conn = cond.FirstOrDefault(r => r.pointsXZ.Any(p => p.x >= 145 && p.x <= 195 && p.y >= 175 && p.y <= 225));
        Assert.NotNull(conn);
        var len = conn!.pointsXZ.Zip(conn.pointsXZ.Skip(1), Vector2.Distance).Sum();
        var chord = Vector2.Distance(conn.pointsXZ[0], conn.pointsXZ[^1]);
        Assert.True(len <= chord * 1.03f, $"Expected wiggly connector straightened to clean chord, got len={len:F1}m chord={chord:F1}m");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(9550f, 9485f, 120f);
            var c2 = near.FirstOrDefault(r => r.pointsXZ.Any(p => p.x >= 9525 && p.x <= 9585 && p.y >= 9460 && p.y <= 9505));
            Assert.NotNull(c2);
            var len2 = c2!.pointsXZ.Zip(c2.pointsXZ.Skip(1), Vector2.Distance).Sum();
            var chord2 = Vector2.Distance(c2.pointsXZ[0], c2.pointsXZ[^1]);
            Assert.True(len2 <= chord2 * 1.03f, $"Expected seed-2 #3 lakeside connector straightened, got {len2:F1}m / {chord2:F1}m");
        }
    }

    private static WorldTerrainSampler FlatTerrain()
    {
        var heights = new float[44 * 44];
        for (var i = 0; i < heights.Length; i++) heights[i] = 45f;
        return new WorldTerrainSampler(heights, 44, 44, 15f, 0f, 0f);
    }

    private static bool AnyPointInBox(List<RoadPolyline> roads, float minX, float maxX, float minZ, float maxZ)
    {
        for (var i = 0; i < roads.Count; i++)
        {
            var pts = roads[i].pointsXZ;
            for (var p = 0; p < pts.Count; p++)
            {
                var pt = pts[p];
                if (pt.x >= minX && pt.x <= maxX && pt.y >= minZ && pt.y <= maxZ) return true;
            }
        }
        return false;
    }

    private static LoadedWorldSimScene? LoadCachedSeed(int seed)
    {
        var dir = $@"A:\ZomberaTemp\wb-par\viewer-current\seed-{seed}\scene";
        var json = Path.Combine(dir, "scene.json");
        var bin = Path.Combine(dir, "terrain.bin");
        return File.Exists(json) && File.Exists(bin) ? WorldSimSceneLoader.Load(json, bin) : null;
    }
}
