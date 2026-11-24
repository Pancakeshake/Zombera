#if UNITY_EDITOR
// LayoutKitImportJob.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Imports the Blender layout kit and writes the measured &lt;key&gt;.prefab kit.</summary>
    public static class LayoutKitImportJob
    {
        private const string KitFolder = "Assets/02_Shared/Prefabs/Building/Layout_Kit";
        private const string ModelsFolder = KitFolder + "/Models";
        private const string TexturesFolder = KitFolder + "/Textures";
        private const string MaterialsFolder = KitFolder + "/Materials";
        private const string ImportReportPath = "artifacts/house-layout-kit/import-report.txt";

        // The proof input lives in the lab; the job is a one-shot landing tool, not a general kit importer.
        private const string BoxesPath =
            @"A:\ZomberaTemp\house-layout-landing-lab\inputs\kit-boxes.json";

        private const float BoxTolerance = 0.001f;
        private static readonly CultureInfo _invariant = CultureInfo.InvariantCulture;

        private static readonly Regex _boxPattern = new Regex(
            "\"([^\"]+)\"\\s*:\\s*\\{\\s*\"size\"\\s*:\\s*\\[([^\\]]*)\\]\\s*,\\s*\"pivot\"\\s*:\\s*\\[([^\\]]*)\\]",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static string Queue(string kitRoot, string childEuler = "0,0,0", string childScale = "1,1,1")
        {
            if (!EditorJobQueue.TryBegin("import layout kit", () => Run(kitRoot, childEuler, childScale), out var error))
                return "REFUSED: " + error;

            return "queued; read " + ImportReportPath +
                   " when artifacts/jobs/last-job.txt says running=false";
        }

        internal static EditorJobResult Run(string kitRoot, string childEuler, string childScale)
        {
            var artifacts = ArtifactRoot();
            Directory.CreateDirectory(artifacts);
            var lines = new List<string>();
            try
            {
                Import(kitRoot, childEuler, childScale, lines);
                WriteReport(artifacts, lines);
                return EditorJobResult.Success(FirstLines(lines, 2));
            }
            catch (Exception exception)
            {
                lines.Insert(0, "ERROR " + exception.GetType().Name + ": " + exception.Message);
                WriteReport(artifacts, lines);
                return EditorJobResult.Failure(exception.Message, FirstLines(lines, 2));
            }
        }

        private static void Import(string kitRoot, string childEuler, string childScale, List<string> lines)
        {
            SelfCheck();
            if (!Directory.Exists(kitRoot))
                throw new DirectoryNotFoundException("kit root not found: " + kitRoot);

            EnsureFolder(KitFolder);
            EnsureFolder(ModelsFolder);
            EnsureFolder(TexturesFolder);
            EnsureFolder(MaterialsFolder);

            var fbx = Files(Path.Combine(kitRoot, "fbx"), "*.fbx");
            var textures = Files(Path.Combine(kitRoot, "textures"), "*.png");
            if (fbx.Count == 0)
                throw new InvalidOperationException("no FBX under " + Path.Combine(kitRoot, "fbx"));

            CopyAll(fbx, ModelsFolder);
            CopyAll(textures, TexturesFolder);
            ImportTextures(textures);
            var materials = BuildMaterials(textures);
            ImportModels(fbx, materials);
            BuildPrefabs(fbx, childEuler, childScale);

            var boxes = ParseBoxes(BoxesPath);
            if (boxes.Count == 0)
                throw new InvalidOperationException("no expected boxes in " + BoxesPath);

            var measured = MeasurePrefabs(boxes.Keys);
            var mismatches = new List<string>();
            var boxOk = CountMatches(measured, boxes, mismatches);
            var best = BestChild(measured, boxes);

            lines.Add("KIT imported=" + fbx.Count + " textures=" + textures.Count +
                      " materials=" + materials.Count + " prefabs=" + measured.Count +
                      " boxOk=" + boxOk + "/" + boxes.Count +
                      " mismatch=" + (boxes.Count - boxOk));
            lines.Add(best);
            for (var i = 0; i < mismatches.Count && i < 30; i++)
                lines.Add(mismatches[i]);
        }

        private static void WriteReport(string artifacts, List<string> lines)
        {
            File.WriteAllText(Path.Combine(artifacts, "import-report.txt"), string.Join("\n", lines) + "\n");
        }

        private static string FirstLines(List<string> lines, int count)
        {
            var text = new StringBuilder();
            for (var i = 0; i < lines.Count && i < count; i++)
            {
                if (i > 0) text.Append('\n');
                text.Append(lines[i]);
            }

            return text.ToString();
        }
        // ------------------------------------------------------------------ copy / import
        private static List<string> Files(string folder, string pattern)
        {
            var files = new List<string>();
            if (!Directory.Exists(folder)) return files;
            files.AddRange(Directory.GetFiles(folder, pattern));
            files.Sort(StringComparer.Ordinal);
            return files;
        }

        private static void CopyAll(List<string> sources, string destinationFolder)
        {
            foreach (var source in sources)
            {
                var destination = Path.Combine(destinationFolder, Path.GetFileName(source));
                if (SameBytes(source, destination)) continue;
                File.Copy(source, destination, true);
            }
        }

        private static bool SameBytes(string first, string second)
        {
            if (!File.Exists(second)) return false;
            var a = File.ReadAllBytes(first);
            var b = File.ReadAllBytes(second);
            if (a.Length != b.Length) return false;
            for (var i = 0; i < a.Length; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }

        private static void ImportTextures(List<string> sources)
        {
            foreach (var source in sources)
            {
                var name = Path.GetFileName(source);
                var path = TexturesFolder + "/" + name;
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                if (!(AssetImporter.GetAtPath(path) is TextureImporter importer))
                    throw new InvalidOperationException("no TextureImporter for " + path);

                if (name.EndsWith("_normal.png", StringComparison.OrdinalIgnoreCase) &&
                    importer.textureType != TextureImporterType.NormalMap)
                {
                    importer.textureType = TextureImporterType.NormalMap;
                    importer.SaveAndReimport();
                }
            }
        }

        private static Dictionary<string, Material> BuildMaterials(List<string> textures)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (shader == null) throw new InvalidOperationException("no lit shader found");

            var materials = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (var texture in textures)
            {
                var file = Path.GetFileName(texture);
                if (!file.EndsWith("_albedo.png", StringComparison.OrdinalIgnoreCase)) continue;
                var name = file.Substring(0, file.Length - "_albedo.png".Length);
                var path = MaterialsFolder + "/" + name + ".mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                {
                    material = new Material(shader);
                    AssetDatabase.CreateAsset(material, path);
                }

                material.shader = shader;
                material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(TexturesFolder + "/" + file));
                material.SetTexture("_BumpMap",
                    AssetDatabase.LoadAssetAtPath<Texture2D>(TexturesFolder + "/" + name + "_normal.png"));
                // Blender already multiplied the palette tint into this albedo; tinting again would double it.
                material.SetColor("_BaseColor", Color.white);
                material.EnableKeyword("_NORMALMAP");
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
                materials[name] = material;
            }

            return materials;
        }

        private static void ImportModels(List<string> sources, Dictionary<string, Material> materials)
        {
            foreach (var source in sources)
            {
                var path = ModelsFolder + "/" + Path.GetFileName(source);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                if (!(AssetImporter.GetAtPath(path) is ModelImporter importer))
                    throw new InvalidOperationException("no ModelImporter for " + path);

                importer.globalScale = 1f;
                importer.useFileScale = true;
                importer.weldVertices = false;
                importer.optimizeMeshVertices = false;
                importer.optimizeMeshPolygons = false;
                foreach (var pair in materials)
                    importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), pair.Key), pair.Value);
                importer.SaveAndReimport();
            }
        }

        // ------------------------------------------------------------------ prefabs

        private static void BuildPrefabs(List<string> sources, string childEuler, string childScale)
        {
            var euler = ParseVector3(childEuler);
            var scale = ParseVector3(childScale);
            foreach (var source in sources)
            {
                var key = Path.GetFileNameWithoutExtension(source);
                if (key.StartsWith("K_", StringComparison.Ordinal)) key = key.Substring(2);
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelsFolder + "/" + Path.GetFileName(source));
                if (model == null) throw new InvalidOperationException("model did not import: " + source);

                var root = new GameObject(key);
                try
                {
                    var child = (GameObject)PrefabUtility.InstantiatePrefab(model);
                    child.transform.SetParent(root.transform, false);
                    // Compose with the importer's root transform (Blender FBX: -90 X, x100); overwriting it shrank every piece.
                    child.transform.localRotation = Quaternion.Euler(euler) * child.transform.localRotation;
                    child.transform.localScale = Vector3.Scale(scale, child.transform.localScale);
                    PrefabUtility.SaveAsPrefabAsset(root, KitFolder + "/" + key + ".prefab");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
        }

        private static Dictionary<string, Bounds> MeasurePrefabs(IEnumerable<string> keys)
        {
            var measured = new Dictionary<string, Bounds>(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(KitFolder + "/" + key + ".prefab");
                if (prefab == null) continue;
                measured[key] = Measure(prefab);
            }

            return measured;
        }

        private static Bounds Measure(GameObject prefab)
        {
            var root = prefab.transform;
            var bounds = new Bounds();
            var found = false;
            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;
                var vertices = mesh.vertices;
                if (vertices.Length == 0)
                {
                    for (var i = 0; i < 8; i++)
                    {
                        var local = mesh.bounds;
                        var corner = new Vector3(
                            (i & 1) == 0 ? local.min.x : local.max.x,
                            (i & 2) == 0 ? local.min.y : local.max.y,
                            (i & 4) == 0 ? local.min.z : local.max.z);
                        Encapsulate(ref bounds, ref found,
                            root.InverseTransformPoint(filter.transform.TransformPoint(corner)));
                    }

                    continue;
                }

                foreach (var vertex in vertices)
                    Encapsulate(ref bounds, ref found,
                        root.InverseTransformPoint(filter.transform.TransformPoint(vertex)));
            }

            return found ? bounds : new Bounds(Vector3.zero, Vector3.zero);
        }

        private static void Encapsulate(ref Bounds bounds, ref bool found, Vector3 point)
        {
            if (!found)
            {
                bounds.center = point;
                bounds.size = Vector3.zero;
                found = true;
            }
            else
            {
                bounds.Encapsulate(point);
            }
        }

        // ------------------------------------------------------------------ box comparison

        // One tiny self-check for the only parser here; the real boxes file is the integration check.
        private static void SelfCheck()
        {
            var match = _boxPattern.Match("{\"a_b\":{\"size\":[1,2.5,-3],\"pivot\":[0.5,1,0]}}");
            Debug.Assert(match.Success && ParseVector3(match.Groups[2].Value) == new Vector3(1f, 2.5f, -3f) &&
                         ParseVector3(match.Groups[3].Value) == new Vector3(0.5f, 1f, 0f), "box parse");
        }

        private static Dictionary<string, Box> ParseBoxes(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("expected boxes not found", path);
            var text = File.ReadAllText(path);
            var boxes = new Dictionary<string, Box>(StringComparer.Ordinal);
            foreach (Match match in _boxPattern.Matches(text))
            {
                var key = match.Groups[1].Value;
                if (boxes.ContainsKey(key)) continue;
                boxes[key] = new Box(ParseVector3(match.Groups[2].Value), ParseVector3(match.Groups[3].Value));
            }

            return boxes;
        }

        private static int CountMatches(Dictionary<string, Bounds> measured, Dictionary<string, Box> boxes,
            List<string> mismatches)
        {
            var matched = 0;
            var keys = new List<string>(boxes.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                var expected = boxes[key];
                if (!measured.TryGetValue(key, out var bounds))
                {
                    mismatches.Add("MISMATCH " + key + " missing prefab vs expected " + BoxText(expected));
                    continue;
                }

                var size = bounds.size;
                var pivot = -bounds.min;
                var matches = SameBox(size, pivot, expected);
                Debug.Log("KIT " + key + (matches ? " OK" : " MISMATCH measured " + BoxText(size, pivot) +
                          " vs expected " + BoxText(expected)));
                if (matches) matched++;
                else
                    mismatches.Add("MISMATCH " + key + " measured " + BoxText(size, pivot) +
                                   " vs expected " + BoxText(expected));
            }

            return matched;
        }

        private static string BestChild(Dictionary<string, Bounds> measured, Dictionary<string, Box> boxes)
        {
            var candidates = new[]
            {
                new Candidate("0,0,0", Vector3.one),
                new Candidate("0,0,0", new Vector3(-1f, 1f, 1f)),
                new Candidate("0,180,0", Vector3.one),
                new Candidate("-90,0,0", Vector3.one),
                new Candidate("90,0,0", Vector3.one)
            };

            var best = candidates[0];
            var bestCount = -1;
            foreach (var candidate in candidates)
            {
                var count = CountCandidate(measured, boxes, candidate);
                if (count <= bestCount) continue;
                best = candidate;
                bestCount = count;
            }

            return "BEST child=" + best.Euler + ";" + VectorText(best.Scale) + " ok=" + bestCount + "/" + boxes.Count;
        }

        // shortcut: candidate bounds are the measured AABB, exact only while the prefab was built with an
        // identity child transform; upgrade this when Queue starts taking a rotated child.
        private static int CountCandidate(Dictionary<string, Bounds> measured, Dictionary<string, Box> boxes,
            Candidate candidate)
        {
            var matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(ParseVector3(candidate.Euler)), candidate.Scale);
            var count = 0;
            foreach (var pair in boxes)
            {
                if (!measured.TryGetValue(pair.Key, out var bounds)) continue;
                var min = bounds.min;
                var max = bounds.max;
                var transformed = new Bounds();
                var found = false;
                for (var i = 0; i < 8; i++)
                {
                    var corner = new Vector3(
                        (i & 1) == 0 ? min.x : max.x,
                        (i & 2) == 0 ? min.y : max.y,
                        (i & 4) == 0 ? min.z : max.z);
                    Encapsulate(ref transformed, ref found, matrix.MultiplyPoint3x4(corner));
                }

                if (found && SameBox(transformed.size, -transformed.min, pair.Value)) count++;
            }

            return count;
        }

        private static bool SameBox(Vector3 size, Vector3 pivot, Box expected)
        {
            return Near(size.x, expected.Size.x) && Near(size.y, expected.Size.y) && Near(size.z, expected.Size.z) &&
                   Near(pivot.x, expected.Pivot.x) && Near(pivot.y, expected.Pivot.y) &&
                   Near(pivot.z, expected.Pivot.z);
        }

        private static bool Near(float actual, float expected) => Mathf.Abs(actual - expected) <= BoxTolerance + 1e-5f;

        private static string BoxText(Box box) => BoxText(box.Size, box.Pivot);

        private static string BoxText(Vector3 size, Vector3 pivot) =>
            "size=" + VectorText(size) + " pivot=" + VectorText(pivot);

        private static string VectorText(Vector3 value) =>
            value.x.ToString("0.###", _invariant) + "," +
            value.y.ToString("0.###", _invariant) + "," +
            value.z.ToString("0.###", _invariant);

        private static Vector3 ParseVector3(string text)
        {
            var parts = text.Split(',');
            if (parts.Length != 3)
                throw new FormatException("expected three comma-separated numbers, got '" + text + "'");
            return new Vector3(Parse(parts[0]), Parse(parts[1]), Parse(parts[2]));
        }

        private static float Parse(string text) =>
            float.Parse(text.Trim(), NumberStyles.Float, _invariant);

        // ------------------------------------------------------------------ helpers
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parts = path.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static string ArtifactRoot()
        {
            var parent = Directory.GetParent(Application.dataPath);
            return Path.Combine(parent != null ? parent.FullName : Application.dataPath,
                "artifacts", "house-layout-kit");
        }

        private readonly struct Box
        {
            internal readonly Vector3 Size;
            internal readonly Vector3 Pivot;

            internal Box(Vector3 size, Vector3 pivot)
            {
                Size = size;
                Pivot = pivot;
            }
        }

        private readonly struct Candidate
        {
            internal readonly string Euler;
            internal readonly Vector3 Scale;

            internal Candidate(string euler, Vector3 scale)
            {
                Euler = euler;
                Scale = scale;
            }
        }
    }
}
#endif
