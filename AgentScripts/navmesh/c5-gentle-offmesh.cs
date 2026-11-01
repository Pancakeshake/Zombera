// Read-only, play mode: why is gentle-looking ground off the mesh? Dense grid around points whose smoothed steepness is under the
// agent limit yet with no mesh nearby: raw heightmap-cell slope vs NavMesh presence, and blockers in the area. Control: an on-mesh area.
// Writes artifacts/navmesh-fix/c5-gentle-offmesh.txt.
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.AI;

public static class C5GentleOffMesh
{
    private static readonly Vector2[] Centres =
    {
        new(7700, 7700), new(7700, 7500), new(7500, 7700), new(7300, 7100), new(7300, 7300), new(7500, 6300)
    };

    public static string Run()
    {
        var sb = new StringBuilder();
        var hits = new Collider[256];
        foreach (var c in Centres)
        {
            int total = 0, on = 0, gentleSmooth = 0, gentleSmoothOn = 0, gentleRaw = 0, gentleRawOn = 0, steepRawSmoothGentle = 0;
            float maxRaw = 0f; var heightRes = 0; var cell = 0f;
            for (var ix = -10; ix <= 10; ix++)
            for (var iz = -10; iz <= 10; iz++)
            {
                var x = c.x + ix * 10f; var z = c.y + iz * 10f;
                var t = Find(x, z);
                if (t == null) continue;
                var d = t.terrainData; var p = t.transform.position; var s = d.size;
                heightRes = d.heightmapResolution; cell = s.x / (d.heightmapResolution - 1);
                var y = t.SampleHeight(new Vector3(x, 0f, z)) + p.y;
                var smooth = d.GetSteepness((x - p.x) / s.x, (z - p.z) / s.z);
                var hx = Mathf.Abs(t.SampleHeight(new Vector3(x + cell, 0f, z)) - t.SampleHeight(new Vector3(x - cell, 0f, z))) / (2f * cell);
                var hz = Mathf.Abs(t.SampleHeight(new Vector3(x, 0f, z + cell)) - t.SampleHeight(new Vector3(x, 0f, z - cell))) / (2f * cell);
                var raw = Mathf.Atan(Mathf.Sqrt(hx * hx + hz * hz)) * Mathf.Rad2Deg;
                maxRaw = Mathf.Max(maxRaw, raw);
                var isOn = NavMesh.SamplePosition(new Vector3(x, y, z), out _, 2f, NavMesh.AllAreas);
                total++; if (isOn) on++;
                if (smooth <= 45f) { gentleSmooth++; if (isOn) gentleSmoothOn++; if (raw > 45f) steepRawSmoothGentle++; }
                if (raw <= 45f) { gentleRaw++; if (isOn) gentleRawOn++; }
            }

            var centreT = Find(c.x, c.y);
            var cy = centreT != null ? centreT.SampleHeight(new Vector3(c.x, 0f, c.y)) + centreT.transform.position.y : 0f;
            var blockers = Physics.OverlapBoxNonAlloc(new Vector3(c.x, cy, c.y), new Vector3(100f, 100f, 100f), hits, Quaternion.identity, 1 << 7, QueryTriggerInteraction.Ignore);
            var any = Physics.OverlapBoxNonAlloc(new Vector3(c.x, cy, c.y), new Vector3(100f, 100f, 100f), hits, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            sb.AppendLine("centre=" + c + " y=" + cy.ToString("F1") + " heightRes=" + heightRes + " cell=" + cell.ToString("F2") + " pts=" + total + " on=" + on +
                          " smooth<=45: " + gentleSmoothOn + "/" + gentleSmooth + " raw<=45: " + gentleRawOn + "/" + gentleRaw +
                          " smoothGentleButRawSteep=" + steepRawSmoothGentle + " maxRaw=" + maxRaw.ToString("F0") + " blockers200m=" + blockers + " anyColliders200m=" + any);
        }

        var root = Directory.GetParent(Application.dataPath).FullName;
        File.WriteAllText(Path.Combine(root, "artifacts", "navmesh-fix", "c5-gentle-offmesh.txt"), sb.ToString());
        return "ok";
    }

    private static Terrain Find(float x, float z)
    {
        foreach (var t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            var p = t.transform.position; var s = t.terrainData.size;
            if (x >= p.x && z >= p.z && x < p.x + s.x && z < p.z + s.z) return t;
        }

        return null;
    }
}
