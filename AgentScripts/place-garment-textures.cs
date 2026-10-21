// Place the exported garment textures where the overlay stage looks for them.
//
// WHY THIS STEP EXISTS. docs/uma-content-pipeline.md section 18 defines how a garment gets its real
// textures: drop a file into <item>/Material/ whose name ends with an accepted suffix (_Albedo / _Normal /
// _Metallic) and UmaOverlayTextures.FindAuthored picks it up. UmaIngestStage carries only the MODEL from the
// inbox into <item>/Model/ and never looks at the textures beside it, so the maps the Blender export wrote
// into the inbox do not reach Material/ on their own. This performs that copy.
//
// The consequence of NOT doing it, measured: every overlay channel fell back to its generated flat default
// (`generated 'Camo_Pants_Albedo_Mask'`), so all four textured garments rendered as WHITE icons.
//
// WHY THIS IS AN EDITOR JOB RATHER THAN AN INLINE SCRIPT. Importing and re-configuring a dozen 2048x2048
// PNGs takes far longer than the pipeline server's 5000 ms main-thread limit - measured, an inline version
// failed with "Main thread operation timed out after 5000ms" on every retry, because each SaveAndReimport()
// on a texture this size is seconds on its own. EditorJobQueue runs the work on EditorApplication.update
// with no request in flight, which is what section 9 of AGENTS.md requires for anything world- or
// asset-sized.

var clothingRoot = "Assets/01_Game/03_Characters/Clothing";
var inboxRoot = "Assets/00_Inbox/Models";

var items = new System.Collections.Generic.Dictionary<string, string>
{
    { "Shirt_White", "Chest" },
    { "Camo_Pants",  "Legs" },
    { "Backpack",    "Shoulders" },
    { "Boots",       "Feet" },
    { "Camo_Hat",    "Helmet" },
};

var normalSuffixes = new[] { "_NormalMap", "_Normal", "_BumpMap", "_Bump" };
var metallicSuffixes = new[] { "MetallicGloss", "_MetallicSmoothness", "_Metallic", "_Gloss" };

return Zombera.Editor.EditorJobQueue.TryBegin(
    "place-garment-textures",
    () =>
    {
        var log = new System.Text.StringBuilder();
        var copied = 0;
        var configured = 0;

        foreach (var pair in items)
        {
            var item = pair.Key;
            var itemFolder = clothingRoot + "/" + pair.Value + "/" + item;
            var materialFolder = itemFolder + "/Material";
            var inboxFolder = inboxRoot + "/" + item;

            if (!UnityEditor.AssetDatabase.IsValidFolder(itemFolder))
            {
                log.AppendLine(item + ": NO ITEM FOLDER - " + itemFolder);
                continue;
            }

            if (!UnityEditor.AssetDatabase.IsValidFolder(materialFolder))
                UnityEditor.AssetDatabase.CreateFolder(itemFolder, "Material");

            log.AppendLine(item + " -> " + materialFolder);

            if (!System.IO.Directory.Exists(inboxFolder))
            {
                log.AppendLine("   (no textures in the inbox folder)");
                continue;
            }

            foreach (var source in System.IO.Directory.GetFiles(inboxFolder, "*.png"))
            {
                var name = System.IO.Path.GetFileName(source);
                var stem = System.IO.Path.GetFileNameWithoutExtension(name);
                var dest = materialFolder + "/" + name;

                // Straight overwrite, deliberately: the inbox is the delivery point for these maps, so a
                // re-run after a re-export must REPLACE the previous copy. A unique-name fallback would
                // leave 'Camo_Pants_Albedo 1.png' beside the original and FindAuthored would return
                // whichever of the two FindAssets happened to yield first.
                System.IO.File.Copy(source, dest, true);
                UnityEditor.AssetDatabase.ImportAsset(dest,
                    UnityEditor.ImportAssetOptions.ForceSynchronousImport);

                // IMPORT SETTINGS ARE PART OF THE TEXTURE. A normal or metallic map carries DATA, not
                // colour, so it must not be sRGB-decoded, and a normal has to be imported AS a normal map
                // or Unity will not treat it as one. The overlay stage does this for the textures it
                // GENERATES (UmaOverlayTextures.ConfigureImporter) but trusts an authored file as-is.
                var importer = UnityEditor.AssetImporter.GetAtPath(dest) as UnityEditor.TextureImporter;
                if (importer != null)
                {
                    var isNormal = System.Array.Exists(normalSuffixes,
                        s => stem.EndsWith(s, System.StringComparison.OrdinalIgnoreCase));
                    var isMetallic = System.Array.Exists(metallicSuffixes,
                        s => stem.EndsWith(s, System.StringComparison.OrdinalIgnoreCase));

                    importer.textureType = isNormal
                        ? UnityEditor.TextureImporterType.NormalMap
                        : UnityEditor.TextureImporterType.Default;
                    importer.sRGBTexture = !(isNormal || isMetallic);
                    importer.wrapMode = UnityEngine.TextureWrapMode.Repeat;
                    importer.mipmapEnabled = true;
                    importer.SaveAndReimport();
                    configured++;

                    log.AppendLine("   " + name + "  normal=" + isNormal + "  metallic=" + isMetallic +
                                   "  sRGB=" + importer.sRGBTexture);
                }

                copied++;
            }
        }

        log.AppendLine("copied=" + copied + " importerConfigured=" + configured);
        return Zombera.Editor.EditorJobResult.Success(log.ToString());
    },
    out var error)
    ? "queued"
    : "refused: " + error;
