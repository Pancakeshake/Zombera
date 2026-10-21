using System.Globalization;
using System.Text;
using UnityEngine;

namespace ZomberaAgent
{
    /// <summary>
    ///     Reports every road-layer folder under ProceduralRoadNetwork: how many MeshFilters it holds and
    ///     the world AABB they cover in total, plus the largest single object.
    ///
    ///     WHY. The sidewalk partition is only half the stated goal — junctions and asphalt use the same
    ///     accumulator, and if either still finalises world-wide then a trim pass still has one untrimmable
    ///     mesh per material. This says which layers are partitioned and which are not, without guessing.
    /// </summary>
    internal static class MeasureRoadLayers
    {
        public static string Run()
        {
            var builder = Object.FindFirstObjectByType<Zombera.World.Roads.CityPrefabRoadNetworkBuilder>();
            if (builder == null)
                return "FAIL: no CityPrefabRoadNetworkBuilder in the active scene.";

            var root = builder.transform.Find("ProceduralRoadNetwork");
            if (root == null)
                return "FAIL: no ProceduralRoadNetwork under the builder.";

            var sb = new StringBuilder();
            sb.AppendLine("scene = " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            sb.AppendLine("layers under ProceduralRoadNetwork = " + root.childCount);
            sb.AppendLine();

            for (var c = 0; c < root.childCount; c++)
            {
                var layer = root.GetChild(c);
                var filters = layer.GetComponentsInChildren<MeshFilter>(true);
                if (filters.Length == 0)
                {
                    sb.AppendLine(layer.name + ": no meshes");
                    continue;
                }

                var total = 0;
                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                var biggest = 0;
                var biggestName = "<none>";

                for (var i = 0; i < filters.Length; i++)
                {
                    var mesh = filters[i].sharedMesh;
                    if (mesh == null)
                        continue;

                    total += mesh.vertexCount;
                    if (mesh.vertexCount > biggest)
                    {
                        biggest = mesh.vertexCount;
                        biggestName = filters[i].name;
                    }

                    var b = mesh.bounds;
                    var t = filters[i].transform;
                    for (var corner = 0; corner < 8; corner++)
                    {
                        var p = t.TransformPoint(new Vector3(
                            (corner & 1) == 0 ? b.min.x : b.max.x,
                            (corner & 2) == 0 ? b.min.y : b.max.y,
                            (corner & 4) == 0 ? b.min.z : b.max.z));
                        min = Vector3.Min(min, p);
                        max = Vector3.Max(max, p);
                    }
                }

                var span = max - min;
                sb.AppendLine(layer.name + ": objects=" + filters.Length + "  totalVerts=" + total +
                              "  distinctMats=" + CountMaterials(filters) +
                              "  span=" + V(span) +
                              "  biggest=" + biggestName + " (" + biggest + " verts)");
            }

            var text = sb.ToString();
            var dir = System.IO.Path.Combine(Application.dataPath, "..", "artifacts/sidewalk-measure");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "road-layers.txt"), text);
            return text;
        }

        private static int CountMaterials(MeshFilter[] filters)
        {
            var names = new System.Collections.Generic.HashSet<string>();
            for (var i = 0; i < filters.Length; i++)
            {
                var renderer = filters[i].GetComponent<MeshRenderer>();
                if (renderer != null && renderer.sharedMaterial != null)
                    names.Add(renderer.sharedMaterial.name);
            }

            return names.Count;
        }

        private static string V(Vector3 v) =>
            "(" + v.x.ToString("F1", CultureInfo.InvariantCulture) + ", " +
            v.y.ToString("F1", CultureInfo.InvariantCulture) + ", " +
            v.z.ToString("F1", CultureInfo.InvariantCulture) + ")";
    }
}
