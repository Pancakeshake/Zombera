using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Generates buildings with the far-face pass live and checks its own success criterion: after the
///     pass, no piece should still have BOTH ends agreeing on a needed shift. Also prints the span of
///     the 6x5 piece the pass is modelled on, which should now sit one wall thickness along its run.
/// </summary>
public static class ProbeFarFaceVerify
{
    private const float Cell = 3f;
    private const float Eps = 0.0002f;
    private const int Count = 6;
    private const int TimeBudgetMs = 20000;

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var made = 0;
        var residual = 0;
        var disagreements = 0;

        for (var i = 0; i < Count; i++)
        {
            if (clock.ElapsedMilliseconds > TimeBudgetMs)
            {
                Sb.AppendLine("STOPPED after " + made + " buildings");
                break;
            }

            var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(6, 5, 4 + i % 3));
            if (string.IsNullOrEmpty(path)) continue;
            AssetDatabase.Refresh();
            made++;

            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null) Check(go, residual, ref residual, ref disagreements);
            AssetDatabase.DeleteAsset(path);
        }

        Sb.AppendLine();
        Sb.AppendLine("generated=" + made + "  piecesStillWantingShift=" + residual +
                      "  disagreeingPieces=" + disagreements + "  elapsedMs=" + clock.ElapsedMilliseconds);
        File.WriteAllText("artifacts/probe-farfaceverify.txt", Sb.ToString());
        Debug.Log("ProbeFarFaceVerify made=" + made + " residual=" + residual);
    }

    private static void Check(GameObject go, int before, ref int residual, ref int disagreements)
    {
        var all = new List<P>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;
            var c = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            var runsX = e.x >= e.z;
            all.Add(new P
            {
                Name = t.name,
                RunsX = runsX,
                RunLo = runsX ? c.x - e.x : c.z - e.z,
                RunHi = runsX ? c.x + e.x : c.z + e.z,
                AcrossLo = runsX ? c.z - e.z : c.x - e.x,
                AcrossHi = runsX ? c.z + e.z : c.x + e.x
            });
        }

        foreach (var p in all)
        {
            var lo = Want(p, p.RunLo, all);
            var hi = Want(p, p.RunHi, all);
            if (float.IsNaN(lo) && float.IsNaN(hi)) continue;
            var a = float.IsNaN(lo) ? hi : lo;
            var b = float.IsNaN(hi) ? lo : hi;

            if (Mathf.Abs(a) < Eps && Mathf.Abs(b) < Eps) continue;
            if (Mathf.Abs(a - b) > Eps)
            {
                disagreements++;
                continue;
            }

            residual++;
            Sb.AppendLine("  RESIDUAL " + p.Name + "  wants " + F(a) +
                          "  span " + F(p.RunLo) + ".." + F(p.RunHi));
        }

        // The modelled case, if this building has it.
        foreach (var p in all)
        {
            if (p.Name != "IntWall_2_3_04") continue;
            Sb.AppendLine("  6x5 reference piece " + p.Name.ToString(CultureInfo.InvariantCulture) +
                          "  run=" + (p.RunsX ? "X" : "Z") +
                          "  span " + F(p.RunLo) + ".." + F(p.RunHi));
        }
    }

    private static float Want(P p, float end, List<P> all)
    {
        var best = float.NaN;
        const float halfRun = 1.5f;   // CellSize is private to the generator; the kit wall is 3 m long.

        foreach (var q in all)
        {
            if (ReferenceEquals(q, p) || q.RunsX == p.RunsX) continue;
            if (end < q.AcrossLo - Eps || end > q.AcrossHi + Eps) continue;

            var overlapLo = Mathf.Max(p.AcrossLo, q.RunLo);
            var overlapHi = Mathf.Min(p.AcrossHi, q.RunHi);
            if (overlapHi - overlapLo <= Eps) continue;

            var near = Mathf.Min(q.AcrossLo, q.AcrossHi);
            var far = Mathf.Max(q.AcrossLo, q.AcrossHi);
            if (Mathf.Abs(end - far) < Mathf.Abs(end - near)) return 0f;

            best = far - end;
        }

        return best;
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static GeneratorSettings MakeSettings(int w, int d, int rooms) => new()
    {
        BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
        UseManualGeneration = true,
        FloorCount = 1,
        GroundDoorCount = 1,
        FixedWidthCells = w,
        FixedDepthCells = d,
        MinRoomsPerFloor = rooms,
        MaxRoomsPerFloor = rooms,
        WindowChance = 0.5f,
        UseFixedRandomSeed = false,
        SkipRoofAndCeiling = true,
        GenerateProxyPrefab = false,
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };

    private sealed class P
    {
        public string Name;
        public bool RunsX;
        public float RunLo;
        public float RunHi;
        public float AcrossLo;
        public float AcrossHi;
    }
}
