// BuildHoodieControlItem.cs
// CONTROL EXPERIMENT: run the project's OWN hoodie mesh through the item pipeline as a new item.
//
// WHY. Every garment this pipeline has produced has been blamed on the pipeline at some point. This settles it
// the scientific way: feed it a mesh that is KNOWN GOOD and see whether it survives. The input is
// hoodie-roundtrip/MaleHoodie_Unity.fbx, which Unity's own ModelExporter wrote straight out of
// Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Skinned.prefab. It never goes near Blender.
//
//   * control renders like UMA's own hoodie  -> the pipeline is sound, and any defect in MaleHoodie_RT belongs
//                                               to the Blender round trip or its export settings
//   * control is ALSO broken                  -> the pipeline is at fault and the Blender work was chasing the
//                                               wrong thing
//
// Same code path as a real item: QueueClothing -> Ingest -> ValidateRig -> BuildSlot -> AlignBindPoses ->
// BuildOverlay -> BuildRecipe -> BuildItem -> Register -> IconCapture -> Verify.
//
// Run (queues an EditorJobQueue job; returns immediately):
//   unity command run_script --file AgentScripts/BuildHoodieControlItem.cs --entry BuildHoodieControlItem.Run --project-path A:\Zombera

using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BuildHoodieControlItem
{
    /// <summary>
    ///     Rebuilt from UMA's own stock MaleHoodie SLOT by AgentScripts/ExportSlotAsFbx.cs. Exporting the stock
    ///     PREFAB directly cannot work - Unity writes it as static geometry (bindposes=0, boneWeights=0) because
    ///     that mesh carries 53 bindposes for a 31-bone renderer, so it was rebuilt with matched counts.
    /// </summary>
    private const string SourceFbx = @"A:\Zombera\hoodie-roundtrip\MaleHoodie_Control.fbx";

    private const string InboxFolder = "Assets/00_Inbox/Models/MaleHoodie_Control";
    private const string InboxFbx = InboxFolder + "/MaleHoodie_Control.fbx";

    private const string WardrobeSlot = "Chest";
    private const string ItemName = "MaleHoodie_Control";
    private const string SourceRace = "HumanMale";

    private static readonly string[] RequiredBones =
    {
        "Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
        "LeftShoulder", "LeftArm", "RightShoulder", "RightArm", "LeftUpLeg", "RightUpLeg"
    };

    public static string Run()
    {
        if (!File.Exists(SourceFbx))
        {
            return "refused: control source not found: " + SourceFbx;
        }

        var projectRoot = Path.GetDirectoryName(Application.dataPath);
        if (string.IsNullOrEmpty(projectRoot))
        {
            return "refused: could not resolve the project root";
        }

        var absolute = Path.Combine(projectRoot, InboxFbx.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(absolute));
        File.Copy(SourceFbx, absolute, overwrite: true);
        AssetDatabase.ImportAsset(InboxFbx, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);

        var importer = AssetImporter.GetAtPath(InboxFbx) as ModelImporter;
        if (importer == null)
        {
            return "refused: no ModelImporter at " + InboxFbx;
        }

        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importAnimation = false;
        importer.isReadable = true;
        // NOT false here, unlike every real garment. Unity's ModelExporter writes this FBX in CENTIMETRES
        // (UnitScaleFactor 100), so with useFileScale = false the control arrives at 134 x 46 x 78 metres.
        // Blender's exporter is configured to match the garment pipeline instead, which is why MaleHoodie_RT
        // is correct at useFileScale = false and this fixture is not.
        importer.useFileScale = true;
        importer.globalScale = 1f;
        importer.importBlendShapes = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.optimizeGameObjects = false;
        importer.SaveAndReimport();

        var report = new StringBuilder();
        report.AppendLine("copied " + new FileInfo(absolute).Length + " bytes -> " + InboxFbx);

        var model = AssetDatabase.LoadAssetAtPath<GameObject>(InboxFbx);
        if (model == null)
        {
            return report.Append("refused: import produced no GameObject").ToString();
        }

        var skins = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var transforms = model.GetComponentsInChildren<Transform>(true);
        var filters = model.GetComponentsInChildren<MeshFilter>(true);
        report.AppendLine("imported: transforms=" + transforms.Length + " skinnedMeshes=" + skins.Length
                          + " meshFilters=" + filters.Length);

        foreach (var filter in filters)
        {
            var mesh = filter.sharedMesh;
            report.AppendLine("  static mesh '" + filter.name + "' verts=" + (mesh != null ? mesh.vertexCount : -1)
                              + " bindposes=" + (mesh != null ? mesh.bindposes.Length : -1)
                              + " boneWeights=" + (mesh != null && mesh.boneWeights != null
                                  ? mesh.boneWeights.Length
                                  : -1));
        }

        foreach (var skin in skins)
        {
            var mesh = skin.sharedMesh;
            var weighted = 0;
            if (mesh != null)
            {
                foreach (var weight in mesh.boneWeights)
                {
                    if (weight.weight0 > 0f || weight.weight1 > 0f || weight.weight2 > 0f || weight.weight3 > 0f)
                    {
                        weighted++;
                    }
                }
            }

            report.AppendLine("  skin '" + skin.name + "' verts=" + (mesh != null ? mesh.vertexCount : -1)
                              + " bones=" + skin.bones.Length
                              + " bindposes=" + (mesh != null ? mesh.bindposes.Length : -1)
                              + " weighted=" + weighted
                              + " bounds=" + (mesh != null ? mesh.bounds.size.ToString("F4") : "n/a"));
        }

        var names = transforms.Where(t => t != null).Select(t => t.name).ToArray();
        var missing = RequiredBones.Where(b => !names.Contains(b)).ToArray();
        report.AppendLine("required bones present=" + (RequiredBones.Length - missing.Length)
                          + "/" + RequiredBones.Length
                          + (missing.Length > 0 ? "  MISSING: " + string.Join(", ", missing) : string.Empty));

        // ValidateRig searches renderer.bones, not the hierarchy, so report that too - it is the stricter test
        // and the reason the earlier Unity-exported FBX was refused.
        if (skins.Length > 0)
        {
            var skinBoneNames = skins[0].bones.Where(b => b != null).Select(b => b.name).ToArray();
            var missingFromSkin = RequiredBones.Where(b => !skinBoneNames.Contains(b)).ToArray();
            report.AppendLine("required bones in SKIN=" + (RequiredBones.Length - missingFromSkin.Length)
                              + "/" + RequiredBones.Length
                              + (missingFromSkin.Length > 0
                                  ? "  MISSING FROM SKIN: " + string.Join(", ", missingFromSkin)
                                  : string.Empty));
        }

        if (skins.Length != 1 || missing.Length > 0)
        {
            report.AppendLine("NOT QUEUED: the import check failed, ValidateRig would refuse this.");
            return report.ToString();
        }

        var queued = UmaContentPipelineRunner.QueueClothing(InboxFbx, WardrobeSlot, ItemName, SourceRace, "Verify");
        report.AppendLine("QueueClothing(" + ItemName + ", " + WardrobeSlot + ", " + SourceRace + ") -> " + queued);
        return report.ToString();
    }
}
