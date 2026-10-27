#if UNITY_EDITOR
// UmaCivilianBaker.Crowd.cs
// The crowd half of UmaCivilianBaker: race input, seeded wardrobe from the shipped garment pipeline,
// an atlas-size override, a per-seed profile sidecar, and a per-seed report.
//
// LEGACY IS A REQUEST, NOT A SECOND CODE PATH. BakeOne takes a CivilianBakeRequest; CivilianBakeRequest.Legacy
// reproduces the old single-seed behaviour exactly (HumanMale via the null-profile path, TargetFolder,
// Civilian_Baked_<seed>, no LOD, no sidecar), because Assets/Survivor.prefab is built from that prefab.
// Crowd requests change only the inputs and the extras.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        /// <summary>Crowd bodies land beside, never on top of, the Survivor source prefab.</summary>
        public const string CrowdTargetFolder = TargetFolder + "/Crowd";

        /// <summary>Crowd default: civilians are mostly seen at 10-60 m, so 2048 costs ~4x the VRAM for nothing.</summary>
        public const int CrowdAtlasDefault = 1024;

        /// <summary>Default prefab-name prefix of a crowd request; <c>NamePrefixOverride</c> replaces it.</summary>
        public const string CrowdNamePrefix = "Civilian_";

        /// <summary>Default prefab-name prefix of a legacy request; <c>NamePrefixOverride</c> replaces it.</summary>
        public const string LegacyNamePrefix = "Civilian_Baked_";

        /// <summary>
        ///     The inputs to one bake. A class (not a struct) so the callbacks below can fill in the captured
        ///     profile without a second out-parameter through every layer.
        /// </summary>
        private sealed partial class CivilianBakeRequest
        {
            public int Seed;
            public string RaceName;
            public int AtlasSize;
            public string TargetFolder;
            public string PrefabName;
            public string AssetId;
            public bool IsCrowd;
            public string ReportPath;

            /// <summary>
            ///     When non-null, this profile is used INSTEAD of <see cref="BuildCrowdProfile" />: no seeded
            ///     wardrobe and no height clamp, because the profile already carries the twin's recorded
            ///     choices (a sidecar rebuild). Null keeps the generated/legacy path.
            /// </summary>
            public CharacterAppearanceProfile ProfileOverride;

            /// <summary>
            ///     Overrides <see cref="TargetFolder" /> for the prefab, mesh, LOD meshes, material, texture,
            ///     avatar and sidecar; null or empty keeps the factory's folder.
            /// </summary>
            public string OutputFolderOverride;

            /// <summary>
            ///     Replaces the default <c>Civilian_</c> prefix (<c>Civilian_Baked_</c> for a legacy request)
            ///     in the prefab name and the asset id, so every asset this bake writes shares the new prefix;
            ///     null or empty keeps today's names. Applied once, in <see cref="ResolveOverrides" />.
            /// </summary>
            public string NamePrefixOverride;

            /// <summary>True only for a request built by a zombie pass; every civilian request leaves it false.</summary>
            public bool IsZombie;

            /// <summary>Opaque per-seam payload for the extension implementing the seams.</summary>
            public object Tag;

            /// <summary>PNG bytes this bake actually wrote (crowd report); reused assets are not written.</summary>
            public readonly TextureWriteBudget TextureBudget = new();

            /// <summary>Textures the prefab references from disk instead of writing a new one.</summary>
            public int ReusedTextureCount;

            /// <summary>Guards <see cref="ResolveOverrides" /> against a second bake on the same request.</summary>
            private bool _overridesResolved;

            public static CivilianBakeRequest Legacy(int seed) => new()
            {
                Seed = seed,
                RaceName = "HumanMale",
                AtlasSize = 0,
                TargetFolder = UmaCivilianBaker.TargetFolder,
                PrefabName = LegacyNamePrefix + seed.ToString(CultureInfo.InvariantCulture),
                AssetId = seed.ToString(CultureInfo.InvariantCulture),
                IsCrowd = false
            };

            public static CivilianBakeRequest Crowd(string raceName, int seed, int atlasSize) => new()
            {
                Seed = seed,
                RaceName = raceName,
                AtlasSize = atlasSize > 0 ? atlasSize : CrowdAtlasDefault,
                TargetFolder = CrowdTargetFolder,
                PrefabName = CrowdNamePrefix + raceName + "_" + seed.ToString(CultureInfo.InvariantCulture),
                AssetId = raceName + "_" + seed.ToString(CultureInfo.InvariantCulture),
                IsCrowd = true
            };

            /// <summary>
            ///     A crowd request that rebuilds its appearance from an explicit profile instead of the
            ///     seeded randomiser. This is the twin-rebuild entry point: nothing is randomised, so the
            ///     same profile produces the same person.
            /// </summary>
            public static CivilianBakeRequest Crowd(
                string raceName, int seed, int atlasSize, CharacterAppearanceProfile profileOverride)
            {
                var request = Crowd(raceName, seed, atlasSize);
                request.ProfileOverride = profileOverride;
                return request;
            }

            /// <summary>
            ///     A zombie request: the crowd pipeline (atlas, bake, sidecar) driven by an explicit profile
            ///     and its own folder / name prefix, so a zombie can never overwrite a baked civilian.
            ///     <para>
            ///         The factory exists so the zombie partial builds a request without knowing the private
            ///         field layout; every argument except <paramref name="tag" /> is required.
            ///     </para>
            /// </summary>
            public static CivilianBakeRequest Zombie(
                string raceName, int seed, int atlasSize, CharacterAppearanceProfile profileOverride,
                string outputFolder, string namePrefix, object tag = null)
            {
                var request = Crowd(raceName, seed, atlasSize, profileOverride);
                request.OutputFolderOverride = outputFolder;
                request.NamePrefixOverride = namePrefix;
                request.IsZombie = true;
                request.Tag = tag;
                return request;
            }

            /// <summary>
            ///     Folds the optional overrides into the existing fields ONCE, before <see cref="BakeOne" />
            ///     reads any of them. Every downstream path - generated mesh / material / texture / avatar
            ///     asset names, the sidecar and the report - derives from TargetFolder / PrefabName /
            ///     AssetId, so resolving here is what keeps the prefab and its side assets together.
            ///     Safe to call twice; the second call is a no-op.
            /// </summary>
            public void ResolveOverrides()
            {
                if (_overridesResolved) return;
                _overridesResolved = true;

                if (!string.IsNullOrEmpty(OutputFolderOverride))
                    TargetFolder = OutputFolderOverride;

                if (string.IsNullOrEmpty(NamePrefixOverride)) return;

                var defaultPrefix = IsCrowd ? CrowdNamePrefix : LegacyNamePrefix;
                PrefabName = NamePrefixOverride +
                             (PrefabName != null && PrefabName.StartsWith(defaultPrefix, StringComparison.Ordinal)
                                 ? PrefabName.Substring(defaultPrefix.Length)
                                 : PrefabName);
                AssetId = NamePrefixOverride + AssetId;
            }
        }

        /// <summary>What the set driver needs from one bake. Built after the prefab is saved.</summary>
        private readonly struct CivilianBakeSummary
        {
            public readonly bool Ok;
            public readonly string Error;
            public readonly string Details;
            public readonly int Verts;
            public readonly int Tris;
            public readonly int SubMeshes;
            public readonly int Materials;
            public readonly float AtlasMb;
            public readonly long TextureBytes;
            public readonly int TextureCount;
            public readonly int MaxTextureDim;

            public CivilianBakeSummary(
                bool ok, string error, string details, int verts, int tris, int subMeshes, int materials,
                float atlasMb, long textureBytes, int textureCount, int maxTextureDim)
            {
                Ok = ok;
                Error = error;
                Details = details;
                Verts = verts;
                Tris = tris;
                SubMeshes = subMeshes;
                Materials = materials;
                AtlasMb = atlasMb;
                TextureBytes = textureBytes;
                TextureCount = textureCount;
                MaxTextureDim = maxTextureDim;
            }

            public static CivilianBakeSummary Fail(string error, string details = null) =>
                new(false, error, details, 0, 0, 0, 0, 0f, 0L, 0, 0);

            public CivilianBakeSummary WithFailure(string error) =>
                new(false, error, Details, Verts, Tris, SubMeshes, Materials, AtlasMb, TextureBytes,
                    TextureCount, MaxTextureDim);
        }

        // ------------------------------------------------------------------ extension seams
        //
        // The zombie pass extends this bake through three partial methods. With no implementation in the
        // assembly the compiler removes every call (arguments are not evaluated), so today's bakes behave
        // exactly as before. CALL ORDER INSIDE ONE BAKE, crowd and legacy alike:
        //   1. ModifyProfile     after the profile is selected, before it is applied
        //      (apply profile -> outfit -> crowd Atlas altMaterial)
        //   2. ModifyRecipe      after the outfit and the crowd Atlas material, immediately before
        //                        generator.GenerateSingleUMA
        //      (generate -> bake renderers -> strip UMA -> crowd LOD/culling)
        //   3. DecoratePrefab    after the crowd extras, immediately before SaveAsPrefabAsset

        /// <summary>
        ///     SEAM 1 of 3. Called once per bake, for a CROWD AND A LEGACY request, after the profile has been
        ///     chosen and before it is applied. <paramref name="profile" /> is
        ///     <see cref="CivilianBakeRequest.ProfileOverride" /> when that is non-null, otherwise the
        ///     generated <see cref="BuildCrowdProfile" /> result for a crowd request, otherwise null (the
        ///     legacy path leaves appearance generation to SpawnAppearanceStylingService). Mutate the profile
        ///     in place (and/or the request) to change the appearance before it is applied.
        ///     <para>Order: 1 of 3, before <see cref="ModifyRecipe" /> and <see cref="DecoratePrefab" />.</para>
        /// </summary>
        static partial void ModifyProfile(CivilianBakeRequest request, CharacterAppearanceProfile profile);

        /// <summary>
        ///     SEAM 2 of 3. Called for a CROWD AND A LEGACY request after the outfit is on the avatar and -
        ///     for a crowd request - after the crowd Atlas material has been installed as every eligible
        ///     slot's <c>altMaterial</c>, and immediately before <c>generator.GenerateSingleUMA(umaData, true)</c>.
        ///     Anything that changes the recipe (slots, overlays, materials, DNA) must happen here.
        ///     <para>Order: 2 of 3, after <see cref="ModifyProfile" /> and before <see cref="DecoratePrefab" />.</para>
        /// </summary>
        static partial void ModifyRecipe(
            CivilianBakeRequest request, DynamicCharacterAvatar avatar, UMAData umaData);

        /// <summary>
        ///     SEAM 3 of 3. Called for a CROWD AND A LEGACY request after the crowd extras (LOD group /
        ///     culling) and immediately before <c>PrefabUtility.SaveAsPrefabAsset</c>.
        ///     <paramref name="root" /> is the object that becomes the prefab, with every UMA runtime
        ///     component already stripped, so decorations added here are saved into the prefab.
        ///     <para>Order: 3 of 3, the last seam in a bake.</para>
        /// </summary>
        static partial void DecoratePrefab(CivilianBakeRequest request, GameObject root);

        /// <summary>Bakes one civilian. Never throws; every failure is reported and written to the report file.</summary>
        private static CivilianBakeSummary BakeOne(CivilianBakeRequest request)
        {
            // FIRST, so the report, the folder, every generated asset name and the sidecar all agree with
            // the overrides; a no-op unless a factory set them.
            request.ResolveOverrides();

            var report = new StringBuilder();
            report.AppendLine("UMA CIVILIAN BAKE");
            report.AppendLine("unity=" + Application.unityVersion);
            report.AppendLine("mode=" + (request.IsCrowd ? "crowd" : "legacy"));
            report.AppendLine("race=" + request.RaceName);
            report.AppendLine("seed=" + request.Seed.ToString(CultureInfo.InvariantCulture));
            if (request.AtlasSize > 0)
                report.AppendLine("atlasSize=" + request.AtlasSize.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("target=" + request.TargetFolder);
            if (string.IsNullOrEmpty(request.ReportPath))
                request.ReportPath = Path.Combine(OutputDirectory, "bake.txt");

            EnsureFolderPath(request.TargetFolder);

            // One temp root for the whole job so cleanup is a single DestroyImmediate, and nothing here
            // can be mistaken for scene content or saved into the (possibly dirty) open scene.
            var tempRoot = new GameObject("~UmaCivilianBake");
            tempRoot.hideFlags = HideFlags.DontSave;

            GameObject go = null;
            try
            {
                var generator = EnsureGenerator(tempRoot, report);
                if (generator == null)
                    return FailAndReport(request, report, "No UMA generator could be resolved.");

                go = BuildAvatar(tempRoot, generator, request, report, out var capturedProfile);
                if (go == null)
                    return FailAndReport(request, report, "The avatar build produced no usable character.");

                var animator = go.GetComponent<Animator>();
                var renderers = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                report.AppendLine("renderers=" + renderers.Length.ToString(CultureInfo.InvariantCulture));
                if (renderers.Length == 0)
                    return FailAndReport(request, report, "No SkinnedMeshRenderer on the built avatar.");

                // Stripping DESTROYS the UMAData, and its OnDestroy tears down every renderer and its
                // sharedMesh. staticCharacter is UMA's own "do not tear this down" switch.
                var umaData = go.GetComponentInChildren<UMAData>(true);
                if (umaData != null)
                {
                    umaData.staticCharacter = true;

                    // The only record of which UMAMaterial / slots / overlays produced each generated
                    // material dies with the UMAData, so snapshot it before StripUmaComponents runs.
                    request.UmaMaterialSources = CaptureUmaMaterialSources(umaData, request);
                }

                StripUmaComponents(go, report);

                var failures = 0;
                for (var i = 0; i < renderers.Length; i++)
                    if (!BakeRenderer(renderers[i], i, request, report))
                        failures++;

                BakeAvatar(animator, request, report);

                // A prefab cannot keep a scene parent, and HideFlags.DontSave would exclude it.
                go.transform.SetParent(null, true);
                ClearHideFlagsRecursive(go);
                go.name = request.PrefabName;

                if (request.IsCrowd)
                    ApplyCrowdExtras(go, animator, request, report);

                // SEAM 3: after the crowd extras, before the prefab is written, for legacy requests too.
                DecoratePrefab(request, go);

                var prefabPath = request.TargetFolder + "/" + request.PrefabName + ".prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(go, prefabPath, out var prefabOk);
                report.AppendLine();
                report.AppendLine("prefab=" + prefabPath);
                report.AppendLine("prefabSaved=" + prefabOk + " prefabAsset=" + (prefab != null));
                if (prefab == null)
                    return FailAndReport(request, report, "SaveAsPrefabAsset produced no prefab.");

                DescribePrefab(prefab, report);
                var summary = Summarise(prefab, request, report);
                if (request.IsCrowd)
                    WriteProfileSidecar(request, capturedProfile, report);

                AppendSubmeshReport(request, report);
                WriteReport(request, report);
                if (failures > 0)
                    return summary.WithFailure(failures + " renderer(s) failed to bake.");
                return summary;
            }
            catch (Exception exception)
            {
                // The STACK, not just the message: these failures come from inside UMA's generator and
                // "Object reference not set to an instance of an object" names neither call nor owner.
                report.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                report.AppendLine(exception.StackTrace ?? "(no stack)");
                return FailAndReport(request, report, exception.GetType().Name + ": " + exception.Message);
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);

                UnityEngine.Object.DestroyImmediate(tempRoot);
                AssetDatabase.SaveAssets();
            }
        }

        private static CivilianBakeSummary FailAndReport(
            CivilianBakeRequest request, StringBuilder report, string error)
        {
            report.AppendLine("FAILED: " + error);
            WriteReport(request, report);
            return CivilianBakeSummary.Fail(error, report.ToString());
        }

        private static GameObject BuildAvatar(
            GameObject tempRoot, UMAGeneratorBuiltin generator, CivilianBakeRequest request,
            StringBuilder report, out CharacterAppearanceProfile capturedProfile)
        {
            capturedProfile = null;

            // Seeded so the same civilian comes back every run. Random is PROCESS-GLOBAL, so the state
            // from before the seed goes back on the way out, including on an early return.
            var randomState = UnityEngine.Random.state;
            UnityEngine.Random.InitState(request.Seed);
            try
            {
                var go = new GameObject("Uma_Civilian");
                go.transform.SetParent(tempRoot.transform, false);
                go.AddComponent<Animator>();
                var avatar = go.AddComponent<DynamicCharacterAvatar>();

                // UMA frees the CPU-side mesh by default; every read after that throws and the bake would
                // write an empty asset. keepAvatar stops UMA tearing the generated avatar down.
                avatar.markNotReadable = false;
                avatar.keepAvatar = true;
                avatar.RecreateAnimatorOnRaceChange = false;

                avatar.Initialize();
                UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
                UmaAnimationControllerUtility.EnsureAnimationController(avatar);

                List<UMAWardrobeRecipe> outfit = null;
                if (request.IsCrowd || request.ProfileOverride != null)
                {
                    // An explicit profile wins over the seeded randomiser; a crowd request without one is
                    // generated exactly as before. SEAM 1 runs after this choice and before the apply.
                    var profile = request.ProfileOverride ?? BuildCrowdProfile(request.RaceName, report, out outfit);
                    ModifyProfile(request, profile);
                    var apply = AppearanceProfileService.TryApplyProfile(go, profile, true, true);
                    AppendOperationReport(report, "apply", apply);
                }
                else
                {
                    // The legacy path, untouched: a null profile means GenerateRandomProfile("HumanMale").
                    // SEAM 1 still runs (with a null profile) so a legacy bake is observable to the seam.
                    ModifyProfile(request, null);
                    SpawnAppearanceStylingService.ApplySelectedAppearanceProfile(go, null, null);
                }

                var umaData = avatar.umaData;
                report.AppendLine("race=" + (avatar.activeRace != null ? avatar.activeRace.name : "(null)"));
                if (umaData == null)
                {
                    report.AppendLine("FAILED: apply produced no UMAData");
                    return null;
                }

                ForceApplyOutfit(avatar, outfit, report);

                // ATLAS SIZE BELONGS TO THE GENERATOR, AND THE GENERATOR MAY BE A SHARED SCENE OBJECT.
                // Override it only around the bake and restore on every exit path.
                var previousAtlas = generator.atlasResolution;
                if (request.AtlasSize > 0)
                {
                    generator.atlasResolution = request.AtlasSize;
                    report.AppendLine("generator.atlasResolution " + previousAtlas + " -> " + request.AtlasSize +
                                      " (restored afterwards)");
                }

                CrowdAtlasSwap atlasSwap = null;
                try
                {
                    // CROWD ONLY: an Atlas material lets UMA merge body + garments into one
                    // GeneratedMaterial. Applied here - after the outfit is on the recipe and before the
                    // single synchronous generate - and undone in the same finally as the atlas override.
                    if (request.IsCrowd)
                        atlasSwap = CrowdAtlasSwap.Apply(umaData, report);

                    // SEAM 2: the last point at which the recipe can still be changed. Runs after the outfit
                    // and after the crowd Atlas altMaterial, for legacy requests too.
                    ModifyRecipe(request, avatar, umaData);

                    // BuildCharacter only flags the UMAData dirty; the generator would pick it up on a
                    // later frame, which never comes in edit mode. Drive it synchronously.
                    generator.GenerateSingleUMA(umaData, true);
                }
                finally
                {
                    if (request.AtlasSize > 0)
                        generator.atlasResolution = previousAtlas;
                    if (atlasSwap != null)
                        atlasSwap.Restore(report);
                }

                report.AppendLine("generator.atlasResolution restored=" + generator.atlasResolution);
                report.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "stillDirty mesh={0} texture={1} shape={2}",
                    umaData.isMeshDirty, umaData.isTextureDirty, umaData.isShapeDirty));

                DescribeWardrobe(avatar, report);
                var dna = avatar.GetDNA();
                if (dna != null && dna.TryGetValue("height", out var heightEntry))
                    report.AppendLine("dna.height=" + heightEntry.Value.ToString("F3", CultureInfo.InvariantCulture));

                if (request.IsCrowd)
                {
                    // CAPTURE WHAT ACTUALLY LANDED, not what was asked for: the sidecar must rebuild the
                    // same person later, including the DNA UMA defaulted and the garments SetSlot accepted.
                    var capture = AppearanceProfileService.TryCaptureProfile(go, out capturedProfile);
                    AppendOperationReport(report, "capture", capture);
                    if (capturedProfile != null)
                        capturedProfile.raceName = request.RaceName;
                }

                return go;
            }
            finally
            {
                UnityEngine.Random.state = randomState;
            }
        }

    }
}
#endif
