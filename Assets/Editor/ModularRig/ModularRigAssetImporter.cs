using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Characters.Modular;

namespace Zombera.Editor.ModularRig
{
    /// <summary>
    ///     Configures import settings, URP ModularCharacter materials, Humanoid base prefabs,
    ///     severed limb prefabs, and garment catalog assets for the Phase 1 vertical slice.
    /// </summary>
    public static partial class ModularRigAssetImporter
    {
        public const string ModelsRoot = "Assets/02_Shared/Models/ModularCharacters";
        public const string GarmentsModelsRoot = ModelsRoot + "/Garments";
        public const string TexturesRoot = ModelsRoot + "/Textures";
        public const string MaterialsRoot = "Assets/02_Shared/Materials/ModularCharacters";
        public const string PrefabsRoot = "Assets/02_Shared/Prefabs/ModularCharacters";
        public const string SeveredPrefabsRoot = PrefabsRoot + "/Severed";
        public const string GarmentsDataRoot = "Assets/02_Shared/ScriptableObjects/ModularGarments";
        public const string CatalogAssetPath = "Assets/Resources/ModularCharacterCatalog.asset";

        private readonly struct PrototypeGarmentSpec
        {
            public readonly string Id;
            public readonly ModularWardrobeSlot Slot;
            public readonly BodyHideZone HideZones;
            public readonly DismemberZone HideOnSever;
            public readonly bool AttachToSeveredHead;

            public PrototypeGarmentSpec(
                string id, ModularWardrobeSlot slot, BodyHideZone hideZones,
                DismemberZone hideOnSever, bool attachToSeveredHead)
            {
                Id = id;
                Slot = slot;
                HideZones = hideZones;
                HideOnSever = hideOnSever;
                AttachToSeveredHead = attachToSeveredHead;
            }
        }

        private static readonly PrototypeGarmentSpec[] PrototypeGarments =
        {
            new("White_Shirt", ModularWardrobeSlot.Chest, BodyHideZone.Torso, DismemberZone.None, false),
            new("Camo_Pants", ModularWardrobeSlot.Legs, BodyHideZone.FullPants, DismemberZone.None, false),
            new("Camo_Boots", ModularWardrobeSlot.Feet, BodyHideZone.Feet, DismemberZone.None, false),
            new("Camo_Hat", ModularWardrobeSlot.Helmet, BodyHideZone.Scalp, DismemberZone.Head, true),
            new("Backpack", ModularWardrobeSlot.Back, BodyHideZone.None, DismemberZone.None, false)
        };

        [MenuItem("Tools/Zombera/Modular Rig/Import Prototype Assets")]
        public static void ImportAllPrototypeAssets()
        {
            EnsureFolder(MaterialsRoot);
            EnsureFolder(PrefabsRoot);
            EnsureFolder(SeveredPrefabsRoot);
            EnsureFolder(GarmentsDataRoot);
            EnsureFolder("Assets/Resources");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            ConfigureMaskTexture(ModelsRoot + "/BodyZoneMask_Male.png");
            ConfigureMaskTexture(ModelsRoot + "/BodyZoneMask_Female.png");
            ConfigureNormalMapsInFolder(TexturesRoot);

            ConfigureBaseBodyFbx(ModelsRoot + "/Base_Male.fbx");
            ConfigureBaseBodyFbx(ModelsRoot + "/Base_Female.fbx");
            ConfigureStaticFbx(ModelsRoot + "/Base_Male_Severed.fbx");
            ConfigureStaticFbx(ModelsRoot + "/Base_Female_Severed.fbx");
            ConfigureGarmentFbxs();

            var shader = Shader.Find("Zombera/ModularCharacter");
            if (shader == null)
                throw new InvalidOperationException("Shader 'Zombera/ModularCharacter' not found.");

            var goreMat = CreateOrUpdateGoreMaterial(shader);
            var eyeMat = CreateOrUpdateEyesMaterial(shader);
            var mouthMat = CreateOrUpdateMouthMaterial(shader);
            var maleSkinMat = CreateOrUpdateSkinMaterial(shader, "Male");
            var femaleSkinMat = CreateOrUpdateSkinMaterial(shader, "Female");
            var maleFaceMat = CreateOrUpdateFaceMaterial(shader, "Male");
            var femaleFaceMat = CreateOrUpdateFaceMaterial(shader, "Female");

            BuildRaceAssets(ModularGender.Male, "Male", maleSkinMat, maleFaceMat, eyeMat, mouthMat, goreMat);
            BuildRaceAssets(ModularGender.Female, "Female", femaleSkinMat, femaleFaceMat, eyeMat, mouthMat, goreMat);

            BuildGarmentDefinitionsAndCatalog(shader);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[ModularRigAssetImporter] Prototype assets imported and wired successfully.");
        }

