#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UMA;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Resolves ONE texture per overlay channel, chosen by what the channel actually MEANS.
    ///     <para>
    ///     The overlay stage used to write a single texture into every channel:
    ///     <c>for (i = 0; i &lt; channelCount; i++) textureList[i] = texture;</c>. On UMA's
    ///     <c>UMA_Diffuse_Normal_Metallic</c> that put the albedo into the normal slot too, so a flat brick red
    ///     was being used as a normal map - where a flat normal is about (128,128,255). Nothing failed, so
    ///     nothing said so, and the shading was quietly wrong.
    ///     </para>
    ///     <para>
    ///     <b>A channel is identified by its TYPE and its PROPERTY NAME, and it needs both.</b> Measured on
    ///     this project's material:
    ///     </para>
    ///     <code>
    ///     [0] channelType=Texture    materialPropertyName='_BaseMap'           <- diffuse
    ///     [1] channelType=NormalMap  materialPropertyName='_BumpMap'           <- normal
    ///     [2] channelType=Texture    materialPropertyName='_MetallicGlossMap'  <- metallic/gloss
    ///     </code>
    ///     <para>
    ///     Slots 0 and 2 are BOTH <c>ChannelType.Texture</c>, so the type alone cannot separate the diffuse
    ///     from the metallic and matching on it would hand the metallic slot the albedo - the same bug one
    ///     channel over. Reading <c>.material</c> forces <c>UMAMaterial.SetupSRP()</c>, which rewrites
    ///     <c>_MainTex</c> to <c>_BaseMap</c> for SRP, so BOTH naming families are matched.
    ///     </para>
    /// </summary>
    public static class UmaOverlayTextures
    {
        private enum Kind
        {
            Albedo,
            Normal,
            Metallic,
            Neutral
        }

        /// <summary>
        ///     Authored file-name suffixes, most specific first. Matched case-insensitively.
        ///     <para>
        ///     BOTH naming families are listed because the project already contains both. The prefixed form
        ///     (<c>_Albedo</c>, <c>_BaseMap</c>) is the shader-property convention; the separated form
        ///     (<c>Base_Map</c>, <c>Emission_Map</c>) is what the existing authored clothing uses - measured,
        ///     <c>Clothing/Chest/T-Shirt1/Material/</c> holds exactly <c>Base_Map.png</c>, <c>Normal.png</c>
        ///     and <c>Emission_Map.png</c>. <c>Base_Map</c> does NOT end with <c>_BaseMap</c>, so a matcher
        ///     that only knew the prefixed form would silently ignore the one real texture set in the project.
        ///     </para>
        /// </summary>
        private static readonly string[] AlbedoSuffixes =
            { "Base_Map", "_Albedo", "_BaseColor", "_BaseMap", "_Diffuse", "_MainTex", "Albedo" };

        private static readonly string[] NormalSuffixes =
            { "_NormalMap", "_Normal", "_BumpMap", "_Bump", "Normal" };

        private static readonly string[] MetallicSuffixes =
            { "MetallicGloss", "_MetallicSmoothness", "_Metallic", "_Gloss", "Metallic" };

        /// <summary>
        ///     Generated textures live in their own folder so the authored search - which walks the whole
        ///     Material folder, subfolders included - can never pick one up again. The old code wrote its
        ///     placeholder straight into <c>Material/</c>, so the NEXT run found it and logged
        ///     "using authored texture ..._Placeholder.png". An untextured garment then looked textured and
        ///     the warning that would have said otherwise never appeared again.
        /// </summary>
        private const string GeneratedFolderName = "Generated";

        /// <summary>
        ///     Provenance for the files this overlay writes into <c>Material/</c>: one name per line, relative
        ///     to that folder, sorted so the record is stable. It is not a <c>.png</c>, so neither the authored
        ///     search nor <c>UmaItemPrune</c> can mistake it for art.
        /// </summary>
        private const string ManifestName = ".overlay-generated.txt";

        private static readonly Color32 FlatNormal = new Color32(128, 128, 255, 255);
        private static readonly Color32 FlatMetallic = new Color32(0, 0, 0, 128);
        private static readonly Color32 FlatWhite = new Color32(255, 255, 255, 255);
        private static readonly Color32 PlaceholderAlbedo = new Color32(190, 60, 50, 255);
        /// <summary>
        ///     One texture per channel of <paramref name="material" />. Authored textures are picked up by
        ///     file-name suffix from <c>&lt;item&gt;/Material/</c>; anything missing gets a generated flat
        ///     default for its channel. <paramref name="notes" /> receives one line per channel saying which
        ///     happened, because a channel quietly falling back is how this went unnoticed the first time.
        ///     </summary>
        public static Texture[] Resolve(UmaContentContext context, UMAMaterial material, List<string> notes)
        {
            var channels = material.channels;
            var textures = new Texture[channels.Length];
            var materialFolder = context.ItemFolder + "/Material";

            for (var i = 0; i < channels.Length; i++)
            {
                var kind = KindOf(channels[i]);
                var suffixes = SuffixesFor(kind);
                var authored = suffixes == null ? null : FindAuthored(materialFolder, suffixes);

                // A TINTED diffuse channel multiplies its texture by the avatar's shared colour, so its
                // texture has to be a neutral MASK rather than a finished colour. Generating the usual brick
                // red there would tint red x colour and no colour could ever come out right - including
                // white, which is the one that should look untouched.
                var tinted = channels[i].channelType == UMAMaterial.ChannelType.TintedTexture;

                textures[i] = authored != null ? authored : EnsureFlat(context, kind, tinted);

                notes.Add("  [" + i + "] " + channels[i].materialPropertyName + " (" + channels[i].channelType +
                          (tinted ? ", tinted" : string.Empty) + ") <- " +
                          (authored != null ? "authored '" + authored.name + "'"
                                            : "generated '" + textures[i].name + "'"));
            }

            return textures;
        }

        /// <summary>
        ///     Copies the TEXTURES THAT SHIP WITH THE SOURCE MESH into <c>&lt;item&gt;/Material/</c> under the names
        ///     <see cref="FindAuthored" /> matches, so a mesh that arrives with a real albedo never falls back to a
        ///     generated flat.
        ///     <para>
        ///     MEASURED FAILURE THIS FIXES: the Meshy T-shirt shipped a 2.7 MB albedo, a 2.0 MB normal and a 600 KB
        ///     roughness map beside its FBX, and the pipeline ignored all three - the overlay ended up with three 4x4
        ///     placeholder textures (78 bytes each), so every render of the garment read as blank pale fabric no matter
        ///     what the fitter did. The resolver was behaving as designed; nothing had ever put the authored textures
        ///     where it looks for them.
        ///     </para>
        ///     <para>
        ///     Classification is by file-name suffix, because that is the only reliable signal an export gives:
        ///     <c>_normal</c> is the normal map, <c>_metallic</c> the metallic/gloss channel, and any remaining PNG that
        ///     is not <c>_roughness</c> (which UMA's metallic-gloss channel cannot use - it wants smoothness) is treated
        ///     as the albedo. Ties are resolved in sorted order so the result is deterministic.
        ///     </para>
        /// </summary>
        public static List<string> ImportSourceTextures(UmaContentContext context)
        {
            var notes = new List<string>();

            // WHERE THE TEXTURES ACTUALLY SIT. `MeshSourcePath` is the INBOX file for a clothing build, and
            // it is EMPTY for that flow - measured: with the maps sitting in both the inbox and the item's
            // Model folder, this method still returned immediately and printed no note at all, not even the
            // "none found" one, and the overlay fell back to generated flats. So when the source path is
            // absent, fall back to <ItemFolder>/Model, which is where Ingest puts the mesh and is therefore
            // the folder a garment's maps most plausibly live beside.
            var sourcePath = context.MeshSourcePath;
            string folder;
            if (!string.IsNullOrEmpty(sourcePath))
            {
                folder = Path.GetDirectoryName(UmaFolderUtility.ToAbsolute(sourcePath));
            }
            else
            {
                folder = UmaFolderUtility.ToAbsolute(context.ItemFolder + "/Model");
            }

            if (folder == null || !Directory.Exists(folder))
            {
                // A MISSING FOLDER WAS SILENT TOO (finding #66): returning an empty list printed nothing at
                // all, so the run did not name the place it had searched.
                notes.Add("  source textures: none found - '" + folder +
                          "' does not exist; generated flats will be used");
                return notes;
            }

            var candidates = Directory.GetFiles(folder, "*.png", SearchOption.TopDirectoryOnly);
            Array.Sort(candidates, StringComparer.OrdinalIgnoreCase);

            string albedo = null;
            string normal = null;
            string metallic = null;
            string roughness = null;

            for (var i = 0; i < candidates.Length; i++)
            {
                var name = Path.GetFileNameWithoutExtension(candidates[i]).ToLowerInvariant();

                // CONTAINS, NOT EndsWith. Baked map sets name their files `<Asset>_normal_2048.png`, so a
                // suffix test never matched them: measured on the camo pants, the albedo was found and
                // imported while the normal and metallic fell through to generated flats. A substring test
                // accepts both conventions, and the albedo pick below relies on the same exclusions.
                if (name.Contains("_normal")) { normal ??= candidates[i]; continue; }
                if (name.Contains("_metallic")) { metallic ??= candidates[i]; continue; }
                if (name.Contains("_roughness")) { roughness ??= candidates[i]; continue; }
                if (name.Contains("_emission")) continue;

                albedo ??= candidates[i];
            }

            var materialFolder = context.ItemFolder + "/Material";
            UmaFolderUtility.EnsureFolder(materialFolder);

            // PROVENANCE, READ ONCE BEFORE THE FIRST WRITE. Material/Base_Map.png and Material/Normal.png are
            // both the project's AUTHORED names and this pipeline's own output, so "the file exists" cannot
            // mean "an artist made it" (finding #102). The record kept beside them says which names this
            // overlay wrote. It is read before any write so the migration rule applies to every file this run
            // touches, not only to the first one.
            var generatedFiles = new GeneratedFiles(materialFolder);

            // MIGRATION: with no record at all, the files already sitting at the names this overlay writes
            // are previous pipeline output. Adopt them even when this run has no source map to copy over
            // them, so a channel supplied later is still allowed to replace its own earlier output.
            if (!generatedFiles.ManifestExisted)
            {
                generatedFiles.Adopt("Base_Map.png");
                generatedFiles.Adopt("Normal.png");
            }

            var staged = new List<StagedTexture>(3);

            // ONE IMPORT PASS FOR THE WHOLE TEXTURE SET (finding #181). Each texture below used to be
            // imported the moment it was written, then imported AGAIN by ConfigureImporter's
            // SaveAndReimport once its settings were known - six synchronous imports per item, every one on
            // the main thread inside the job. Written inside one batch, the set costs a single import pass,
            // and its settings cost one more. The files, their settings and their per-file order are
            // unchanged; only the number of passes changes.
            //
            // THE SETTINGS CANNOT LIVE INSIDE THIS SCOPE. An asset created while the AssetDatabase is paused
            // has no importer until StopAssetEditing processes the batch, so AssetImporter.GetAtPath returns
            // null and ConfigureImporter would return without a word - a normal map left imported as sRGB,
            // which is precisely the silent-failure class this file exists to end.
            AssetDatabase.StartAssetEditing();
            try
            {
                Copy(albedo, materialFolder + "/Base_Map.png", Kind.Albedo, "albedo", notes, generatedFiles, context, staged);
                Copy(normal, materialFolder + "/Normal.png", Kind.Normal, "normal", notes, generatedFiles, context, staged);

                // SAY SO WHEN NOTHING WAS FOUND, AND SAY IT BEFORE THE FLAT BELOW. The smoothness write appends a
                // note of its own on both its success and its failure path, so a "notes.Count == 0" test placed
                // after it could never be true and this line never printed (finding #66) - the one symptom the
                // comment at the top of this method exists to end. The condition is "no usable source map at
                // all": a roughness/metallic map that was found and deliberately overridden gets its own note.
                if (albedo == null && normal == null && roughness == null && metallic == null)
                {
                    notes.Add("  source textures: none found in '" + folder +
                              "'; generated flats will be used");
                }

                // SMOOTHNESS IS A FLAT 0.1, BY REQUEST. UMA's metallic-gloss channel is packed as
                // R=metallic, A=smoothness. Two earlier attempts are recorded here because both were wrong in
                // different ways: feeding a Blender `_metallic` map straight in made garments render as glossy
                // plastic (a paint material has metallic ~0, and those values were being read as smoothness),
                // and inverting the `_roughness` map fixed that but left the gloss varying per texel.
                //
                // A constant is what matte cloth wants anyway, and it is cheap: the inversion it replaces
                // decoded and re-encoded 4.2 million pixels per item. An authored roughness map is now
                // OVERRIDDEN, and the note below says so rather than leaving it to be discovered.
                //
                // THE FLAT GOES INTO Generated/, NOT Material/ (finding #44). Written as Material/Metallic.png it
                // sat at the top level of the folder Resolve searches for AUTHORED art, so this same run's
                // Resolve found it, logged "<- authored 'Metallic'" and could shadow a real authored metallic
                // map. The name is the one EnsureFlat looks for on the metallic channel, so Resolve picks this
                // exact file up - the 0.10 smoothness is preserved - and reports it as generated.
                var generatedFolder = materialFolder + "/" + GeneratedFolderName;
                UmaFolderUtility.EnsureFolder(generatedFolder);
                WriteFlatSmoothness(materialFolder, GeneratedFolderName + "/" + context.ItemName + "_Metallic_Flat.png", notes, staged);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            ApplySettingsAfterImport(staged);

            if (!string.IsNullOrEmpty(roughness) || !string.IsNullOrEmpty(metallic))
            {
                notes.Add("  source textures: roughness/metallic map present but NOT used - smoothness is"
                          + " the flat " + SmoothnessLevel.ToString("F2") + " this project exports with");
            }

            return notes;
        }

        /// <summary>
        ///     Smoothness written into the metallic-gloss channel, as a FLAT value on every export.
        ///     <para>
        ///     A constant, not a map, on request: 0.1 reads as matte cloth. It replaces the roughness-derived
        ///     value this used to compute, so an authored `_roughness` map is now deliberately overridden -
        ///     and the build log says so, because silently discarding supplied work is worse than using a
        ///     flat number.
        ///     </para>
        /// </summary>
        public const float SmoothnessLevel = 0.1f;

        /// <summary>
        ///     Write the generated metallic-gloss flat - R=metallic 0, A=smoothness - to
        ///     <c>&lt;item&gt;/Material/Generated/&lt;Item&gt;_Metallic_Flat.png</c>, which is where
        ///     <see cref="EnsureFlat" /> looks for that channel and where <c>UmaItemPrune</c> expects it.
        ///     <para>
        ///     FOUR BY FOUR IS ENOUGH. This is a constant, so the texture only exists because the channel
        ///     needs an asset rather than a float; a 4x4 costs nothing and cannot alias, whereas the 2048
        ///     roughness inversion it replaces was decoding and re-encoding 4.2 million pixels per item.
        ///     </para>
        /// </summary>
        private static void WriteFlatSmoothness(string materialFolder, string relativeName, List<string> notes,
                                                List<StagedTexture> staged)
        {
            Texture2D flat = null;
            var destination = materialFolder + "/" + relativeName;
            try
            {
                flat = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                var pixels = new Color[16];
                for (var i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color(0f, 0f, 0f, SmoothnessLevel);
                flat.SetPixels(pixels);
                flat.Apply();

                File.WriteAllBytes(UmaFolderUtility.ToAbsolute(destination), flat.EncodeToPNG());

                // QUEUED, NOT IMPORTED YET (finding #181). Importing here and then again from
                // ConfigureImporter is the double import this file used to pay per texture; the batch in
                // ImportSourceTextures turns the whole set into one pass and applies the settings after it.
                AssetDatabase.ImportAsset(destination);
                staged.Add(new StagedTexture(destination, Kind.Metallic, false));
                new GeneratedFiles(materialFolder).Record(relativeName);

                notes.Add("  source textures: smoothness = FLAT " + SmoothnessLevel.ToString("F2")
                          + " (metallic 0; any authored roughness map is overridden by design)");
            }
            catch (Exception exception)
            {
                notes.Add("  source textures: flat smoothness FAILED - " + exception.Message);
            }
            finally
            {
                if (flat != null) UnityEngine.Object.DestroyImmediate(flat);
            }
        }

        /// <summary>
        ///     Which files under <c>Material/</c> THIS overlay wrote, read from
        ///     <c>Material/.overlay-generated.txt</c> before a run writes anything.
        ///     <para>
        ///     <see cref="ManifestExisted" /> false means no record has ever been written for the item, so
        ///     the files already in the folder are previous pipeline output (or predate the record) and may
        ///     be replaced. That is the migration path: without it every already-built item would refuse on
        ///     its first rebuild.
        ///     </para>
        /// </summary>
        private sealed class GeneratedFiles
        {
            private readonly HashSet<string> _names;

            public GeneratedFiles(string materialFolder)
            {
                MaterialFolder = materialFolder;
                _names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                ManifestExisted = File.Exists(ManifestPath(materialFolder));
                if (!ManifestExisted)
                    return;

                // An unreadable record is treated as "nothing is ours": ManifestExisted stays true, so a
                // differing file is refused rather than adopted. Never let a read error grant overwrite.
                try
                {
                    var lines = File.ReadAllLines(ManifestPath(materialFolder));
                    for (var i = 0; i < lines.Length; i++)
                    {
                        var name = lines[i].Trim();
                        if (name.Length > 0) _names.Add(name);
                    }
                }
                catch (Exception)
                {
                }
            }

            public string MaterialFolder { get; }

            public bool ManifestExisted { get; }

            /// <summary>Name of <paramref name="path" /> relative to <c>Material/</c>, as stored in the record.</summary>
            public string RelativeName(string path) => path.Substring(MaterialFolder.Length + 1);

            /// <summary>May this overlay replace the file? Its own output, or a legacy unrecorded one.</summary>
            public bool IsOurs(string relativeName) => !ManifestExisted || _names.Contains(relativeName);

            /// <summary>Records a name this overlay owns that is already on disk (the migration case).</summary>
            public void Adopt(string relativeName)
            {
                if (File.Exists(UmaFolderUtility.ToAbsolute(MaterialFolder + "/" + relativeName)))
                    Record(relativeName);
            }

            /// <summary>Adds the name and rewrites the record, sorted. False when it could not be written.</summary>
            public bool Record(string relativeName)
            {
                _names.Add(relativeName);
                var sorted = new List<string>(_names);
                sorted.Sort(StringComparer.OrdinalIgnoreCase);
                try
                {
                    File.WriteAllLines(UmaFolderUtility.ToAbsolute(ManifestPath(MaterialFolder)), sorted);
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        private static string ManifestPath(string materialFolder) => materialFolder + "/" + ManifestName;

        private static void Copy(string source, string destination, Kind kind, string label, List<string> notes,
                                 GeneratedFiles generatedFiles, UmaContentContext context, List<StagedTexture> staged)
        {
            if (string.IsNullOrEmpty(source)) return;

            var relativeName = generatedFiles.RelativeName(destination);
            try
            {
                var destinationPath = UmaFolderUtility.ToAbsolute(destination);

                // PROVENANCE, NOT A GUESS (finding #102). Material/Base_Map.png and Material/Normal.png are
                // both the project's AUTHORED names and this pipeline's own output - which is why
                // UmaItemPrune refuses to delete them. So "the file exists" cannot mean "an artist made it":
                // the record decides. A name this overlay wrote is replaced, because refusing would leave a
                // rebuilt item wearing its previous texture. A name it did not write that differs is treated
                // as authored: kept, and the ITEM FAILS rather than shipping the wrong map. With no record at
                // all (every item built before this existed) the files are previous pipeline output, so they
                // are adopted and this run creates the record.
                if (File.Exists(destinationPath) && !SameBytes(source, destinationPath))
                {
                    if (!generatedFiles.IsOurs(relativeName))
                    {
                        notes.Add("  source textures: " + label + " NOT copied - '" + destination +
                                  "' exists and differs from '" + Path.GetFileName(source) +
                                  "', and this overlay did not write it; treated as authored artwork.");
                        context.Fail("'" + destination + "' exists, is not a file this overlay wrote, and"
                                     + " differs from '" + Path.GetFileName(source) +
                                     "'; refusing to overwrite authored artwork. Delete it to accept the source.");
                        return;
                    }

                    notes.Add("  source textures: " + label + " replaced previously generated '" + relativeName +
                              "' with '" + Path.GetFileName(source) + "'" +
                              (generatedFiles.ManifestExisted
                                  ? string.Empty
                                  : " (no record existed, so the file was adopted as legacy pipeline output)"));
                }

                File.Copy(source, destinationPath, true);

                // QUEUED, NOT IMPORTED YET (finding #181). This is the double import the audit counts:
                // ImportAsset here, then a second full import from ConfigureImporter's SaveAndReimport once
                // the settings are known. The batch in ImportSourceTextures makes the set one pass and the
                // settings a second, instead of two passes per file.
                AssetDatabase.ImportAsset(destination);
                staged.Add(new StagedTexture(destination, kind, true));
                if (!generatedFiles.Record(relativeName))
                {
                    notes.Add("  source textures: " + label + " was written, but the provenance record '" +
                              ManifestPath(generatedFiles.MaterialFolder) + "' could not be updated.");
                }

                notes.Add("  source textures: " + label + " <- " + Path.GetFileName(source));
            }
            catch (Exception exception)
            {
                notes.Add("  source textures: " + label + " FAILED (" + exception.GetType().Name + ": " +
                          exception.Message + ")");
            }
        }

        /// <summary>
        ///     True when both files hold the same bytes, so copying one over the other cannot lose artwork.
        ///     Compared rather than trusted: an item's authored map may have been hand-corrected after a
        ///     previous run copied a source map to the same path.
        /// </summary>
        private static bool SameBytes(string first, string second)
        {
            if (new FileInfo(first).Length != new FileInfo(second).Length)
                return false;

            var firstBytes = File.ReadAllBytes(first);
            var secondBytes = File.ReadAllBytes(second);
            for (var i = 0; i < firstBytes.Length; i++)
                if (firstBytes[i] != secondBytes[i]) return false;
            return true;
        }

        private static Kind KindOf(UMAMaterial.MaterialChannel channel)
        {
            if (channel.channelType == UMAMaterial.ChannelType.NormalMap ||
                channel.channelType == UMAMaterial.ChannelType.DetailNormalMap)
            {
                return Kind.Normal;
            }

            var name = channel.materialPropertyName ?? string.Empty;

            if (Contains(name, "Normal") || Contains(name, "Bump")) return Kind.Normal;
            if (Contains(name, "Metallic") || Contains(name, "Gloss") || Contains(name, "Smooth"))
                return Kind.Metallic;
            if (Contains(name, "Occlusion")) return Kind.Neutral;
            if (Contains(name, "BaseMap") || Contains(name, "MainTex") ||
                Contains(name, "Diffuse") || Contains(name, "BaseColor"))
            {
                return Kind.Albedo;
            }

            // An unrecognised channel gets a neutral white rather than a guess. Feeding a channel we do not
            // understand the garment's albedo is precisely how the original bug produced confident nonsense.
            return Kind.Neutral;
        }

        private static bool Contains(string value, string fragment) =>
            value.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;

        private static string[] SuffixesFor(Kind kind)
        {
            switch (kind)
            {
                case Kind.Albedo: return AlbedoSuffixes;
                case Kind.Normal: return NormalSuffixes;
                case Kind.Metallic: return MetallicSuffixes;
                default: return null;
            }
        }

        /// <summary>
        ///     An authored texture directly in <c>Material/</c> whose file name ends with one of
        ///     <paramref name="suffixes" />. Subfolders are deliberately EXCLUDED.
        ///     <para>
        ///     MATCHES ARE SORTED BEFORE ONE IS CHOSEN (finding #230). <c>FindAssets</c> order is not
        ///     specified and two files can match the same suffix set - measured, <c>Feet/Boots/Material</c>
        ///     holds both <c>Base_Map.png</c> (copied from the source mesh) and <c>Boots_Albedo.png</c> - so
        ///     which map the garment shipped with depended on asset enumeration order. Sorted by path the
        ///     choice is deterministic, and the run note names the winner either way.
        ///     </para>
        /// </summary>
        private static Texture2D FindAuthored(string materialFolder, string[] suffixes)
        {
            if (!AssetDatabase.IsValidFolder(materialFolder))
                return null;

            var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { materialFolder });
            if (guids == null)
                return null;

            var matches = new List<string>(guids.Length);
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);

                // FindAssets() recurses, so without this check the GENERATED textures would be discovered on
                // the next run and reported as authored.
                var directory = Path.GetDirectoryName(path);
                if (directory == null) continue;
                if (!string.Equals(directory.Replace('\\', '/'), materialFolder, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!EndsWithAny(Path.GetFileNameWithoutExtension(path), suffixes)) continue;

                matches.Add(path);
            }

            matches.Sort(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < matches.Count; i++)
            {
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(matches[i]);
                if (texture == null) continue;

                // THE SMOOTHNESS FLAT USED TO LIVE HERE. Before it was moved into Generated/,
                // ImportSourceTextures saved the metallic-gloss placeholder as Material/Metallic.png - the
                // top level, which is exactly what this search covers - so it was reported as authored art
                // and could shadow a real authored metallic map beside it (finding #44). A generated flat
                // is a 4x4 constant; a real authored map never is, so the stale placeholder is ignored
                // without discarding a genuine map in the same folder.
                if (texture.width == 4 && texture.height == 4 &&
                    string.Equals(Path.GetFileNameWithoutExtension(matches[i]), "Metallic",
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return texture;
            }

            return null;
        }

        private static bool EndsWithAny(string fileName, string[] suffixes)
        {
            for (var i = 0; i < suffixes.Length; i++)
                if (fileName.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static Texture2D EnsureFlat(UmaContentContext context, Kind kind, bool tinted)
        {
            var materialFolder = context.ItemFolder + "/Material";
            var folder = materialFolder + "/" + GeneratedFolderName;
            var variant = tinted ? "_Mask" : "_Flat";
            var fileName = context.ItemName + "_" + kind + variant + ".png";
            var path = folder + "/" + fileName;
            var relativeName = GeneratedFolderName + "/" + fileName;

            // Recorded as generated, so this run's own output can never be read back as authored art.
            var generatedFiles = new GeneratedFiles(materialFolder);

            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null)
            {
                generatedFiles.Record(relativeName);
                return existing;
            }

            // 4x4, not 64x64: the colour is uniform, so every extra texel is bytes that say nothing.
            const int size = 4;
            var colour = ColourFor(kind, tinted);
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = colour;
            texture.SetPixels32(pixels);
            texture.Apply();

            UmaFolderUtility.EnsureFolder(folder);
            File.WriteAllBytes(UmaFolderUtility.ToAbsolute(path), texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);

            // NOT BATCHED (finding #181): this method has to LOAD the texture it returns, and an asset created
            // inside a paused batch is not loadable until StopAssetEditing. It costs nothing on a rebuild,
            // because the lookup above already returned the existing file.
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            ConfigureImporter(path, kind, false);
            generatedFiles.Record(relativeName);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        ///     One texture written inside the batch in <see cref="ImportSourceTextures" />, waiting for the
        ///     import settings that can only be applied once that batch has been processed.
        /// </summary>
        private readonly struct StagedTexture
        {
            public StagedTexture(string path, Kind kind, bool mipmaps)
            {
                Path = path;
                Kind = kind;
                Mipmaps = mipmaps;
            }

            public string Path { get; }

            public Kind Kind { get; }

            public bool Mipmaps { get; }
        }

        /// <summary>
        ///     Applies the settings of every texture written under the batch in
        ///     <see cref="ImportSourceTextures" />, with all their reimports batched into one pass.
        ///     <para>
        ///     WHY THIS IS A SECOND PASS (finding #181). An asset created while the AssetDatabase is paused is
        ///     not fully in the database until <c>StopAssetEditing</c> has processed the batch, so its importer
        ///     does not exist yet and <see cref="ConfigureImporter" /> would return silently - a normal map
        ///     left imported as sRGB. The settings therefore run after that pass, batched in turn so the
        ///     reimports are one pass instead of one per file.
        ///     </para>
        /// </summary>
        private static void ApplySettingsAfterImport(List<StagedTexture> staged)
        {
            if (staged.Count == 0)
                return;

            // A texture whose importer is still missing would silently keep the default settings, so import
            // it here, outside the batch, before its settings are applied.
            for (var i = 0; i < staged.Count; i++)
            {
                if (AssetImporter.GetAtPath(staged[i].Path) == null)
                    AssetDatabase.ImportAsset(staged[i].Path, ImportAssetOptions.ForceSynchronousImport);
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                for (var i = 0; i < staged.Count; i++)
                    ConfigureImporter(staged[i].Path, staged[i].Kind, staged[i].Mipmaps);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        /// <summary>
        ///     Import settings matter as much as the pixels. A normal or metallic/gloss map carries DATA, not
        ///     colour, so it must not be sRGB-decoded - and a generated normal map has to be imported AS a
        ///     normal map or Unity will not treat it as one.
        ///     <para>
        ///     <paramref name="mipmaps" /> is TRUE for a copied authored map and FALSE for a generated 4x4
        ///     flat. The old unconditional <c>false</c> was justified by "a uniform colour has nothing to
        ///     mip", but this method also runs on the copied authored albedo and normal (finding #103): a
        ///     2048² map with no mips shimmers at distance and a mip-less normal map is worse, and an RTS
        ///     camera sees garments at grazing angles.
        ///     </para>
        /// </summary>
        private static void ConfigureImporter(string path, Kind kind, bool mipmaps)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
                return;

            var normal = kind == Kind.Normal;
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !(normal || kind == Kind.Metallic);
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = mipmaps;
            importer.SaveAndReimport();
        }

        private static Color32 ColourFor(Kind kind, bool tinted)
        {
            switch (kind)
            {
                case Kind.Normal: return FlatNormal;
                case Kind.Metallic: return FlatMetallic;
                // White is the identity for a multiply, so a tinted garment with no authored albedo renders
                // as exactly the tint colour the item asks for.
                case Kind.Albedo: return tinted ? FlatWhite : PlaceholderAlbedo;
                default: return FlatWhite;
            }
        }
    }
}
#endif
