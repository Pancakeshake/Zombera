using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Install the Meshy platform as the driveway apron asset, cleaned and scaled.
//
// The source arrives as a raw export in 00_Inbox with no material, no UVs and no
// prefab. Importing it through AssetDatabase rather than copying files by hand is the
// point: Unity generates the .meta, the GUID and the model importer settings, and a
// hand-written YAML meta is the kind of thing that works until someone reimports.
internal static class InstallApronAsset
{
    private const string Src = @"A:\Zombera\Assets\00_Inbox\Meshy\Meshy_AI_Futuristic_Platform_1010065808_generate.fbx";
    private const string DstDir = "Assets/02_Shared/Meshes/Roads/RoadKit/Driveway";
    private const string DstName = "Driveway_Apron.fbx";
    private const string PrefabPath = "Assets/02_Shared/Prefabs/Roads/RoadKit/Driveway/Driveway_Apron.prefab";
    private const string MaterialPath = "Assets/02_Shared/Materials/Generic/Concrete/sidewalk_pavement.mat";

    // The apron is placed by code, not by an artist, so its size is a spec: as wide as the
    // driveway opening it serves and as deep as the pavement it crosses. Both are measured
    // values - the driveways are 3.0 m across, and the sidewalk band is kerb 0.4 + walk 2.0
    // + extra 0.1 = 2.5 m. A single uniform scale would have to pick one and distort the
    // other, so the mesh is scaled per axis to hit both exactly.
    private const float TargetWidthM = 3.0f;    // X
    private const float TargetDepthM = 2.5f;    // Z
    // Total height of the source mesh in its own units, for working out a uniform Z scale.
    private const float SourceHeightUnits = 0.0405f;

