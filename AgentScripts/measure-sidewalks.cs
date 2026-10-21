using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace ZomberaAgent
{
    /// <summary>
    ///     Measures the sidewalk layer: how many combined objects there are, how many vertices each holds,
    ///     and where each one sits in the world.
    ///
    ///     WHAT IT IS FOR. The sidewalk layer used to collapse to ONE combined object for the whole world
    ///     (2,001,680 verts over a 10.25 km x 8.40 km AABB). This reports the object count, the per-object
    ///     vert counts and the union bounds, so "it is per-city now" is a measurement rather than a claim.
    ///
    ///     THE TOTAL IS THE REGRESSION TEST. Partitioning moves vertices between meshes; it must not create
    ///     or drop any. The total is compared against the 2,001,680 baseline, and any gap is reported
    ///     rather than explained away.
    /// </summary>
    internal static class MeasureSidewalks
    {
        private const int BaselineTotalVerts = 2001680;

        public static string Run()
        {
            var builder = Object.FindFirstObjectByType<Zombera.World.Roads.CityPrefabRoadNetworkBuilder>();
            if (builder == null)
                return "FAIL: no CityPrefabRoadNetworkBuilder in the active scene.";

            var root = builder.transform.Find("ProceduralRoadNetwork");
            if (root == null)
                return "FAIL: no ProceduralRoadNetwork under the builder.";

            var sidewalks = root.Find("Sidewalks");
            if (sidewalks == null)
                return "FAIL: no Sidewalks folder under ProceduralRoadNetwork.";

            var sb = new StringBuilder();
            sb.AppendLine("scene = " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            sb.AppendLine("sidewalks childCount = " + sidewalks.childCount);

            var filters = sidewalks.GetComponentsInChildren<MeshFilter>(true);
            var total = 0;
            var worldMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var worldMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var perFolder = new Dictionary<string, int>();

            sb.AppendLine();
            sb.AppendLine("PER OBJECT (name | verts | local mesh bounds | world position | lossyScale)");
            for (var i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                var mesh = filter.sharedMesh;
                if (mesh == null)
                    continue;

                var verts = mesh.vertexCount;
                total += verts;

                var t = filter.transform;
                var lossy = t.lossyScale;
                var b = mesh.bounds;
                var localMin = b.min;
                var localMax = b.max;

                sb.AppendLine("  " + Path(filter.transform) +
                              " | verts=" + verts +
                              " | meshBoundsCenter=" + V(b.center) + " size=" + V(b.size) +
                              " | worldPos=" + V(t.position) + " lossyScale=" + V(lossy));

                // Accumulate the TRUE world AABB through the transform chain rather than trusting the local
                // bounds: an identity parent chain makes this identical to the mesh bounds, and any
                // difference is precisely the transform offset the per-city folders must not introduce.
                AccumulateWorldBounds(t, localMin, localMax, ref worldMin, ref worldMax);

                var folder = t.parent != null ? t.parent.name : "<root>";
                perFolder.TryGetValue(folder, out var running);
                perFolder[folder] = running + verts;
            }

            sb.AppendLine();
            sb.AppendLine("TOTAL objects=" + filters.Length + "  TOTAL verts=" + total +
                          "  baseline=" + BaselineTotalVerts + "  delta=" + (total - BaselineTotalVerts));
            if (total != BaselineTotalVerts)
                sb.AppendLine("  NOTE: total differs from the baseline - a partition may not add or drop verts.");
            sb.AppendLine("UNION world AABB (from transform.TransformPoint of each mesh's local bounds)");
            sb.AppendLine("  min=" + V(worldMin) + "  max=" + V(worldMax) +
                          "  span=" + V(worldMax - worldMin));

            sb.AppendLine();
            sb.AppendLine("VERTS PER SITE FOLDER");
            foreach (var pair in perFolder)
                sb.AppendLine("  " + pair.Key + " = " + pair.Value);

            // Transform sanity on every ancestor of the layer: world-space vertices are only correct while
            // every node above them is identity, which is what the per-city folders must not break.
            sb.AppendLine();
            sb.AppendLine("ANCESTOR CHAIN (name | position | lossyScale)");
            var node = sidewalks;
            while (node != null)
            {
                sb.AppendLine("  " + node.name + " | " + V(node.position) + " | " + V(node.lossyScale));
                node = node.parent;
            }

            var text = sb.ToString();
            var dir = System.IO.Path.Combine(Application.dataPath, "..", "artifacts/sidewalk-measure");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "sidewalks.txt"), text);
            return text;
        }

        /// <summary>
        ///     Folds one object's local mesh bounds into a world AABB, transformed through its parent chain.
        ///     All eight corners are taken: the chain is expected to be identity, but taking the corners
        ///     means a rotation or a scale would show up as a wider AABB instead of being missed.
        /// </summary>
        private static void AccumulateWorldBounds(
            Transform t,
            Vector3 localMin,
            Vector3 localMax,
            ref Vector3 worldMin,
            ref Vector3 worldMax)
        {
            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    (corner & 1) == 0 ? localMin.x : localMax.x,
                    (corner & 2) == 0 ? localMin.y : localMax.y,
                    (corner & 4) == 0 ? localMin.z : localMax.z);
                var world = t.TransformPoint(point);
                worldMin = Vector3.Min(worldMin, world);
                worldMax = Vector3.Max(worldMax, world);
            }
        }

        private static string Path(Transform t)
        {
            var chain = new List<string>(4);
            var node = t;
            while (node != null)
            {
                chain.Add(node.name);
                node = node.parent;
            }

            chain.Reverse();
            return string.Join("/", chain);
        }

        private static string V(Vector3 v) =>
            "(" + v.x.ToString("F2", CultureInfo.InvariantCulture) + ", " +
            v.y.ToString("F2", CultureInfo.InvariantCulture) + ", " +
            v.z.ToString("F2", CultureInfo.InvariantCulture) + ")";
    }
}
