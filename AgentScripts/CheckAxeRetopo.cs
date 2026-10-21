using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reports what Unity made of the retopo'd weapon: mesh density, UVs, the material the importer
///     generated, and - the part that actually fails - whether the textures in the `.fbm` folder were
///     found and bound.
/// </summary>
/// <remarks>
///     A model whose textures were not found imports as an untextured grey mesh with no error in the
///     console, so "it imported" is not evidence. This prints the resolved texture name per slot, which
///     is the only way to tell a bound map from a missing one, and the world bounds so the orientation
///     can be compared against the FBX-side measurement.
/// </remarks>
public static class CheckAxeRetopo
{
    private const string RetopoPath = "Assets/00_Inbox/Models/Fire_Axe_Retopo.fbx";
    private const string SourcePath = "Assets/01_Game/05_Combat/Weapons/Melee/Fire_Axe/Model/Fire_Axe.fbx";
    private const string ShippedMaterial = "Assets/01_Game/05_Combat/Weapons/Melee/Fire_Axe/Material/Fire_Axe_material.mat";

    /// <summary>
    ///     The texture properties to report, named as URP's Lit shader actually names them.
    /// </summary>
    /// <remarks>
    ///     `_NormalMap` is NOT one of them - a first version of this check listed it, `HasProperty` returned
    ///     false for both materials, and the normal map looked absent on an asset whose dependency list
    ///     clearly contained it. URP Lit calls the slot `_BumpMap`. Printing a slot that does not exist is
    ///     worse than not printing it, because the silence reads as "no normal map".
    /// </remarks>
    private static readonly string[] TextureProps =
        { "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap", "_EmissionMap", "_OcclusionMap" };

    public static string Run()
    {
        var sb = new StringBuilder(3072);

        AssetDatabase.Refresh();
        AssetDatabase.ImportAsset(RetopoPath, ImportAssetOptions.ForceSynchronousImport);

        Report(RetopoPath, sb, "RETOPO Fire_Axe_Retopo (558 quads)");
        Report(SourcePath, sb, "SOURCE Fire_Axe (3080 tris)");

        sb.AppendLine();
        sb.AppendLine("=== shipped material for comparison ===");
        var mat = AssetDatabase.LoadAssetAtPath<Material>(ShippedMaterial);
        if (mat == null)
        {
            sb.AppendLine($"  {ShippedMaterial} NOT FOUND");
        }
        else
        {
            sb.AppendLine($"  {mat.name} shader={mat.shader.name}");
            foreach (var prop in TextureProps)
            {
                if (!mat.HasProperty(prop))
                    continue;
                var tex = mat.GetTexture(prop);
                sb.AppendLine($"      {prop,-20} = {(tex == null ? "<none>" : tex.name)}");
            }
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Report(string path, StringBuilder sb, string label)
    {
        sb.AppendLine();
        sb.AppendLine($"=== {label} ===");
        sb.AppendLine($"  {path}");

        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (root == null)
        {
            sb.AppendLine("  [FAIL] not imported");
            return;
        }

        var assets = AssetDatabase.LoadAllAssetsAtPath(path);
        var mesh = assets.OfType<Mesh>().FirstOrDefault();
        if (mesh != null)
        {
            sb.AppendLine($"  mesh '{mesh.name}' verts={mesh.vertexCount} tris={mesh.triangles.Length / 3} " +
                          $"submeshes={mesh.subMeshCount}");
            sb.AppendLine($"      uv={mesh.uv.Length} uv2={mesh.uv2.Length} normals={mesh.normals.Length} " +
                          $"tangents={mesh.tangents.Length}");
            sb.AppendLine($"      bounds center={mesh.bounds.center} size={mesh.bounds.size}");
            // A retopo with no UVs cannot be textured at all, and Unity reports nothing about it - the
            // material simply samples a single texel. `uv.Length == 0` is the tell.
            sb.AppendLine(mesh.uv.Length == 0
                ? "      [FAIL] NO UVs - the material will sample one texel"
                : "      [OK] has UVs");
        }

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        foreach (var r in renderers)
        {
            var b = r.bounds;
            sb.AppendLine($"  renderer {r.name}: world y {b.min.y:F4}..{b.max.y:F4} size={b.size}");
            foreach (var m in r.sharedMaterials)
            {
                if (m == null)
                {
                    sb.AppendLine("      material <none>");
                    continue;
                }

                sb.AppendLine($"      material '{m.name}' shader={m.shader.name}");
                foreach (var prop in TextureProps)
                {
                    if (!m.HasProperty(prop))
                        continue;
                    var tex = m.GetTexture(prop);
                    sb.AppendLine($"          {prop,-20} = {(tex == null ? "<none>" : tex.name)}");
                }
            }
        }

        // Every texture the asset depends on, so a missing .fbm entry is visible rather than inferred.
        foreach (var dep in AssetDatabase.GetDependencies(path, true).Where(d => !d.EndsWith(".cs")))
            sb.AppendLine($"  depends on {dep}");
    }
}
