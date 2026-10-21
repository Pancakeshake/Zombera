// ExportUmaBodyJson.cs
// Dump UMA's OWN body slots to JSON, in UMA slot space, in metres.
//
// WHY JSON AND NOT FBX. The refit has to happen in Blender against the surface Unity actually wears,
// which means that surface has to exist in the blend in the same coordinate frame as the garment. Going
// through FBX adds two things that are already known to bite here: ModelExporter writes centimetres
// (a factor of 100, which is why the hoodie control needed a 0.01 holder), and the Blender <-> Unity axis
// round trip is exactly the thing that once left the hoodie a half turn out. Writing the numbers
// directly removes both from the equation - the values are whatever `SlotDataAsset.meshData.vertices`
// holds, which is the same space the garment slot is built in.
//
// The file is a flat array per slot: vertices as [x, y, z] triples and triangles as flat index triples.
//
// Run:
//   unity command run_script --file AgentScripts/ExportUmaBodyJson.cs --entry ExportUmaBodyJson.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ExportUmaBodyJson
{
    private const string Race = "HumanMale";
    private const string BodySlotFolder = "Assets/UMA/Content/Core/HumanMale/Slots/Body";
    private const string OutputRelative = "master-shirt-export/uma-body.json";

    /// <summary>
    ///     Both playable races in one call, because the two files are a matched pair: a garment export for
    ///     one race is meaningless without the other race's frame being solved the same way, and asking a
    ///     caller to remember two entry points is how one of them ends up a release behind.
    /// </summary>
    public static string RunAll()
    {
        return "--- HumanMale ---\n" + RunForRace(
                   "HumanMale",
                   "Assets/UMA/Content/Core/HumanMale/Slots/Body",
                   "master-shirt-export/uma-body.json")
               + "\n--- HumanFemale ---\n" + RunForRace(
                   "HumanFemale",
                   // NOT `Slots/Body`: the female body slots live directly in `Slots`, beside the head and
                   // eye variants. FindAssets is recursive, so the parent folder is the correct scope for
                   // both races and the narrower one was only ever right for the male.
                   "Assets/UMA/Content/Core/HumanFemale/Slots",
                   "master-shirt-export/uma-body-female.json");
    }

    public static string Run()
    {
        return RunForRace(Race, BodySlotFolder, OutputRelative);
    }

    /// <summary>The female body in UMA slot space, for solving the female rig's frame in Blender.</summary>
    public static string RunFemale()
    {
        return RunForRace("HumanFemale",
            "Assets/UMA/Content/Core/HumanFemale/Slots",
            "master-shirt-export/uma-body-female.json");
    }

    private static string RunForRace(string race, string slotFolder, string outputRelative)
    {
        if (!UmaRaceSkeleton.TryLoad(race, out var skeleton, out var reason))
            return "refused: " + reason;

        var wanted = new HashSet<string>(skeleton.BodySlotNames);
        var guids = AssetDatabase.FindAssets("t:SlotDataAsset", new[] { slotFolder });
        var json = new StringBuilder();
        var log = new StringBuilder();

        json.Append("{\"race\":\"").Append(race).Append("\",\"slots\":[");
        var written = 0;

        for (var g = 0; g < guids.Length; g++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[g]);
            var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
            if (slot == null || slot.meshData == null || slot.meshData.vertices == null)
                continue;
            if (!wanted.Contains(slot.slotName))
                continue;

            var data = slot.meshData;
            var triangles = new List<int>();
            if (data.submeshes != null)
            {
                for (var s = 0; s < data.submeshes.Length; s++)
                {
                    var tris = data.submeshes[s].getBaseTriangles();
                    if (tris == null)
                        continue;
                    for (var i = 0; i < tris.Length; i++)
                        triangles.Add(tris[i]);
                }
            }

            if (triangles.Count == 0)
                continue;

            if (written > 0)
                json.Append(',');
            written++;

            json.Append("{\"name\":\"").Append(slot.slotName).Append("\",\"vertices\":[");
            for (var v = 0; v < data.vertices.Length; v++)
            {
                if (v > 0)
                    json.Append(',');
                var p = data.vertices[v];
                json.Append('[').Append(F(p.x)).Append(',').Append(F(p.y)).Append(',').Append(F(p.z))
                    .Append(']');
            }

            json.Append("],\"triangles\":[");
            for (var t = 0; t < triangles.Count; t++)
            {
                if (t > 0)
                    json.Append(',');
                json.Append(triangles[t].ToString(CultureInfo.InvariantCulture));
            }

            json.Append("]}");

            log.AppendLine("  " + slot.slotName + " verts=" + data.vertices.Length
                           + " tris=" + (triangles.Count / 3));
        }

        json.Append("]}");

        var root = Path.GetDirectoryName(Application.dataPath);
        if (string.IsNullOrEmpty(root))
            return "refused: no project root";

        var absolute = Path.Combine(root, outputRelative.Replace('/', Path.DirectorySeparatorChar));
        var directory = Path.GetDirectoryName(absolute);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(absolute, json.ToString());

        log.AppendLine("wrote " + absolute + " bytes=" + json.Length + " slots=" + written);
        return log.ToString();
    }

    /// <summary>Invariant, short, and never exponent notation - the file is read by Blender's json.</summary>
    private static string F(float value)
    {
        return value.ToString("F6", CultureInfo.InvariantCulture);
    }
}