        private static void ConfigureMaskTexture(string path)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return;

            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = false;
            imp.mipmapEnabled = false;
            imp.filterMode = FilterMode.Point;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.SaveAndReimport();
        }

        private static void ConfigureNormalMapsInFolder(string folder)
        {
            var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { folder });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!path.EndsWith("_Normal.png", StringComparison.OrdinalIgnoreCase)) continue;

                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null || imp.textureType == TextureImporterType.NormalMap) continue;

                imp.textureType = TextureImporterType.NormalMap;
                imp.SaveAndReimport();
            }
        }

        private static void ConfigureStaticFbx(string path)
        {
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null) return;

            imp.animationType = ModelImporterAnimationType.None;
            imp.importAnimation = false;
            imp.materialImportMode = ModelImporterMaterialImportMode.None;
            imp.SaveAndReimport();
        }

        private static void ConfigureGarmentFbxs()
        {
            var guids = AssetDatabase.FindAssets("t:Model", new[] { GarmentsModelsRoot });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var imp = AssetImporter.GetAtPath(path) as ModelImporter;
                if (imp == null) continue;

                imp.animationType = ModelImporterAnimationType.Generic;
                imp.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
                imp.importAnimation = false;
                imp.importBlendShapes = true;
                imp.materialImportMode = ModelImporterMaterialImportMode.None;
                imp.isReadable = false;
                imp.SaveAndReimport();
            }
        }

        private static Material CreateOrUpdateSkinMaterial(Shader shader, string race)
        {
            var matPath = $"{MaterialsRoot}/Mat_ModularSkin_{race}.mat";
            var mat = LoadOrCreateMaterial(matPath, shader);
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesRoot}/{race}_Skin_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesRoot}/{race}_Skin_Normal.png"));
            mat.SetTexture("_BodyZoneMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{ModelsRoot}/BodyZoneMask_{race}.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_UseBodyHide", 1f);
            mat.SetFloat("_Smoothness", 0.30f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateFaceMaterial(Shader shader, string race)
        {
            var matPath = $"{MaterialsRoot}/Mat_ModularFace_{race}.mat";
            var mat = LoadOrCreateMaterial(matPath, shader);
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesRoot}/{race}_Face_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesRoot}/{race}_Face_Normal.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_UseBodyHide", 1f);
            mat.SetFloat("_Smoothness", 0.28f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateEyesMaterial(Shader shader)
        {
            var matPath = $"{MaterialsRoot}/Mat_ModularEyes.mat";
            var mat = LoadOrCreateMaterial(matPath, shader);
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesRoot}/Eyes_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesRoot}/Eyes_Normal.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_UseBodyHide", 0f);
            mat.SetFloat("_Smoothness", 0.88f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateMouthMaterial(Shader shader)
        {
            var matPath = $"{MaterialsRoot}/Mat_ModularMouth.mat";
            var mat = LoadOrCreateMaterial(matPath, shader);
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesRoot}/InnerMouth_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesRoot}/InnerMouth_Normal.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_UseBodyHide", 0f);
            mat.SetFloat("_Smoothness", 0.45f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateGoreMaterial(Shader shader)
        {
            var matPath = $"{MaterialsRoot}/Mat_ModularGoreFlesh.mat";
            var mat = LoadOrCreateMaterial(matPath, shader);
            mat.SetColor("_BaseColor", new Color(0.32f, 0.025f, 0.025f, 1f));
            mat.SetFloat("_UseBodyHide", 0f);
            mat.SetFloat("_Smoothness", 0.78f);
            mat.SetFloat("_Wetness", 0.7f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateGarmentMaterial(Shader shader, string garmentId)
        {
            var matPath = $"{MaterialsRoot}/Mat_{garmentId}.mat";
            var mat = LoadOrCreateMaterial(matPath, shader);
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesRoot}/{garmentId}_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesRoot}/{garmentId}_Normal.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_UseBodyHide", 0f);
            mat.SetFloat("_Smoothness", 0.22f);
            mat.SetFloat("_SeverEdgeBlood", 0.9f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void BuildRaceAssets(
            ModularGender gender,
            string race,
            Material skinMat,
            Material faceMat,
            Material eyeMat,
            Material mouthMat,
            Material goreMat)
        {
            var suffix = gender == ModularGender.Female ? "_F" : "_M";
            var severedHead = BuildSeveredPrefab(race, "Head", suffix, new[] { faceMat, eyeMat, mouthMat, goreMat });
            var severedLArm = BuildSeveredPrefab(race, "LeftArm", suffix, new[] { skinMat, goreMat });
            var severedRArm = BuildSeveredPrefab(race, "RightArm", suffix, new[] { skinMat, goreMat });
            var severedLLeg = BuildSeveredPrefab(race, "LeftLeg", suffix, new[] { skinMat, goreMat });
            var severedRLeg = BuildSeveredPrefab(race, "RightLeg", suffix, new[] { skinMat, goreMat });

            var fbxPath = $"{ModelsRoot}/Base_{race}.fbx";
            var fbxRoot = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbxRoot == null) throw new FileNotFoundException("Base FBX failed to load", fbxPath);

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxRoot);
            try
            {
                PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                instance.name = $"Base_{race}";

                var animator = instance.GetComponent<Animator>() ?? instance.AddComponent<Animator>();
                animator.avatar = LoadAvatarFromFbx(fbxPath);
                animator.applyRootMotion = false;

                AssignMaterialsByPrefix(instance, "Body_", skinMat);
                AssignMaterialsByPrefix(instance, "Stump_", goreMat);
                var headSmr = FindSmr(instance.transform, "Body_Head");
                if (headSmr != null)
                {
                    var subs = headSmr.sharedMesh != null ? headSmr.sharedMesh.subMeshCount : 1;
                    headSmr.sharedMaterials = subs >= 3 ? new[] { faceMat, eyeMat, mouthMat } : new[] { faceMat };
                }

                var rig = instance.AddComponent<ModularCharacterRig>();
                rig.ConfigureRigReferences(
                    gender,
                    animator,
                    FindTransformRecursive(instance.transform, "Hips"),
                    FindSmr(instance.transform, "Body_Torso"),
                    headSmr,
                    FindSmr(instance.transform, "Body_LeftArm"),
                    FindSmr(instance.transform, "Body_RightArm"),
                    FindSmr(instance.transform, "Body_LeftLeg"),
                    FindSmr(instance.transform, "Body_RightLeg"),
                    FindSmr(instance.transform, "Stump_Head"),
                    FindSmr(instance.transform, "Stump_LeftArm"),
                    FindSmr(instance.transform, "Stump_RightArm"),
                    FindSmr(instance.transform, "Stump_LeftLeg"),
                    FindSmr(instance.transform, "Stump_RightLeg"));

                rig.ConfigureSeveredPrefabs(severedHead, severedLArm, severedRArm, severedLLeg, severedRLeg);
                rig.EnsureInitialized();

                var prefabPath = $"{PrefabsRoot}/Base_{race}.prefab";
                PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static GameObject BuildSeveredPrefab(
            string race, string zoneName, string suffix, Material[] orderedMaterials)
        {
            var severedFbxPath = $"{ModelsRoot}/Base_{race}_Severed.fbx";
            var mesh = LoadNamedMeshFromFbx(severedFbxPath, $"Severed_{zoneName}");
            if (mesh == null)
            {
                Debug.LogWarning($"[ModularRigAssetImporter] Severed mesh 'Severed_{zoneName}' not found in '{severedFbxPath}'.");
                return null;
            }

            var go = new GameObject($"Severed_{zoneName}{suffix}");
            try
            {
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                var count = Mathf.Clamp(mesh.subMeshCount, 1, orderedMaterials.Length);
                var mats = new Material[count];
                for (var i = 0; i < count; i++) mats[i] = orderedMaterials[i];
                mr.sharedMaterials = mats;

                var rb = go.AddComponent<Rigidbody>();
                rb.mass = zoneName == "Head" ? 3.5f : 2.5f;
                var col = go.AddComponent<SphereCollider>();
                col.radius = zoneName == "Head" ? 0.11f : 0.09f;
                go.AddComponent<SeveredLimbBehaviour>();

                var prefabPath = $"{SeveredPrefabsRoot}/Severed_{zoneName}{suffix}.prefab";
                return PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static void BuildGarmentDefinitionsAndCatalog(Shader shader)
        {
            var definitions = new List<ModularGarmentDefinition>(PrototypeGarments.Length);

            for (var i = 0; i < PrototypeGarments.Length; i++)
            {
                var spec = PrototypeGarments[i];
                var mat = CreateOrUpdateGarmentMaterial(shader, spec.Id);
                var maleFbx = AssetDatabase.LoadAssetAtPath<GameObject>($"{GarmentsModelsRoot}/{spec.Id}_M.fbx");
                var femaleFbx = AssetDatabase.LoadAssetAtPath<GameObject>($"{GarmentsModelsRoot}/{spec.Id}_F.fbx");

                var assetPath = $"{GarmentsDataRoot}/Garment_{spec.Id}.asset";
                var def = AssetDatabase.LoadAssetAtPath<ModularGarmentDefinition>(assetPath);
                if (def == null)
                {
                    def = ScriptableObject.CreateInstance<ModularGarmentDefinition>();
                    AssetDatabase.CreateAsset(def, assetPath);
                }

                def.Configure(
                    spec.Id, spec.Slot, maleFbx, femaleFbx,
                    spec.HideZones, spec.HideOnSever, spec.AttachToSeveredHead,
                    mat, Color.white);
                EditorUtility.SetDirty(def);
                definitions.Add(def);
            }

            var catalog = AssetDatabase.LoadAssetAtPath<ModularCharacterCatalog>(CatalogAssetPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<ModularCharacterCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogAssetPath);
            }

            catalog.SetGarments(definitions);
            EditorUtility.SetDirty(catalog);
        }

        private static Material LoadOrCreateMaterial(string path, Shader shader)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            return mat;
        }

        private static void AssignMaterialsByPrefix(GameObject root, string prefix, Material mat)
        {
            var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                if (renderers[i].name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    renderers[i].sharedMaterial = mat;
            }
        }

        private static Avatar LoadAvatarFromFbx(string fbxPath)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            for (var i = 0; i < assets.Length; i++)
            {
                if (assets[i] is Avatar av) return av;
            }

            return null;
        }

        private static Mesh LoadNamedMeshFromFbx(string fbxPath, string nameContains)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            for (var i = 0; i < assets.Length; i++)
            {
                if (assets[i] is Mesh m && m.name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                    return m;
            }

            return null;
        }

        private static HashSet<string> CollectSkeletonBoneNames(SkeletonBone[] skeleton)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (skeleton == null) return set;
            for (var i = 0; i < skeleton.Length; i++)
            {
                if (!string.IsNullOrEmpty(skeleton[i].name))
                    set.Add(skeleton[i].name);
            }

            return set;
        }

        private static SkinnedMeshRenderer FindSmr(Transform root, string exactName)
        {
            var t = FindTransformRecursive(root, exactName);
            return t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
        }

        private static Transform FindTransformRecursive(Transform current, string exactName)
        {
            if (current.name == exactName) return current;
            for (var i = 0; i < current.childCount; i++)
            {
                var found = FindTransformRecursive(current.GetChild(i), exactName);
                if (found != null) return found;
            }

            return null;
        }

        internal static void EnsureFolder(string assetFolder)
        {
            if (AssetDatabase.IsValidFolder(assetFolder)) return;

            var parts = assetFolder.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