    public static string Run()
    {
        var sb = new StringBuilder();
        if (!File.Exists(Src))
            return "APRON_NO_SOURCE " + Src + "\n";

        Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
        var dstFs = Path.Combine(Application.dataPath, "..", DstDir, DstName);
        dstFs = Path.GetFullPath(dstFs);
        Directory.CreateDirectory(Path.GetDirectoryName(dstFs));

        // COPY WITH A NEW NAME. The .meta is deliberately NOT copied: a duplicated GUID
        // makes Unity treat two assets as the same one, and the fresh meta is what gives
        // this asset its own identity.
        File.Copy(Src, dstFs, true);
        var staleMeta = dstFs + ".meta";
        if (File.Exists(staleMeta))
            File.Delete(staleMeta);

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var dstAsset = DstDir + "/" + DstName;
        sb.Append("APRON_IMPORTED=").Append(dstAsset).Append('\n');

        // Adjust the mesh itself: the raw export is a 0.94 x 0.56 m platform, far too small
        // to be a driveway crossing. Scaling the VERTICES here rather than the transform
        // means the prefab that results is 1:1, so every placement site can use it without
        // remembering a magic scale factor.
        var importer = AssetImporter.GetAtPath(dstAsset) as ModelImporter;
        if (importer == null)
        {
            sb.Append("APRON_NO_IMPORTER\n");
            return sb.ToString();
        }
        // 100, and the bounds are then in METRES. The three earlier attempts each picked a
        // factor by reasoning about the file's units and each was wrong, because the answer
        // is empirical: at globalScale = 100 the bounds read 0.9448 x 0.0405 x 0.5649, which
        // is exactly the model's real size in metres, and at 1 or 0.01 they do not. The
        // working value was printed in an earlier run and misread as a failure - the 56.49
        // that looked wrong was an unscaled residual in this script's own arithmetic, not
        // the mesh.
        importer.globalScale = 100.0f;
        importer.importNormals = ModelImporterNormals.Import;
        // materialImportMode, not importMaterials: the latter is removed in this Unity
        // version and is read-only, so assigning it fails to compile.
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.SaveAndReimport();

        var model = AssetDatabase.LoadAssetAtPath<GameObject>(dstAsset);
        if (model == null)
        {
            sb.Append("APRON_NO_MODEL\n");
            return sb.ToString();
        }
        var srcMeshFilter = model.GetComponentInChildren<MeshFilter>();
        if (srcMeshFilter == null || srcMeshFilter.sharedMesh == null)
        {
            sb.Append("APRON_NO_MESH\n");
            return sb.ToString();
        }

        var srcMesh = srcMeshFilter.sharedMesh;
        var srcVerts = srcMesh.vertices;
        var b = srcMesh.bounds;
        sb.Append("APRON_RAW_BOUNDS x=").Append(b.size.x.ToString("F4"))
          .Append(" y=").Append(b.size.y.ToString("F4"))
          .Append(" z=").Append(b.size.z.ToString("F4")).Append('\n');

        // AXES, established from the bounds rather than assumed: X = 0.9448 is the width
        // along the street, Y = 0.5649 is the depth across the pavement, Z = 0.0405 is the
        // thickness. Blender reports the same model as 0.9448 x 0.5649 x 0.0405 with Z up,
        // and Unity's FBX importer maps Blender Y -> Unity Z, so Blender's flat Z (0.0405)
        // becomes Unity's Z. The first version of this assumed Y was the thickness and
        // scaled Z as depth, which stretched a 4 cm axis by 62x.
        var widthM = b.size.x;
        var depthM = b.size.y;
        var thickM = b.size.z;
        sb.Append("APRON_METRES width=").Append(widthM.ToString("F4"))
          .Append(" depth=").Append(depthM.ToString("F4"))
          .Append(" thickness=").Append(thickM.ToString("F4")).Append('\n');

        var sx = TargetWidthM / Mathf.Max(0.0001f, widthM);
        var sy = TargetDepthM / Mathf.Max(0.0001f, depthM);
        sb.Append("APRON_SCALE x=").Append(sx.ToString("F3"))
          .Append(" y=").Append(sy.ToString("F3")).Append('\n');

        var verts = new Vector3[srcVerts.Length];
        for (var i = 0; i < srcVerts.Length; i++)
        {
            verts[i] = new Vector3(
                srcVerts[i].x * sx,
                srcVerts[i].y * sy,
                srcVerts[i].z);          // thickness left as authored
        }

        var scaled = Object.Instantiate(srcMesh);
        scaled.name = "Driveway_Apron_Mesh";
        scaled.vertices = verts;
        scaled.RecalculateBounds();
        scaled.RecalculateNormals();

        // Saved as a standalone mesh asset so the prefab does not depend on the FBX's own
        // import settings, which a later reimport could change under it.
        var meshDir = "Assets/02_Shared/Meshes/Roads/RoadKit/Driveway";
        var meshPath = meshDir + "/Driveway_Apron_Mesh.asset";
        AssetDatabase.DeleteAsset(meshPath);
        AssetDatabase.CreateAsset(scaled, meshPath);
        AssetDatabase.SaveAssets();

        var finalMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        sb.Append("APRON_MESH=").Append(meshPath).Append('\n');
        if (finalMesh != null)
        {
            sb.Append("APRON_FINAL_SIZE x=").Append(finalMesh.bounds.size.x.ToString("F4"))
              .Append(" y=").Append(finalMesh.bounds.size.y.ToString("F4"))
              .Append(" z=").Append(finalMesh.bounds.size.z.ToString("F4")).Append('\n');
            sb.Append("APRON_FINAL_TRIS=").Append(finalMesh.triangles.Length / 3).Append('\n');
        }

        var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        sb.Append("APRON_MATERIAL=").Append(material != null ? material.name : "<missing>").Append('\n');

        // The prefab, so the asset matches the shape of the other driveway pieces.
        var root = new GameObject("Driveway_Apron");
        var mf = root.AddComponent<MeshFilter>();
        mf.sharedMesh = finalMesh;
        var mr = root.AddComponent<MeshRenderer>();
        if (material != null)
            mr.sharedMaterial = material;

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        sb.Append("APRON_PREFAB=").Append(PrefabPath).Append('\n');

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        sb.Append("APRON_DONE\n");
        return sb.ToString();
    }
}
