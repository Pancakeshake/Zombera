// Checks a generated building for the two things a tool-driven run applies that a bare one does not:
// PAINTS (materials on the wall/floor/ceiling renderers) and ROOM VISUALS (the coloured floor overlays).
//
// Read-only. Writes artifacts/generated-look.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class CheckGeneratedLook
{
    public static string Run()
    {
        const string folder =
            "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x3";

        // THE NEWEST, because each run writes a fresh numbered file and checking the previous one reports the
        // previous run's settings — which is what happened the first time this was run.
        var newest = string.Empty;
        var newestTime = System.DateTime.MinValue;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
        {
            var p = AssetDatabase.GUIDToAssetPath(guid);
            var written = System.IO.File.GetLastWriteTime(p);
            if (written <= newestTime)
                continue;

            newestTime = written;
            newest = p;
        }

        var report = new StringBuilder(4096);
        var prefab = string.IsNullOrEmpty(newest) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(newest);
        if (prefab == null)
            return Fail($"no prefab under '{folder}'", report);

        report.AppendLine($"prefab: {newest}");
        report.AppendLine();

        var materials = new Dictionary<string, int>(64);
        var noMaterial = 0;
        var renderers = prefab.GetComponentsInChildren<Renderer>(true);

        foreach (var r in renderers)
        {
            var shared = r.sharedMaterials;
            if (shared == null || shared.Length == 0)
            {
                noMaterial++;
                continue;
            }

            foreach (var m in shared)
            {
                var name = m == null ? "(null)" : m.name;
                materials.TryGetValue(name, out var count);
                materials[name] = count + 1;
            }
        }

        report.AppendLine($"renderers: {renderers.Length}   with no material: {noMaterial}");
        report.AppendLine($"distinct materials: {materials.Count}");
        foreach (var pair in materials)
            report.AppendLine($"    {pair.Key,-46} x{pair.Value}");

        // ROOM VISUALS — the coloured floor overlays, found by name rather than by guesswork.
        var visuals = new List<string>(16);
        foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.IndexOf("Visual", System.StringComparison.OrdinalIgnoreCase) >= 0)
                visuals.Add(t.name);
        }

        report.AppendLine();
        report.AppendLine($"room-visual objects: {visuals.Count}");
        foreach (var v in visuals)
            report.AppendLine($"    {v}");

        // "HIDE ROOF & CEILINGS" SWITCHES THE GROUPS OFF, so the interior shell reads without them. Hidden and
        // not removed — the objects are still in the prefab — so the test is their ACTIVE state, not their
        // presence.
        report.AppendLine();
        report.AppendLine("roof / ceiling group state:");
        foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (t.parent != prefab.transform)
                continue;

            if (t.name.IndexOf("Roof", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                t.name.IndexOf("Ceiling", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            report.AppendLine($"    {t.name,-24} activeSelf {t.gameObject.activeSelf}");
        }

        report.AppendLine();
        report.AppendLine(materials.Count > 1 && visuals.Count > 0
            ? "OK — both paints and room visuals are present."
            : "!! MISSING — paints and/or room visuals did not reach the prefab.");

        File.WriteAllText("artifacts/generated-look.txt", report.ToString());
        return report.ToString();
    }

    private static string Fail(string why, StringBuilder report)
    {
        report.AppendLine($"STOPPED: {why}");
        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/generated-look.txt", report.ToString());
        return report.ToString();
    }
}
