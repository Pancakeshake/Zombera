// Runs the slot probe's REAL ChainSampleReader (compiled with GRIP_SHEET_OFFLINE) on chain-sample.json
// and compares every component it returns against an independent System.Text.Json read of the same file.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

internal static class Program
{
    private const string Sample = @"A:\Zombera\.claude\worktrees\melee-weapons-da2553\artifacts\melee\p5\chain-sample.json";
    private static readonly string[] Weapons = { "FryingPan", "Fire_Axe", "Pool_cue", "SledgeHammer", "Katana" };

    private static int Main()
    {
        string json = File.ReadAllText(Sample);
        using var doc = JsonDocument.Parse(json);
        JsonElement weapons = doc.RootElement.GetProperty("weapons");
        int failures = 0;
        foreach (string weapon in Weapons)
        {
            List<float[]> flip, noflip;
            string error;
            bool ok = ChainSampleReader.TryRead(json, weapon, out flip, out noflip, out error);
            Console.WriteLine("== " + weapon + " TryRead=" + ok + " error=" + (error ?? "null"));
            if (!ok) { failures++; continue; }
            JsonElement block = weapons.GetProperty(weapon);
            float[] maxDiff = { 0f, 0f };
            int count = 0;
            Compare(block.GetProperty("predictedWithFlip"), flip, ref maxDiff[0], ref count);
            Compare(block.GetProperty("predictedNoFlip"), noflip, ref maxDiff[1], ref count);
            Console.WriteLine("   count=" + flip.Count + "/" + noflip.Count + " componentsCompared=" + count +
                              " maxAbsDiffFlip=" + maxDiff[0].ToString("R", CultureInfo.InvariantCulture) +
                              " maxAbsDiffNoFlip=" + maxDiff[1].ToString("R", CultureInfo.InvariantCulture));
            Print("flip", flip); Print("noflip", noflip);
        }
        Console.WriteLine("FAILURES=" + failures);
        return failures == 0 ? 0 : 1;
    }

    private static void Compare(JsonElement array, List<float[]> parsed, ref float maxDiff, ref int count)
    {
        int i = 0;
        foreach (JsonElement vector in array.EnumerateArray())
        {
            for (int k = 0; k < 3; k++)
            {
                float file = vector[k].GetSingle();
                float got = parsed[i][k];
                maxDiff = Math.Max(maxDiff, Math.Abs(file - got));
                count++;
            }
            i++;
        }
        if (i != parsed.Count) maxDiff = float.PositiveInfinity;
    }

    private static void Print(string label, List<float[]> values)
    {
        Console.WriteLine("   " + label + " first3 " + Triple(values[0]) + " | " + Triple(values[1]) + " | " + Triple(values[2]));
        int n = values.Count;
        Console.WriteLine("   " + label + " last3  " + Triple(values[n - 3]) + " | " + Triple(values[n - 2]) + " | " + Triple(values[n - 1]));
    }

    private static string Triple(float[] v)
    {
        return "[" + F(v[0]) + "," + F(v[1]) + "," + F(v[2]) + "]";
    }

    private static string F(float v)
    {
        return v.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
