using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace ZomberaAgent
{
    /// <summary>
    ///     Calls <see cref="CityRoadMeshQuery.CollectRoadMeshes" /> against the exact root the building
    ///     placement pass uses, and reports which meshes it found.
    ///
    ///     WHY THIS IS THE LOAD-BEARING CHECK. Every building resolves which way it faces, and therefore
    ///     where its door path runs, by measuring its distance to the collected road meshes. The sidewalk
    ///     layer is now nested one level deeper (Sidewalks/&lt;city&gt;/Combined_...), and the query
    ///     descends into mesh-less transforms. If that descent did not reach the per-city meshes, every
    ///     building would silently fall back to its geometric heuristic - no exception, no error, just
    ///     buildings facing the wrong way. This reports the count and vertex total the query actually
    ///     returns, so "still discoverable" is measured rather than argued.
    /// </summary>
    internal static class CheckRoadMeshQuery
    {
        public static string Run()
        {
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            if (builder == null)
                return "FAIL: no CityPrefabRoadNetworkBuilder in the active scene.";

            // The same root the placement pass hands the query.
            var root = ProceduralCityRoadBuilder.FindNetworkRoot(builder.transform);
            if (root == null)
                return "FAIL: ProceduralCityRoadBuilder.FindNetworkRoot returned null.";

            var collected = CityRoadMeshQuery.CollectRoadMeshes(root);
            var sb = new StringBuilder();
            sb.AppendLine("root = " + root.name + "  (same root ResolveRoadObjectsRoot returns)");

            var totalVerts = 0L;
            var sidewalk = 0;
            var sidewalkVerts = 0L;
            var names = new HashSet<string>();

            for (var i = 0; i < collected.Count; i++)
            {
                var info = collected[i];
                var mesh = info.mesh;
                if (mesh == null)
                    continue;

                totalVerts += mesh.vertexCount;
                var path = Path(info.transform);
                names.Add(path);
                if (path.IndexOf("/Sidewalks/", System.StringComparison.Ordinal) < 0)
                    continue;

                sidewalk++;
                sidewalkVerts += mesh.vertexCount;
                sb.AppendLine("  SIDEWALK  " + path + "  verts=" + mesh.vertexCount +
                              "  samples=" + (info.samplesXZ != null ? info.samplesXZ.Length : 0) +
                              "  boundsMin=" + V(info.boundsMin) + " boundsMax=" + V(info.boundsMax));
            }

            sb.AppendLine();
            sb.AppendLine("collected meshes   = " + collected.Count + "  totalVerts=" + totalVerts);
            sb.AppendLine("sidewalk meshes    = " + sidewalk + "  verts=" + sidewalkVerts);
            sb.AppendLine("distinct paths     = " + names.Count);

            var text = sb.ToString();
            var dir = System.IO.Path.Combine(Application.dataPath, "..", "artifacts/sidewalk-measure");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "road-mesh-query.txt"), text);
            return text;
        }

        private static string Path(Transform t)
        {
            var chain = new List<string>(8);
            var node = t;
            while (node != null)
            {
                chain.Add(node.name);
                node = node.parent;
            }

            chain.Reverse();
            return string.Join("/", chain);
        }

        private static string V(Vector2 v) => "(" + v.x.ToString("F0") + ", " + v.y.ToString("F0") + ")";
    }
}
