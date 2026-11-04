using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Zombera.Combat.Firearms;

internal static class Program
{
    private const string Live = @"A:\Zombera";
    private const string P5 = @"A:\Zombera\.claude\worktrees\melee-weapons-da2553\artifacts\melee\p5";

    private static int Main()
    {
        string docPath = Path.Combine(P5, "melee-grips.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(docPath));
        var rows = new List<object>();
        float maxPalm = 0, maxGrip = 0, maxScaleDev = 0;
        foreach (var e in doc.RootElement.GetProperty("entries").EnumerateArray())
        {
            var pos = Vec(e.GetProperty("handLocalPosition"));
            var rot = Quat(e.GetProperty("handLocalRotation"));
            var view = Vec(e.GetProperty("gripPointView"));
            foreach (float hand in new[] { 0.531f, 0.88f, 0.968f, 1.0f })
            {
                var lossy = new Float3(hand, hand, hand);
                var scale = TrueSizeGripMath.WorldTrueLocalScale(lossy);
                var grip = TrueSizeGripMath.GripLocalFromCatalog(pos, rot, TrueSizeGripMath.CatalogPalmOffset);
                var localPos = TrueSizeGripMath.PinnedHandLocalPosition(pos, rot, scale, grip);
                var scaled = new Float3(grip.X * scale.X, grip.Y * scale.Y, grip.Z * scale.Z);
                var palm = localPos + GripAttachMath.Rotate(scaled, rot);
                float palmErr = Dist(palm, TrueSizeGripMath.CatalogPalmOffset) * 1000f;
                float gripErr = Dist(grip, view) * 1000f;
                float dev = Math.Max(Math.Abs(scale.X * hand - 1f),
                    Math.Max(Math.Abs(scale.Y * hand - 1f), Math.Abs(scale.Z * hand - 1f)));
                maxPalm = Math.Max(maxPalm, palmErr); maxGrip = Math.Max(maxGrip, gripErr); maxScaleDev = Math.Max(maxScaleDev, dev);
                rows.Add(new { weapon = e.GetProperty("weaponName").GetString(), race = e.GetProperty("race").GetString(),
                    handScale = hand, palmErrorMm = palmErr, gripLocalVsViewMm = gripErr,
                    worldScale = new[] { scale.X * hand, scale.Y * hand, scale.Z * hand }, worldScaleDeviation = dev });
            }
        }
        var lines = File.ReadAllLines(Path.Combine(Live, @"Assets\01_Game\05_Combat\Weapons_System\WeaponSystem.GripAttach.cs"));
        var quoted = new List<string>();
        for (int i = 114; i < 131 && i < lines.Length; i++) quoted.Add((i + 1) + ": " + lines[i]);
        var output = new
        {
            head = Git("rev-parse HEAD", null),
            functions = new[] {
                "TrueSizeGripMath.WorldTrueLocalScale  WeaponSystem.GripAttach.cs:122",
                "TrueSizeGripMath.GripLocalFromCatalog  WeaponSystem.GripAttach.cs:126-127",
                "TrueSizeGripMath.PinnedHandLocalPosition  WeaponSystem.GripAttach.cs:129-131" },
            liveLines115to130 = quoted,
            linked = new Dictionary<string, string> {
                { "TrueSizeGripMath.cs", Git("hash-object", @"Assets\01_Game\05_Combat\Weapons_System\Firearms\Core\TrueSizeGripMath.cs") },
                { "GripAttachMath.cs", Git("hash-object", @"Assets\01_Game\05_Combat\Weapons_System\Firearms\Core\GripAttachMath.cs") },
                { "ShotGeometry.cs", Git("hash-object", @"Assets\01_Game\05_Combat\Weapons_System\Firearms\Core\ShotGeometry.cs") },
                { "WeaponSystem.GripAttach.cs", Git("hash-object", @"Assets\01_Game\05_Combat\Weapons_System\WeaponSystem.GripAttach.cs") } },
            worst = new { palmErrorMm = maxPalm, gripLocalVsViewMm = maxGrip, worldScaleDeviation = maxScaleDev },
            rows
        };
        File.WriteAllText(Path.Combine(P5, "live-math.json"), JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("LIVE-MATH rows=" + rows.Count + " palm=" + maxPalm.ToString("0.######", CultureInfo.InvariantCulture)
            + " grip=" + maxGrip.ToString("0.######", CultureInfo.InvariantCulture)
            + " scaleDev=" + maxScaleDev.ToString("0.######", CultureInfo.InvariantCulture));
        return 0;
    }

    private static Float3 Vec(JsonElement a) => new Float3(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle());
    private static Quat4 Quat(JsonElement a) => new Quat4(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle(), a[3].GetSingle());
    private static float Dist(Float3 a, Float3 b) { float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z; return (float)Math.Sqrt(x * x + y * y + z * z); }

    private static string Git(string args, string path)
    {
        var info = new ProcessStartInfo("git", "-C \"" + Live + "\" " + args + (path == null ? "" : " \"" + path + "\""))
            { RedirectStandardOutput = true, UseShellExecute = false };
        using var p = Process.Start(info); string text = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(); return text;
    }
}
