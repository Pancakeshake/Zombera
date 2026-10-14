#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Renames the living room's props to <c>{Kind}_{X}x{Z}x{Y}_{Colour}</c>, with the Kind taken from the
    ///     piles the user stacked in the scene and the size and colour MEASURED.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE FAMILIES ARE THE USER'S, NOT A GUESS FROM GEOMETRY. Five piles in the Prop Studio scene, laid out
    ///     along Z, name the five kinds top to bottom — and the boundary between the "3+ seater" pile and the
    ///     "2+ seater" one is NOT derivable from the models: measured, nine of the fifteen sofas in the 2+ pile
    ///     seat three. So the membership below is transcribed from the scene rather than computed.
    ///     </para>
    ///     <para>
    ///     TWO PROPS ARE NOT IN THE SCENE and are placed by measurement instead: <c>Sofa24</c> seats two and goes
    ///     with the 2+ seaters, and <c>Chair48</c> is a 0.90 x 0.91 m platform 0.40 m tall with no backrest — the
    ///     same shape as the ottomans — so it goes with those.
    ///     </para>
    ///     <para>
    ///     RENAMING IS SAFE FOR THE PALETTE because <c>AssetDatabase.RenameAsset</c> keeps the GUID, and every
    ///     lookup in the placement code resolves by GUID first and name second. The child rules name their parent
    ///     by ROLE, so no rule needs editing.
    ///     </para>
    /// </remarks>
    public static class LivingRoomRenameTool
    {
        private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

        /// <summary>
        ///     The five seating piles the user made, plus the modular set split into the four kinds they sorted it
        ///     into, all transcribed from the scene rather than guessed from geometry.
        /// </summary>
        /// <remarks>
        ///     THE MODULAR SET IS FOUR KINDS, NOT ONE, and the scene is again the only thing that says so: a
        ///     0.82 x 0.82 module and a 0.82 x 1.48 one are both "a modular sofa piece" by measurement, and the
        ///     difference between a run module, a corner and an end is which faces it offers to its neighbours —
        ///     which nothing in the mesh records. Sorted by the piles the user laid out: ottomans (backless and
        ///     low), run pieces (one seat with a back), corners (square, full height) and ends (the deep chaise
        ///     modules).
        /// </remarks>
        private static readonly (string Kind, string[] Members)[] Families =
        {
            ("Armchair", new[]
            {
                "Chair11", "Chair12", "Chair13", "Chair14", "Chair15", "Chair16", "Chair42",
                "Sofa02", "Sofa04", "Sofa07", "Sofa09", "Sofa12", "Sofa14", "Sofa20",
                "Sofa27", "Sofa28", "Sofa30", "Sofa32", "Sofa34", "Sofa37", "Sofa50",
            }),
            ("3+Seater", new[] { "Sofa01", "Sofa03", "Sofa08", "Sofa13", "Sofa19", "Sofa33" }),
            ("Ottoman", new[] { "Sofa05", "Sofa10", "Chair48", "Sofa41", "Sofa48" }),
            ("2+Seater", new[]
            {
                "Sofa06", "Sofa11", "Sofa15", "Sofa16", "Sofa17", "Sofa18", "Sofa21", "Sofa22",
                "Sofa23", "Sofa24", "Sofa25", "Sofa26", "Sofa29", "Sofa31", "Sofa35", "Sofa36",
            }),
            ("RunPiece", new[] { "Sofa39", "Sofa46" }),
            ("Corner", new[] { "Sofa38", "Sofa40", "Sofa42", "Sofa49" }),
            ("End", new[] { "Sofa43", "Sofa44", "Sofa45", "Sofa47" }),
        };

        /// <summary>How many vertices are sampled per prefab when reading the colour off the texture.</summary>
        private const int ColourSamples = 96;

        public static string Queue() =>
            EditorJobQueue.TryBegin("rename living room props", Job, out var error) ? null : error;

        private static EditorJobResult Job()
        {
            var text = Apply();
            return EditorJobResult.Success(text);
        }

        [MenuItem(MenuPaths.WorldProps + "Rename Living Room Props", priority = -877)]
        private static void RenameFromMenu()
        {
            Debug.Log(Apply());
        }

        public static string Apply()
        {
            var report = new StringBuilder(8192);
            var renamed = 0;
            var failed = 0;

            var byStem = IndexByModelChild(report);

            foreach (var (kind, members) in Families)
            {
                for (var i = 0; i < members.Length; i++)
                {
                    var stem = members[i];

                    if (!byStem.TryGetValue(stem, out var path))
                    {
                        report.AppendLine($"  ?? '{stem}' not found in the folder");
                        failed++;
                        continue;
                    }

                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null)
                    {
                        report.AppendLine($"  ?? '{stem}' at '{path}' did not load");
                        failed++;
                        continue;
                    }

                    var built = Unique(path, BuildName(prefab, kind, out var detail));
                    report.AppendLine($"  {stem,-9} -> {built}   {detail}");

                    if (AssetDatabase.RenameAsset(path, built) is { Length: > 0 } error)
                    {
                        report.AppendLine($"     !! rename failed: {error}");
                        failed++;
                        continue;
                    }

                    renamed++;
                }
            }

            AssetDatabase.SaveAssets();
            RestoreReadability();
            AssetDatabase.Refresh();

            report.Insert(0, $"[LivingRoomRenameTool] renamed {renamed}, {failed} problem(s), " +
                             $"tables and cushions untouched.\n");
            Directory.CreateDirectory("artifacts");
            File.WriteAllText("artifacts/livingroom-rename.txt", report.ToString());
            return $"wrote artifacts/livingroom-rename.txt ({renamed} renamed, {failed} failed)";
        }

        /// <summary>
        ///     Every prefab in the folder, keyed by the stem of its <c>_model</c> CHILD.
        /// </summary>
        /// <remarks>
        ///     THE MODEL CHILD IS THE ONE NAME A RENAME DOES NOT TOUCH, and that is what makes this tool safe to
        ///     run twice. The first pass renamed the files, so a lookup on <c>{stem} Variant.prefab</c> would find
        ///     nothing the second time and the tool would report every prop missing — which is exactly what a
        ///     re-run after a measure or an importer change would do. The child keeps the original stem, and it is
        ///     also what the scene's own instances carry.
        /// </remarks>
        private static Dictionary<string, string> IndexByModelChild(StringBuilder report)
        {
            var map = new Dictionary<string, string>(64);

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                var stem = ModelStem(prefab);
                if (stem == null)
                {
                    report.AppendLine($"  (no _model child on '{Path.GetFileName(path)}' — skipped)");
                    continue;
                }

                map[stem] = path;
            }

            return map;
        }

        private static string ModelStem(GameObject prefab)
        {
            for (var i = 0; i < prefab.transform.childCount; i++)
            {
                var name = prefab.transform.GetChild(i).name;
                if (name.EndsWith("_model", System.StringComparison.Ordinal))
                    return name.Substring(0, name.Length - "_model".Length);
            }

            return null;
        }

        /// <summary>
        ///     The name, with a letter appended if that name is already taken.
        /// </summary>
        /// <remarks>
        ///     THE BOX ALONE DOES NOT IDENTIFY A PROP. Four of these failed to rename on the first run because two
        ///     different models measured to the same centimetre in all three axes; the pack's own convention for
        ///     that is a trailing <c>_b</c>, which is what the shower columns already use.
        /// </remarks>
        private static string Unique(string sourcePath, string name)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{name}.prefab") == null)
                return name;

            for (var suffix = 'b'; suffix <= 'z'; suffix++)
            {
                var candidate = $"{name}_{suffix}";
                if (AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{candidate}.prefab") == null)
                    return candidate;
            }

            return name;
        }

        /// <summary>The convention's name for a prefab, measured rather than transcribed.</summary>
        private static string BuildName(GameObject prefab, string kind, out string detail)
        {
            var bounds = LocalBounds(prefab);
            var colour = DescribeColour(prefab, out var colourSource);

            detail = $"box {bounds.size.x:F3}x{bounds.size.z:F3}x{bounds.size.y:F3} m, colour via {colourSource}";

            return $"{kind}_{Cm(bounds.size.x)}x{Cm(bounds.size.z)}x{Cm(bounds.size.y)}_{colour}";
        }

        private static string Cm(float metres) => Mathf.RoundToInt(metres * 100f).ToString("D3");

        /// <summary>Bounds of every vertex in the ROOT's own frame, so an import scale cannot skew them.</summary>
        private static Bounds LocalBounds(GameObject prefab)
        {
            var toRoot = prefab.transform.worldToLocalMatrix;
            var any = false;
            var bounds = new Bounds();

            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                var matrix = toRoot * filter.transform.localToWorldMatrix;
                var vertices = mesh.vertices;

                for (var i = 0; i < vertices.Length; i++)
                {
                    var v = matrix.MultiplyPoint3x4(vertices[i]);
                    if (!any) { bounds = new Bounds(v, Vector3.zero); any = true; }
                    else bounds.Encapsulate(v);
                }
            }

            return bounds;
        }

        /// <summary>
        ///     The prop's colour, read from the TEXTURE at the mesh's own UVs where it can be, and from the
        ///     material's tint where it cannot.
        /// </summary>
        /// <remarks>
        ///     THE TEXTURE IS THE ANSWER FOR A PROP LIKE THIS. These models are one shared material across an
        ///     atlas, so the material's own tint is white for every sofa in the pack and naming from it would
        ///     produce fifty-eight identical colours. The UVs are what say which patch of the atlas a given prop
        ///     actually wears — but a texture that is not marked Read/Write Enabled cannot be sampled at all, so
        ///     the fallback is reported per prop rather than hidden.
        /// </remarks>
        private static string DescribeColour(GameObject prefab, out string source)
        {
            var sum = Vector3.zero;
            var count = 0;
            var sampledTexture = false;

            var budget = ColourSamples;

            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null || budget <= 0) continue;

                var renderer = filter.GetComponent<MeshRenderer>();
                var material = renderer != null ? renderer.sharedMaterial : null;

                var taken = SampleMesh(mesh, material, ref sum, ref count, ref sampledTexture, ref budget);
                if (taken == 0 && material != null) Tint(material, ref sum, ref count);
            }

            source = sampledTexture ? "atlas UVs" : "material tint";

            if (count == 0) return "Default";

            var average = sum / count;
            Color.RGBToHSV(new Color(average.x, average.y, average.z), out var hue, out var saturation,
                out var value);

            if (saturation < 0.18f)
            {
                if (value < 0.25f) return "Black";
                return value < 0.55f ? "Grey" : "White";
            }

            return HueName(hue * 360f);
        }

        private static int SampleMesh(Mesh mesh, Material material, ref Vector3 sum, ref int count,
            ref bool sampledTexture, ref int budget)
        {
            var uv = mesh.uv;
            if (uv.Length == 0) return 0;

            var texture = material != null ? material.mainTexture as Texture2D : null;
            if (!EnsureReadable(texture, out var readable)) return 0;

            var step = Mathf.Max(1, uv.Length / Mathf.Max(1, budget));
            var taken = 0;

            for (var i = 0; i < uv.Length && budget > 0; i += step)
            {
                var c = readable.GetPixelBilinear(uv[i].x, uv[i].y);
                sum += new Vector3(c.r, c.g, c.b);
                count++;
                budget--;
                taken++;
            }

            if (taken > 0) sampledTexture = true;
            return taken;
        }

        /// <summary>
        ///     Makes a texture readable for the duration of the run, and returns the RELOADED texture.
        /// </summary>
        /// <remarks>
        ///     THE FIRST ATTEMPT NAMED ALL FIFTY-FOUR PROPS "White", and this is why. These models share one atlas
        ///     whose pixels are not marked Read/Write Enabled, so <c>GetPixelBilinear</c> is unavailable and the
        ///     fallback — the material's own tint — is white for every sofa in the pack. A silent fallback that
        ///     produces a plausible-looking answer is worse than a failure: the names went on disk looking right.
        ///     The importer is flipped, the atlas is sampled, and it is put back at the end of the run.
        /// </remarks>
        private static bool EnsureReadable(Texture2D texture, out Texture2D readable)
        {
            readable = texture;
            if (texture == null) return false;
            if (texture.isReadable) return true;

            var path = AssetDatabase.GetAssetPath(texture);
            if (string.IsNullOrEmpty(path) || !(AssetImporter.GetAtPath(path) is TextureImporter importer))
                return false;

            if (!importer.isReadable)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
                MadeReadable.Add(path);
            }

            readable = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            return readable != null && readable.isReadable;
        }

        /// <summary>Textures this run turned readable, so they can be put back exactly as they were.</summary>
        private static readonly List<string> MadeReadable = new();

        private static void RestoreReadability()
        {
            for (var i = 0; i < MadeReadable.Count; i++)
            {
                if (!(AssetImporter.GetAtPath(MadeReadable[i]) is TextureImporter importer)) continue;
                importer.isReadable = false;
                importer.SaveAndReimport();
            }

            MadeReadable.Clear();
        }

        private static void Tint(Material material, ref Vector3 sum, ref int count)
        {
            var colour = material.HasProperty("_BaseColor")
                ? material.GetColor("_BaseColor")
                : material.color;

            if (colour.a <= 0.05f) return;

            sum += new Vector3(colour.r, colour.g, colour.b);
            count++;
        }

        private static string HueName(float degrees)
        {
            if (degrees < 15f || degrees >= 345f) return "Red";
            if (degrees < 45f) return "Orange";
            if (degrees < 70f) return "Yellow";
            if (degrees < 165f) return "Green";
            if (degrees < 200f) return "Cyan";
            if (degrees < 260f) return "Blue";
            if (degrees < 300f) return "Purple";
            return "Pink";
        }
    }
}
#endif
