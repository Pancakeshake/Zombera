// BuildHoodieRtItem.cs
// Bring the Blender-exported hoodie (MaleHoodie_RT.fbx) into the inbox, prove the import is sane, then
// build the ITEM through the clothing pipeline.
//
// WHY QueueClothing AND NOT QueueFittedGarment: same reason as RebuildShirtShellItem.cs - the fitting
// stage set is the adjust pipeline and it refuses an already-rigged mesh. This file arrives rigged to the
// race rest pose, so every job the fitting stages exist to do is already done.
//
// The garment importer settings here are the ones UmaIngestStage applies (animationType Generic, no
// animation import, readable mesh, NO file scale, globalScale 1). They are set BEFORE the checks so the
// checks measure what the pipeline will actually see, not Unity's defaults. `useFileScale = false` is the
// load-bearing one: Blender writes UnitScaleFactor 100, and letting Unity apply it divides the vertices by
// 100 while leaving the bind poses at metre scale.
//
// Run (queues an EditorJobQueue job; returns immediately):
//   unity command run_script --file AgentScripts/BuildHoodieRtItem.cs --entry BuildHoodieRtItem.Run --project-path A:\Zombera

using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BuildHoodieRtItem
{
    private const string NewFbx = @"A:\Zombera\hoodie-roundtrip\MaleHoodie_RT.fbx";
    private const string InboxFolder = "Assets/00_Inbox/Models/MaleHoodie_RT";
    private const string InboxFbx = InboxFolder + "/MaleHoodie_RT.fbx";
    private const string StockHoodiePrefab = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Skinned.prefab";

    private const string WardrobeSlot = "Chest";
    private const string ItemName = "MaleHoodie_RT";
    private const string SourceRace = "HumanMale";

    private static readonly string[] RequiredBones =
    {
        "Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
        "LeftShoulder", "LeftArm", "RightShoulder", "RightArm", "LeftUpLeg", "RightUpLeg"
    };

    public static string Run()
    {
        if (!File.Exists(NewFbx))
        {
            return "refused: export not found: " + NewFbx;
        }

        var projectRoot = Path.GetDirectoryName(Application.dataPath);
        if (string.IsNullOrEmpty(projectRoot))
        {
            return "refused: could not resolve the project root from Application.dataPath";
        }

        var absolute = Path.Combine(projectRoot, InboxFbx.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(absolute));
        File.Copy(NewFbx, absolute, overwrite: true);
        AssetDatabase.ImportAsset(InboxFbx, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);

        var importer = AssetImporter.GetAtPath(InboxFbx) as ModelImporter;
        if (importer == null)
        {
            return "refused: no ModelImporter at " + InboxFbx;
        }

        ApplyGarmentImportSettings(importer);
        AssetDatabase.ImportAsset(InboxFbx, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);

        var report = new StringBuilder();
        report.AppendLine("copied " + new FileInfo(absolute).Length + " bytes -> " + InboxFbx);
        report.AppendLine("importer: animationType=" + importer.animationType
                          + " importAnimation=" + importer.importAnimation
                          + " isReadable=" + importer.isReadable
                          + " useFileScale=" + importer.useFileScale
                          + " globalScale=" + importer.globalScale.ToString("R"));

        var model = AssetDatabase.LoadAssetAtPath<GameObject>(InboxFbx);
        if (model == null)
        {
            return report.Append("refused: import produced no GameObject").ToString();
        }

        var transforms = model.GetComponentsInChildren<Transform>(true);
        var skins = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        report.AppendLine("imported: transforms=" + transforms.Length + " skinnedMeshes=" + skins.Length);
        if (skins.Length != 1)
        {
            report.AppendLine("PROBLEM: expected exactly one SkinnedMeshRenderer, got " + skins.Length);
        }

        foreach (var skin in skins)
        {
            var mesh = skin.sharedMesh;
            var weighted = 0;
            var maxInfluence = 0;
            if (mesh != null)
            {
                var weights = mesh.boneWeights;
                if (weights != null && weights.Length > 0)
                {
                    foreach (var w in weights)
                    {
                        var count = (w.weight0 > 1e-6f ? 1 : 0) + (w.weight1 > 1e-6f ? 1 : 0)
                                    + (w.weight2 > 1e-6f ? 1 : 0) + (w.weight3 > 1e-6f ? 1 : 0);
                        if (count > 0)
                        {
                            weighted++;
                        }

                        maxInfluence = Mathf.Max(maxInfluence, count);
                    }
                }
            }

            report.AppendLine("  skin '" + skin.name + "' mesh=" + (mesh != null ? mesh.name : "null")
                              + " verts=" + (mesh != null ? mesh.vertexCount : -1)
                              + " bones=" + skin.bones.Length
                              + " bindposes=" + (mesh != null ? mesh.bindposes.Length : -1)
                              + " weighted=" + weighted
                              + " maxInfluence=" + maxInfluence
                              + " rootBone=" + (skin.rootBone != null ? skin.rootBone.name : "null")
                              + " bounds=" + (mesh != null ? mesh.bounds.size.ToString("R") : "n/a"));
        }

        var names = LooseNames(transforms);
        var missing = RequiredBones.Where(b => !names.Contains(b)).ToArray();
        report.AppendLine("required bones present=" + (RequiredBones.Length - missing.Length)
                          + "/" + RequiredBones.Length
                          + (missing.Length > 0 ? "  MISSING: " + string.Join(", ", missing) : string.Empty));

        report.AppendLine("preflight: stock hoodie texture = " + DescribeStockTexture());

        if (skins.Length != 1 || missing.Length > 0)
        {
            report.AppendLine("NOT QUEUED: import check failed, the pipeline would refuse this.");
            return report.ToString();
        }

        var queued = UmaContentPipelineRunner.QueueClothing(InboxFbx, WardrobeSlot, ItemName, SourceRace, "Verify");
        report.AppendLine("QueueClothing(" + ItemName + ", " + WardrobeSlot + ", " + SourceRace + ") -> " + queued);
        return report.ToString();
    }

    private static void ApplyGarmentImportSettings(ModelImporter importer)
    {
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importAnimation = false;
        importer.isReadable = true;
        importer.useFileScale = false;
        importer.globalScale = 1f;
        importer.importBlendShapes = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importVisibility = false;
        importer.optimizeGameObjects = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.SaveAndReimport();
    }

    /// <summary>Bone GameObject names are mangled to "BoneName_xxx" by some exporters; compare the stem.</summary>
    private static System.Collections.Generic.HashSet<string> LooseNames(Transform[] transforms)
    {
        var set = new System.Collections.Generic.HashSet<string>();
        foreach (var t in transforms)
        {
            set.Add(t.name);
            var cut = t.name.LastIndexOf('_');
            if (cut > 0)
            {
                set.Add(t.name.Substring(0, cut));
            }
        }

        return set;
    }

    private static string DescribeStockTexture()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StockHoodiePrefab);
        if (prefab == null)
        {
            return "<stock prefab not found>";
        }

        var skin = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (skin == null || skin.sharedMaterial == null)
        {
            return "<no material>";
        }

        var material = skin.sharedMaterial;
        var texturePaths = new StringBuilder();
        var shader = material.shader;
        for (var i = 0; i < shader.GetPropertyCount(); i++)
        {
            if (shader.GetPropertyType(i) != UnityEngine.Rendering.ShaderPropertyType.Texture)
            {
                continue;
            }

            var property = shader.GetPropertyName(i);
            var texture = material.GetTexture(property);
            if (texture != null)
            {
                texturePaths.Append(property).Append('=').Append(AssetDatabase.GetAssetPath(texture)).Append(' ');
            }
        }

        return material.name + " shader=" + shader.name + " -> "
               + (texturePaths.Length > 0 ? texturePaths.ToString() : "<no textures bound>");
    }
}
