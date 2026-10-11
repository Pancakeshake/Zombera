using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Generates buildings with the tie rule live and reports each piece's offset off its seam, marking
///     the pieces whose seam coincides with the centre line.
/// </summary>
/// <remarks>
///     Expected after the change: every piece on a centre seam (which exists only on an EVEN dimension,
///     one seam per even axis) sits at -0.05, and every other piece is unchanged — below the centre
///     +0.05, above it -0.05.
/// </remarks>
public static class ProbeTieVerify
{
    private const float Cell = 3f;
    private const float Eps = 1e-4f;
    private const int TimeBudgetMs = 20000;

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var specs = new[] { (4, 5), (4, 4), (6, 5), (3, 5), (5, 5) };
        var tiesSeen = 0;
        var badTies = 0;
        var others = 0;
        var badOthers = 0;

        foreach (var (w, d) in specs)
        {
            if (clock.ElapsedMilliseconds > TimeBudgetMs)
            {
                Sb.AppendLine("STOPPED before " + w + "x" + d);
                break;
            }

            var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(w, d));
            if (string.IsNullOrEmpty(path)) continue;
            AssetDatabase.Refresh();

            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null)
                Report(go, w, d, ref tiesSeen, ref badTies, ref others, ref badOthers);
            AssetDatabase.DeleteAsset(path);
        }

        Sb.AppendLine();
        Sb.AppendLine("TOTALS centreSeamPieces=" + tiesSeen + " (-0.05 expected)=" +
                      (tiesSeen - badTies) + " wrong=" + badTies);
        Sb.AppendLine("       otherPieces=" + others + " following the rule=" +
                      (others - badOthers) + " wrong=" + badOthers);
        File.WriteAllText("artifacts/probe-tieverify.txt", Sb.ToString());
        Debug.Log("ProbeTieVerify ties=" + tiesSeen + " badTies=" + badTies + " others=" + others +
                  " badOthers=" + badOthers);
    }

    private static void Report(GameObject go, int w, int d, ref int tiesSeen, ref int badTies,
        ref int others, ref int badOthers)
    {
        var centreX = (w - 1) * Cell * 0.5f;
        var centreZ = (d - 1) * Cell * 0.5f;
        Sb.AppendLine("---- " + w + "x" + d + "  centre=(" + F(centreX) + "," + F(centreZ) + ") ----");

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;

            var pos = go.transform.InverseTransformPoint(t.position);
            var runsX = r.bounds.size.x >= r.bounds.size.z;
            var across = runsX ? pos.z : pos.x;
            var centre = runsX ? centreZ : centreX;
            var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;
            var offset = across - seam;
            var isTie = Mathf.Abs(seam - centre) < Eps;

            if (isTie)
            {
                tiesSeen++;
                if (offset > 0f) badTies++;
                Sb.AppendLine("    TIE  run=" + (runsX ? "X" : "Z") + " seam=" + F(seam) +
                              " offset=" + F(offset) + "  " + t.name);
                continue;
            }

            others++;
            var wantPositive = seam < centre;
            var isPositive = offset > 0f;
            if (wantPositive != isPositive)
            {
                badOthers++;
                Sb.AppendLine("    WRONG run=" + (runsX ? "X" : "Z") + " seam=" + F(seam) +
                              " centre=" + F(centre) + " offset=" + F(offset) + "  " + t.name);
            }
        }
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static GeneratorSettings MakeSettings(int w, int d) => new()
    {
        BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
        UseManualGeneration = true,
        FloorCount = 1,
        GroundDoorCount = 1,
        FixedWidthCells = w,
        FixedDepthCells = d,
        MinRoomsPerFloor = 4,
        MaxRoomsPerFloor = 4,
        WindowChance = 0.5f,
        UseFixedRandomSeed = false,
        SkipRoofAndCeiling = true,
        GenerateProxyPrefab = false,
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };
}
