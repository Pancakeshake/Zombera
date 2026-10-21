// ApplyPantsTextures.cs
// Put Pants_Shell's real camo maps beside its model FBX, then rebuild the item so the overlay uses them.
//
// WHY "BESIDE THE FBX". `UmaOverlayTextures.ImportSourceTextures` scans the folder that holds
// `context.MeshSourcePath` for *.png, and classifies them by suffix:
//     <name>_normal    -> normal map
//     <name>_metallic  -> metallic/gloss
//     <name>_roughness -> skipped (UMA's metallic-gloss channel wants smoothness, not roughness)
//     anything else    -> albedo (first in sorted order wins)
// It then copies them into <ItemFolder>/Material/ as Base_Map.png / Normal.png / Metallic.png with the
// right importer settings, and `Resolve` prefers those over the generated flats. Nothing ever put the
// textures there, which is why every garment so far rendered as blank fabric.
//
// The source directory is read from AgentScripts/pants-textures.path rather than a tool parameter,
// because a CLI parameter containing a Windows path has to survive both PowerShell and Blender quoting,
// and a file cannot be mangled on the way.
//
// Run:
//   unity command run_script --file AgentScripts/ApplyPantsTextures.cs --entry ApplyPantsTextures.Run --project-path A:\Zombera

using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ApplyPantsTextures
{
    private const string PathFile = @"A:\Zombera\AgentScripts\pants-textures.path";
    private const string WardrobeSlot = "Legs";
    private const string ItemName = "Pants_Shell";
    private const string SourceRace = "HumanMale";

    /// <summary>
    ///     Ingest reads from the INBOX and copies into <ItemFolder>/Model. Handing it the Model path made it
    ///     copy the file onto itself and fail with an IOException, so this must stay the inbox copy.
    /// </summary>
    private const string InboxFbx = "Assets/00_Inbox/Models/Pants_Shell/Pants_Shell.fbx";

    /// <summary>
    ///     The export this script must ship. Copying ONLY the textures left this stale by 12 minutes and the
    ///     pipeline rebuilt the slot from the previous FBX while the log looked perfectly healthy - the
    ///     measured symptom was new export 887,484 bytes on disk, inbox still 887,052, slot rebuilt at the
    ///     later timestamp. The FBX copy belongs here, next to the textures, or the two get out of step.
    /// </summary>
    private const string NewFbx = @"A:\Zombera\master-shirt-export\Pants_Shell.fbx";

    public static string Run()
    {
        if (!File.Exists(PathFile))
            return "refused: missing " + PathFile;

        var source = File.ReadAllText(PathFile).Trim();
        if (!Directory.Exists(source))
            return "refused: texture folder not found: " + source;

        var projectRoot = Path.GetDirectoryName(Application.dataPath);
        if (string.IsNullOrEmpty(projectRoot))
            return "refused: no project root";

        var itemFolder = UmaContentPipelineRegistry.ClothingItemFolder(WardrobeSlot, ItemName);
        var modelFolder = itemFolder + "/Model";
        var inboxFolder = Path.GetDirectoryName(InboxFbx.Replace('/', Path.DirectorySeparatorChar));
        var absoluteModel = Path.Combine(projectRoot, modelFolder.Replace('/', Path.DirectorySeparatorChar));
        var absoluteInbox = Path.Combine(projectRoot, inboxFolder ?? string.Empty);
        Directory.CreateDirectory(absoluteModel);
        Directory.CreateDirectory(absoluteInbox);

        // THE MESH FIRST. Ingest reads the inbox copy, so it has to be the file just exported.
        if (!File.Exists(NewFbx))
            return "refused: export not found: " + NewFbx;
        var absoluteInboxFbx = Path.Combine(projectRoot, InboxFbx.Replace('/', Path.DirectorySeparatorChar));
        var inboxFbxDirectory = Path.GetDirectoryName(absoluteInboxFbx);
        if (!string.IsNullOrEmpty(inboxFbxDirectory))
            Directory.CreateDirectory(inboxFbxDirectory);
        File.Copy(NewFbx, absoluteInboxFbx, true);
        var fbxBytes = new FileInfo(absoluteInboxFbx).Length;

        var files = Directory.GetFiles(source, "*.png", SearchOption.TopDirectoryOnly);
        System.Array.Sort(files, System.StringComparer.OrdinalIgnoreCase);
        if (files.Length == 0)
            return "refused: no *.png in " + source;

        // BOTH folders, deliberately. `ImportSourceTextures` resolves the folder from `MeshSourcePath`,
        // which is the INBOX file this run is about to ingest - the first attempt put the maps only in
        // Model/ and the overlay still reported generated flats. Writing both costs nothing and removes
        // the guess about which path the stage reads.
        var destinations = new[] { absoluteModel, absoluteInbox };
        var copied = 0;
        for (var i = 0; i < files.Length; i++)
        {
            for (var d = 0; d < destinations.Length; d++)
            {
                File.Copy(files[i], Path.Combine(destinations[d], Path.GetFileName(files[i])), true);
                copied++;
            }
        }

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var queued = UmaContentPipelineRunner.QueueClothing(
            InboxFbx, WardrobeSlot, ItemName, SourceRace, "Verify");

        return "copied " + fbxBytes + " bytes -> " + InboxFbx
               + "\n copied " + copied + " texture file(s) into " + modelFolder + " and " + inboxFolder
               + "\n" + string.Join("\n", System.Array.ConvertAll(files, Path.GetFileName))
               + "\nQueueClothing -> " + queued;
    }
}
